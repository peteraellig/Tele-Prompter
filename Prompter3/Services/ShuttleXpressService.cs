using HidSharp;

namespace Teleprompter.Services;

/// <summary>
/// Thin, domain-agnostic wrapper around a Contour ShuttleXpress — a HID
/// jog/shuttle controller, read directly via raw HID input reports
/// (HidSharp) instead of installing Contour's own ShuttlePRO/Xpress
/// software. Same "skip the vendor's control-panel app" approach as
/// StreamDeckService; AppHub decides what each control means.
///
/// There's no official Contour SDK or report-format doc for this device —
/// the 6-byte input report layout below was captured and verified directly
/// against a real ShuttleXpress (not just taken from community writeups):
///   byte[0]            unused, always 0
///   byte[1]   (sbyte)   shuttle ring position, -7..+7 — spring-loaded,
///                       snaps back to 0 the moment it's released
///   byte[2]   (byte)    jog wheel — a free-spinning, wraparound counter;
///                       only the delta between two consecutive reports
///                       means anything (there's no absolute position)
///   byte[3]            unused, always 0
///   byte[4..5] (u16LE)  button bitmask — the 5 buttons are bits 4-8
///                       (0x0010, 0x0020, 0x0040, 0x0080, 0x0100), not
///                       bits 0-4; presumably because this is the same
///                       protocol shape as the 15-button ShuttlePRO and
///                       the Xpress just leaves the low bits unused.
/// </summary>
public class ShuttleXpressService : IDisposable
{
    private const int VendorId = 0x0B33;
    private const int ProductId = 0x0020;
    public const int ButtonCount = 5;

    private HidStream? _stream;
    private System.Windows.Forms.Timer? _hotplugTimer;
    private bool _disposed;

    public event Action<int>? ShuttleRingChanged;  // -7..+7, 0 = released/centered
    public event Action<int>? JogWheelTurned;       // signed step delta per tick
    public event Action<int>? ButtonPressed;        // 0-based index 0-4
    public event Action<bool>? ConnectionChanged;

    public bool IsConnected => _stream != null;

    /// <summary>Same polling approach as StreamDeckService — HidSharp has
    /// no built-in hotplug event, so a device plugged/unplugged after
    /// startup is picked up within one interval instead of needing a
    /// restart.</summary>
    public void StartHotplugWatch()
    {
        TryConnect();

        _hotplugTimer = new System.Windows.Forms.Timer { Interval = 5000 };
        _hotplugTimer.Tick += (_, _) => PollHotplug();
        _hotplugTimer.Start();
    }

    private void PollHotplug()
    {
        var deviceAvailable = DeviceList.Local.GetHidDevices(VendorId, ProductId).Any();
        if (deviceAvailable && _stream == null) TryConnect();
        else if (!deviceAvailable && _stream != null) Disconnect();
    }

    private void TryConnect()
    {
        try
        {
            var device = DeviceList.Local.GetHidDevices(VendorId, ProductId).FirstOrDefault();
            if (device == null) return;

            var stream = device.Open();
            _stream = stream;
            _ = Task.Run(() => ReadLoop(stream, device.GetMaxInputReportLength()));
            ConnectionChanged?.Invoke(true);
        }
        catch
        {
            _stream = null;
        }
    }

    private void Disconnect()
    {
        if (_stream == null) return;
        try { _stream.Dispose(); } catch { /* ignore */ }
        _stream = null;
        ConnectionChanged?.Invoke(false);
    }

    // Runs on its own background thread for as long as the stream stays
    // open. Disposing the stream (Disconnect(), or Dispose() at shutdown)
    // makes the blocked Read() throw, which is what ends this loop — same
    // "let the blocking call's exception signal shutdown" pattern
    // HttpApiService's AcceptLoop already uses.
    private void ReadLoop(HidStream stream, int reportLength)
    {
        var buffer = new byte[reportLength];
        byte? lastJog = null;
        var lastRing = 0;
        var lastButtons = (ushort)0;

        // HidStream's default ReadTimeout is 3s — with the ring centered
        // and no button held, the device sends nothing at all, so a plain
        // blocking Read() times out constantly. Infinite is correct here:
        // Dispose()ing the stream (Disconnect()/shutdown) is what actually
        // needs to interrupt a pending Read, and that already throws
        // ObjectDisposedException/IOException, which the catch below still
        // treats as "stop the loop".
        stream.ReadTimeout = System.Threading.Timeout.Infinite;

        while (true)
        {
            int read;
            try { read = stream.Read(buffer); }
            catch (TimeoutException) { continue; }
            catch { return; }
            if (read < 6) continue;

            var ring = unchecked((sbyte)buffer[1]);
            if (ring != lastRing)
            {
                lastRing = ring;
                ShuttleRingChanged?.Invoke(ring);
            }

            var jog = buffer[2];
            if (lastJog.HasValue)
            {
                // Wraps at the byte boundary — treating the difference as
                // signed 8-bit gives the correct short-way delta as long as
                // fewer than ~128 ticks happened between two reads, which a
                // hand-turned wheel never gets close to.
                var delta = unchecked((sbyte)(jog - lastJog.Value));
                if (delta != 0) JogWheelTurned?.Invoke(delta);
            }
            lastJog = jog;

            var buttons = (ushort)(buffer[4] | (buffer[5] << 8));
            if (buttons != lastButtons)
            {
                for (var i = 0; i < ButtonCount; i++)
                {
                    var bit = 1 << (4 + i);
                    var wasDown = (lastButtons & bit) != 0;
                    var isDown = (buttons & bit) != 0;
                    if (isDown && !wasDown) ButtonPressed?.Invoke(i);
                }
                lastButtons = buttons;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _hotplugTimer?.Stop();
        _hotplugTimer?.Dispose();
        Disconnect();
    }
}
