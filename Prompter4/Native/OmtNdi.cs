using System.Runtime.InteropServices;
using System.Text;

namespace Teleprompter.Native;

// Send side of OMT (libomt.dll, MIT, shipped) and NDI (installed NDI runtime,
// not shipped). Taken from CuePlayer (OmtNative.cs / NdiNative.cs), reduced to
// sending video; pictures go out as BGRA straight from the GPU readback, the
// libraries convert/encode themselves.

internal static class OmtNative
{
    public const int FrameTypeVideo = 2;
    public const int CodecBgra = 0x41524742;
    public const int ColorSpaceBt709 = 709;
    public const int QualityDefault = 0;

    [StructLayout(LayoutKind.Sequential)]
    public struct MediaFrame
    {
        public int Type;
        public long Timestamp;
        public int Codec;
        public int Width;
        public int Height;
        public int Stride;
        public int Flags;
        public int FrameRateN;
        public int FrameRateD;
        public float AspectRatio;
        public int ColorSpace;
        public int SampleRate;
        public int Channels;
        public int SamplesPerChannel;
        public IntPtr Data;
        public int DataLength;
        public IntPtr CompressedData;
        public int CompressedLength;
        public IntPtr FrameMetadata;
        public int FrameMetadataLength;
    }

    [DllImport("libomt", CallingConvention = CallingConvention.Cdecl)]
    public static extern long omt_send_create([MarshalAs(UnmanagedType.LPUTF8Str)] string name, int quality);

    [DllImport("libomt", CallingConvention = CallingConvention.Cdecl)]
    public static extern void omt_send_destroy(long instance);

    [DllImport("libomt", CallingConvention = CallingConvention.Cdecl)]
    public static extern int omt_send(long instance, ref MediaFrame frame);

    [DllImport("libomt", CallingConvention = CallingConvention.Cdecl)]
    public static extern int omt_send_connections(long instance);

    [DllImport("libomt", CallingConvention = CallingConvention.Cdecl)]
    public static extern int omt_send_getaddress(long instance, byte[] address, int maxLength);
}

/// <summary>NDI through the installed runtime (NDI Tools / NDI Runtime from
/// ndi.video). Loaded at run time: without it, NDI is simply unavailable.
/// NDI® is a registered trademark of Vizrt NDI AB.</summary>
internal static unsafe class NdiNative
{
    public const uint FourCcBgrx = 0x58524742;
    public const int FormatProgressive = 1;
    public const long TimecodeSynthesize = long.MaxValue;

    [StructLayout(LayoutKind.Sequential)]
    public struct SendCreate { public IntPtr Name; public IntPtr Groups; public byte ClockVideo; public byte ClockAudio; }

    [StructLayout(LayoutKind.Sequential)]
    public struct VideoFrame
    {
        public int Width, Height;
        public uint FourCc;
        public int RateN, RateD;
        public float Aspect;
        public int FrameFormat;
        public long Timecode;
        public IntPtr Data;
        public int Stride;
        public IntPtr Metadata;
        public long Timestamp;
    }

    private static delegate* unmanaged[Cdecl]<byte> _initialize;
    private static delegate* unmanaged[Cdecl]<SendCreate*, IntPtr> _sendCreate;
    private static delegate* unmanaged[Cdecl]<IntPtr, void> _sendDestroy;
    private static delegate* unmanaged[Cdecl]<IntPtr, VideoFrame*, void> _sendVideo;
    private static delegate* unmanaged[Cdecl]<IntPtr, uint, int> _sendConnections;

    public static bool Available { get; private set; }
    public static string Status { get; private set; } = "not loaded";
    private static bool _tried;
    private static readonly object _loadLock = new();

    public static bool Load()
    {
        lock (_loadLock)
        {
            if (_tried) return Available;
            _tried = true;
            var candidates = new[]
            {
                Path.Combine(Environment.GetEnvironmentVariable("NDI_RUNTIME_DIR_V6") ?? "", "Processing.NDI.Lib.x64.dll"),
                Path.Combine(Environment.GetEnvironmentVariable("NDI_RUNTIME_DIR_V5") ?? "", "Processing.NDI.Lib.x64.dll"),
                @"C:\Program Files\NDI\NDI 6 Runtime\v6\Processing.NDI.Lib.x64.dll",
                @"C:\Program Files\NDI\NDI 6 Tools\Runtime\Processing.NDI.Lib.x64.dll",
            };
            var path = candidates.FirstOrDefault(p => p.Length > 30 && File.Exists(p));
            if (path == null) { Status = "NDI runtime not installed"; return false; }
            try
            {
                var lib = NativeLibrary.Load(path);
                _initialize = (delegate* unmanaged[Cdecl]<byte>)NativeLibrary.GetExport(lib, "NDIlib_initialize");
                _sendCreate = (delegate* unmanaged[Cdecl]<SendCreate*, IntPtr>)NativeLibrary.GetExport(lib, "NDIlib_send_create");
                _sendDestroy = (delegate* unmanaged[Cdecl]<IntPtr, void>)NativeLibrary.GetExport(lib, "NDIlib_send_destroy");
                _sendVideo = (delegate* unmanaged[Cdecl]<IntPtr, VideoFrame*, void>)NativeLibrary.GetExport(lib, "NDIlib_send_send_video_v2");
                _sendConnections = (delegate* unmanaged[Cdecl]<IntPtr, uint, int>)NativeLibrary.GetExport(lib, "NDIlib_send_get_no_connections");
                if (_initialize() == 0) { Status = "NDI initialization failed"; return false; }
                Available = true;
                Status = "NDI runtime: " + path;
                return true;
            }
            catch (Exception e)
            {
                Status = "NDI runtime could not be loaded: " + e.Message;
                return false;
            }
        }
    }

