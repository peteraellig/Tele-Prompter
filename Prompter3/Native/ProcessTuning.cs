using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Teleprompter.Native;

/// <summary>
/// Keeps Windows from parking the prompter on efficiency cores.
///
/// PresentMon, 2026-12-06: when the prompter missed a vblank, the display
/// path and the GPU were on time (0.2 ms GPU, independent flip), but the
/// render thread handed over its picture 33 ms after the previous one
/// instead of 16.7 ms — it woke up late or drew slowly on the CPU. Same
/// pattern as in FastVideo/FastIntercom/FastAudio: Windows power throttling
/// (EcoQoS) moves threads of a process whose window isn't in front onto
/// the slow E-cores. Here: process-wide opt-out (execution speed + honour
/// timer resolution), above-normal priority, and for the render thread
/// itself a thread-level opt-out plus MMCSS ("Games").
/// </summary>
internal static class ProcessTuning
{
    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    private const int ProcessPowerThrottling = 4;   // PROCESS_INFORMATION_CLASS
    private const int ThreadPowerThrottling = 3;    // THREAD_INFORMATION_CLASS
    private const uint ExecutionSpeed = 0x1;
    private const uint IgnoreTimerResolution = 0x4;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(IntPtr process, int infoClass, ref PowerThrottlingState info, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetThreadInformation(IntPtr thread, int infoClass, ref PowerThrottlingState info, int size);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentThread();

    [DllImport("avrt.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr AvSetMmThreadCharacteristicsW(string taskName, ref uint taskIndex);

    /// <summary>Process-wide, once at start. Returns whether throttling is off.</summary>
    public static bool ApplyToProcess()
    {
        try
        {
            using var p = Process.GetCurrentProcess();
            p.PriorityClass = ProcessPriorityClass.AboveNormal;
            var state = new PowerThrottlingState { Version = 1, ControlMask = ExecutionSpeed | IgnoreTimerResolution, StateMask = 0 };
            return SetProcessInformation(p.Handle, ProcessPowerThrottling, ref state, Marshal.SizeOf<PowerThrottlingState>());
        }
        catch
        {
            return false;
        }
    }

    /// <summary>For the calling (render) thread. Returns "throttle=…, mmcss=…" for the log.</summary>
    public static string ApplyToRenderThread()
    {
        var throttleOff = false;
        var mmcss = false;
        try
        {
            var state = new PowerThrottlingState { Version = 1, ControlMask = ExecutionSpeed, StateMask = 0 };
            throttleOff = SetThreadInformation(GetCurrentThread(), ThreadPowerThrottling, ref state, Marshal.SizeOf<PowerThrottlingState>());
        }
        catch { }
        try
        {
            uint index = 0;
            mmcss = AvSetMmThreadCharacteristicsW("Games", ref index) != IntPtr.Zero;
        }
        catch { }
        return $"threadThrottleOff={throttleOff} mmcss={mmcss}";
    }
}
