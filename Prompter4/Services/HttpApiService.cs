using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Teleprompter.Services;

/// <summary>
/// A tiny local HTTP control surface — plain GET endpoints, no auth, meant
/// for LAN tools like Bitfocus Companion (or curl, or a browser) to drive
/// the same transport controls the Stream Deck keys and the controller UI
/// already use.
///
/// Hand-rolled over a raw TcpListener rather than System.Net.HttpListener:
/// HttpListener goes through Windows' HTTP.sys, which refused to bind here
/// even for a single specific (non-wildcard) address —
/// HttpListenerException(5) "Access denied" — unless either running
/// elevated or the URL is pre-reserved via "netsh http add urlacl" (also
/// admin-only). A plain TCP socket has no such ACL layer, so it works for
/// a normal, non-elevated user exactly like any other small local server
/// would. The HTTP itself here is deliberately minimal: GET-only, no
/// bodies, no persistent connections — plenty for a handful of control
/// routes.
/// </summary>
public class HttpApiService : IDisposable
{
    private readonly AppHub _hub;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private bool _disposed;

    public int Port { get; private set; }
    public IReadOnlyList<string> Addresses { get; }
    public bool IsRunning { get; private set; }

    /// <summary>Set only when the last Start() attempt failed (e.g. the
    /// port was already in use by something else) — cleared on the next
    /// successful start. Surfaced to the Controller UI so a bind failure
    /// doesn't look identical to the operator having just switched it off.</summary>
    public string? LastError { get; private set; }

