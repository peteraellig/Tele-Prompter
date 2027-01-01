using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using OpenMacroBoard.SDK;
using StreamDeckSharp;

namespace Teleprompter.Services;

/// <summary>
/// Thin, domain-agnostic wrapper around StreamDeckSharp/OpenMacroBoard.SDK —
/// a direct C# port of "PiPo WEF HTML video Clean"'s StreamDeckController.vb
/// (same NuGet packages, same hotplug-via-polling approach, same manual
/// GDI+ key-bitmap text rendering). Knows nothing about the teleprompter
/// itself; AppHub decides what each key means.
/// </summary>
public class StreamDeckService : IDisposable
{
    private IMacroBoard? _deck;
    private System.Windows.Forms.Timer? _hotplugTimer;
    private bool _disposed;

    public event Action<int>? KeyPressed;
    public event Action<bool>? ConnectionChanged;

    public bool IsConnected => _deck != null;
    public int KeyCount => _deck?.Keys.Count ?? 0;
    public int CountX => _deck?.Keys.CountX ?? 0;
    public int CountY => _deck?.Keys.CountY ?? 0;

    /// <summary>Starts polling for a device every 5s (same interval PiPo
    /// uses) so a Stream Deck plugged in or unplugged after the app already
    /// started is picked up without a restart.</summary>
    public void StartHotplugWatch()
    {
        TryConnect();

        _hotplugTimer = new System.Windows.Forms.Timer { Interval = 5000 };
        _hotplugTimer.Tick += (_, _) => PollHotplug();
        _hotplugTimer.Start();
    }

    private void PollHotplug()
    {
        var deviceAvailable = StreamDeck.EnumerateDevices().Any();

        if (deviceAvailable && _deck == null)
        {
            TryConnect();
        }
        else if (!deviceAvailable && _deck != null)
        {
            Disconnect();
        }
        else if (deviceAvailable && _deck != null && !_deck.IsConnected)
        {
            Disconnect();
            TryConnect();
        }
    }

    private void TryConnect()
    {
        try
        {
            var deviceRef = StreamDeck.EnumerateDevices().FirstOrDefault();
            if (deviceRef == null) return;

            _deck = deviceRef.Open();
            _deck.KeyStateChanged += OnKeyStateChanged;
            ConnectionChanged?.Invoke(true);
        }
        catch
        {
            _deck = null;
        }
    }

    private void Disconnect()
    {
        if (_deck == null) return;
        try
        {
            _deck.KeyStateChanged -= OnKeyStateChanged;
            _deck.Dispose();
        }
        catch { /* ignore */ }
        _deck = null;
        ConnectionChanged?.Invoke(false);
    }

    private void OnKeyStateChanged(object? sender, OpenMacroBoard.SDK.KeyEventArgs e)
    {
        if (e.IsDown) KeyPressed?.Invoke(e.Key);
    }

    public void SetKey(int index, string text, Color? bg = null, Color? fg = null)
    {
        if (_deck == null || index < 0 || index >= _deck.Keys.Count) return;
        _deck.SetKeyBitmap(index, RenderKey(text, bg ?? Color.Black, fg ?? Color.White));
    }

    public void ClearAllKeys()
    {
        if (_deck == null) return;
        for (var i = 0; i < _deck.Keys.Count; i++)
            _deck.SetKeyBitmap(i, KeyBitmap.Create.FromRgb(0, 0, 0));
    }

    private KeyBitmap RenderKey(string text, Color bg, Color fg)
    {
        var size = _deck!.Keys.KeySize;
        using var bmp = new Bitmap(size, size, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.Clear(bg);

            var words = text.Split([' ', '-', '/'], StringSplitOptions.RemoveEmptyEntries);
            var maxWordLength = words.Length > 0 ? words.Max(w => w.Length) : text.Length;

            var fontSize = maxWordLength switch
            {
                <= 1 => 32f,
                2 => 20f,
                < 5 => 19f,
                < 8 => 12f,
                _ => 9f,
            };

            using var font = new Font("Arial Narrow", fontSize, FontStyle.Bold);
            using var brush = new SolidBrush(fg);
            var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(text, font, brush, new RectangleF(0, 0, size, size), format);
        }
        return BitmapToKeyBitmap(bmp);
    }

    // FromBgr24Array wants tightly-packed, top-down Bgr24 rows. GDI+'s
    // Format24bppRgb is (despite the name) already stored as B,G,R per
    // pixel and LockBits already hands it back top-down — so this is just
    // a straight copy that strips LockBits' row padding (Stride can be
    // wider than width*3), no channel swap or row flip needed. (PiPo's VB
    // version went through a save-to-BMP-then-reparse round trip that
    // additionally flipped rows and swapped channels — its own comments
    // note the colors still came out wrong; this direct LockBits copy
    // avoids that path entirely.)
    private static KeyBitmap BitmapToKeyBitmap(Bitmap bmp)
    {
        var width = bmp.Width;
        var height = bmp.Height;
        var rect = new Rectangle(0, 0, width, height);
        var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            var stride = data.Stride;
            var rowSize = width * 3;
            var packed = new byte[width * height * 3];
            for (var y = 0; y < height; y++)
            {
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * stride, packed, y * rowSize, rowSize);
            }
            return KeyBitmap.Create.FromBgr24Array(width, height, packed);
        }
        finally
        {
            bmp.UnlockBits(data);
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