    public static IntPtr SendCreateNamed(string name)
    {
        var n = Marshal.StringToCoTaskMemUTF8(name);
        try
        {
            // No clocking by NDI: NetOutput paces the pictures itself.
            var s = new SendCreate { Name = n, Groups = IntPtr.Zero, ClockVideo = 0, ClockAudio = 0 };
            return _sendCreate(&s);
        }
        finally { Marshal.FreeCoTaskMem(n); }
    }

    public static void SendDestroy(IntPtr s) { if (s != IntPtr.Zero) _sendDestroy(s); }
    public static void SendVideo(IntPtr s, VideoFrame* f) => _sendVideo(s, f);
    public static int Connections(IntPtr s) => _sendConnections(s, 0);
}

/// <summary>One video sender, OMT or NDI, used only by the NetOutput thread
/// (Connections may be asked from the UI thread, hence the lock).</summary>
internal sealed unsafe class VideoSender : IDisposable
{
    private readonly bool _ndi;
    private readonly long _omt;
    private readonly IntPtr _ndiHandle;
    private readonly object _life = new();
    private bool _disposed;

    public string Address { get; }

    public VideoSender(bool ndi, string name)
    {
        _ndi = ndi;
        if (ndi)
        {
            if (!NdiNative.Load()) throw new InvalidOperationException(NdiNative.Status);
            _ndiHandle = NdiNative.SendCreateNamed(name);
            // Same NDI name twice on one PC makes create fail (CuePlayer 0.1.0.4).
            if (_ndiHandle == IntPtr.Zero) throw new InvalidOperationException("NDIlib_send_create failed (name already in use?)");
            Address = name;
        }
        else
        {
            _omt = OmtNative.omt_send_create(name, OmtNative.QualityDefault);
            if (_omt == 0) throw new InvalidOperationException("omt_send_create failed");
            var buf = new byte[512];
            var n = OmtNative.omt_send_getaddress(_omt, buf, buf.Length);
            Address = n > 1 ? Encoding.UTF8.GetString(buf, 0, n - 1) : name;
        }
    }

    /// <summary>Receivers connected (OMT and NDI both count 2 per receiver:
    /// video and audio/metadata connection).</summary>
    public int Connections
    {
        get
        {
            lock (_life)
            {
                if (_disposed) return 0;
                return _ndi ? NdiNative.Connections(_ndiHandle) : OmtNative.omt_send_connections(_omt);
            }
        }
    }

    /// <summary>One BGRA picture (alpha ignored). <paramref name="timestamp"/> in 100 ns units.</summary>
    public void Send(IntPtr pixels, int width, int height, int stride, int rateN, int rateD, long timestamp)
    {
        if (_ndi)
        {
            var f = new NdiNative.VideoFrame
            {
                Width = width, Height = height, FourCc = NdiNative.FourCcBgrx,
                RateN = rateN, RateD = rateD, Aspect = (float)width / height,
                FrameFormat = NdiNative.FormatProgressive, Timecode = NdiNative.TimecodeSynthesize,
                Data = pixels, Stride = stride,
            };
            NdiNative.SendVideo(_ndiHandle, &f);
        }
        else
        {
            var f = new OmtNative.MediaFrame
            {
                Type = OmtNative.FrameTypeVideo, Timestamp = timestamp, Codec = OmtNative.CodecBgra,
                Width = width, Height = height, Stride = stride,
                FrameRateN = rateN, FrameRateD = rateD, AspectRatio = (float)width / height,
                ColorSpace = OmtNative.ColorSpaceBt709, Data = pixels, DataLength = stride * height,
            };
            OmtNative.omt_send(_omt, ref f);
        }
    }

    public void Dispose()
    {
        lock (_life)
        {
            if (_disposed) return;
            _disposed = true;
            if (_ndi) NdiNative.SendDestroy(_ndiHandle); else OmtNative.omt_send_destroy(_omt);
        }
    }
}