    public HttpApiService(AppHub hub, int port = 8090)
    {
        _hub = hub;
        Port = port;

        var addrs = new List<string> { "127.0.0.1" };
        try
        {
            foreach (var ip in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
            {
                if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                    addrs.Add(ip.ToString());
            }
        }
        catch
        {
            // Best effort — localhost-only still works if DNS/adapter enumeration fails.
        }
        Addresses = addrs;
    }

    public void Start()
    {
        if (_disposed || IsRunning) return;
        try
        {
            // IPAddress.Any covers every one of this machine's own
            // addresses (loopback and LAN) through a single socket — no
            // need for one listener per address the way HTTP.sys prefixes
            // required.
            _listener = new TcpListener(IPAddress.Any, Port);
            _listener.Start();
            IsRunning = true;
            LastError = null;
        }
        catch (Exception ex)
        {
            // Most common cause: something else already has this port —
            // another app, or a previous instance of this one that didn't
            // shut down cleanly.
            LastError = ex is SocketException se && se.SocketErrorCode == SocketError.AddressAlreadyInUse
                ? $"Port {Port} ist bereits belegt."
                : ex.Message;
            _listener = null;
            return;
        }

        _cts = new CancellationTokenSource();
        _ = Task.Run(() => AcceptLoop(_listener, _cts.Token));
    }

    /// <summary>Changes the port and restarts if it was running — used by
    /// the operator-facing port field, for when the default is already
    /// taken by something else on this machine.</summary>
    public void SetPort(int port)
    {
        if (port == Port) return;
        var wasRunning = IsRunning;
        Stop();
        Port = port;
        if (wasRunning) Start();
    }

    /// <summary>Stops listening but leaves the service reusable — Start()
    /// can bring it back up again afterwards. This is what backs the
    /// operator-facing API on/off toggle.</summary>
    public void Stop()
    {
        if (!IsRunning) return;
        IsRunning = false;
        _cts?.Cancel();
        try { _listener?.Stop(); } catch { /* ignore */ }
        _listener = null;
    }

    private async Task AcceptLoop(TcpListener listener, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(token); }
            catch { break; } // listener was stopped
            _ = Task.Run(() => HandleClient(client), CancellationToken.None);
        }
    }

    private async Task HandleClient(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                using var stream = client.GetStream();

                var requestLine = await ReadRequestLineAsync(stream);
                if (requestLine == null) return;

                // "GET /cue?label=Intro HTTP/1.1" — only the path+query is needed.
                var parts = requestLine.Split(' ');
                var target = parts.Length >= 2 ? parts[1] : "/";
                var uri = new Uri("http://placeholder" + target);

                // Handle() ends up calling into AppHub, which posts to the
                // WebView2 controls — those throw if touched from any
                // thread other than the one that created them, and this
                // handler runs on its own background Task.
                // InvokeOnUiThread always runs the action synchronously (or
                // marshals and waits) before returning, so result is always
                // actually assigned below — this placeholder just satisfies
                // definite-assignment; it's never what gets sent.
                (int status, string reason, object body) result = (500, "Internal Server Error", Err("no response"));
                _hub.InvokeOnUiThread(() => { result = Handle(uri); });
                await WriteResponseAsync(stream, result.status, result.reason, result.body);
            }
            catch
            {
                // Client disconnected mid-request or sent garbage — nothing to do.
            }
        }
    }

    // Reads only up to the blank line that ends the request headers,
    // discarding header content — this server never looks at them (no
    // auth, no cookies, no request bodies to speak of for a GET-only API).
    private static async Task<string?> ReadRequestLineAsync(NetworkStream stream)
    {
        var buffer = new List<byte>(512);
        var chunk = new byte[1];
        string? firstLine = null;

        while (buffer.Count < 8192)
        {
            var read = await stream.ReadAsync(chunk);
            if (read == 0) return firstLine; // connection closed
            buffer.Add(chunk[0]);

            if (firstLine == null && buffer.Count >= 2 &&
                buffer[^1] == '\n' && buffer[^2] == '\r')
            {
                firstLine = Encoding.ASCII.GetString(buffer.ToArray(), 0, buffer.Count - 2);
            }

            // End of headers: "\r\n\r\n"
            if (buffer.Count >= 4 &&
                buffer[^1] == '\n' && buffer[^2] == '\r' && buffer[^3] == '\n' && buffer[^4] == '\r')
            {
                break;
            }
        }

        return firstLine;
    }

    private (int status, string reason, object body) Handle(Uri uri)
    {
        var path = uri.AbsolutePath.ToLowerInvariant();
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);

        switch (path)
        {
            case "/":
            case "/status":
                return (200, "OK", _hub.Snapshot());

            case "/play":
                _hub.Play();
                return (200, "OK", Ok());

            case "/stop":
                _hub.Stop();
                return (200, "OK", Ok());

            case "/toggle":
                _hub.TogglePlaying();
                return (200, "OK", Ok());

            case "/reset":
            case "/start":
                _hub.JumpToStart();
                return (200, "OK", Ok());

            case "/blank/on":
                _hub.SetBlanked(true);
                return (200, "OK", Ok());

            case "/blank/off":
                _hub.SetBlanked(false);
                return (200, "OK", Ok());

            case "/speed/up":
                _hub.AdjustSpeed(10);
                return (200, "OK", Ok());

            case "/speed/down":
                _hub.AdjustSpeed(-10);
                return (200, "OK", Ok());

            case "/speed":
                if (int.TryParse(query["value"], out var speedValue))
                {
                    _hub.SetSpeed(speedValue);
                    return (200, "OK", Ok());
                }
                return (400, "Bad Request", Err("missing or invalid ?value="));

            case "/cue":
                var label = query["label"];
                if (!string.IsNullOrEmpty(label))
                {
                    _hub.JumpToCueByLabel(label);
                    return (200, "OK", Ok());
                }
                if (int.TryParse(query["index"], out var cueIndex))
                {
                    return _hub.JumpToCueByIndex(cueIndex)
                        ? (200, "OK", Ok())
                        : (404, "Not Found", Err("no cue at index " + cueIndex));
                }
                return (400, "Bad Request", Err("missing ?label= or ?index="));

            default:
                return (404, "Not Found", Err("unknown endpoint: " + path));
        }
    }

    private static object Ok() => new { ok = true };
    private static object Err(string error) => new { ok = false, error };

    private static async Task WriteResponseAsync(NetworkStream stream, int status, string reason, object payload)
    {
        var json = JsonSerializer.Serialize(payload, JsonOpts.Default);
        var bodyBytes = Encoding.UTF8.GetBytes(json);
        var header =
            $"HTTP/1.1 {status} {reason}\r\n" +
            "Content-Type: application/json; charset=utf-8\r\n" +
            "Access-Control-Allow-Origin: *\r\n" +
            $"Content-Length: {bodyBytes.Length}\r\n" +
            "Connection: close\r\n" +
            "\r\n";
        var headerBytes = Encoding.ASCII.GetBytes(header);
        await stream.WriteAsync(headerBytes);
        await stream.WriteAsync(bodyBytes);
        await stream.FlushAsync();
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _disposed = true;
    }
}
