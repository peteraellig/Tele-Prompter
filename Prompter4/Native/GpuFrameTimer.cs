using System.Runtime.InteropServices;
using Vortice.Direct3D11;

namespace Teleprompter.Native;

/// <summary>
/// Measures how long the GPU itself spends on each frame (D3D11 timestamp
/// queries around the frame's drawing), read back a few frames later
/// without ever stalling. Tells apart "the GPU was slow on our frame"
/// (low clock, contention) from "the CPU drew slowly" or "our thread woke
/// up late". Render thread only.
/// </summary>
internal sealed class GpuFrameTimer : IDisposable
{
    private const int Slots = 8;

    private sealed class Slot
    {
        public ID3D11Query Disjoint = null!, Begin = null!, End = null!;
        public long Frame;
        public double CpuDrawMs;
        public bool Pending;
    }

    private readonly Slot[] _slots = new Slot[Slots];
    private readonly IntPtr _buf = Marshal.AllocHGlobal(16);
    private int _next;
    private Slot? _current;

    public GpuFrameTimer(ID3D11Device device)
    {
        for (var i = 0; i < Slots; i++)
        {
            _slots[i] = new Slot
            {
                Disjoint = device.CreateQuery(new QueryDescription(QueryType.TimestampDisjoint)),
                Begin = device.CreateQuery(new QueryDescription(QueryType.Timestamp)),
                End = device.CreateQuery(new QueryDescription(QueryType.Timestamp)),
            };
        }
    }

    /// <summary>Call right before the frame's drawing.</summary>
    public void BeginFrame(ID3D11DeviceContext ctx, long frame)
    {
        var slot = _slots[_next];
        if (slot.Pending) { _current = null; return; } // results not back yet: skip timing this frame
        _next = (_next + 1) % Slots;
        slot.Frame = frame;
        ctx.Begin(slot.Disjoint);
        ctx.End(slot.Begin);
        _current = slot;
    }

    /// <summary>Call right after EndDraw.</summary>
    public void EndFrame(ID3D11DeviceContext ctx, double cpuDrawMs)
    {
        var slot = _current;
        if (slot == null) return;
        ctx.End(slot.End);
        ctx.End(slot.Disjoint);
        slot.CpuDrawMs = cpuDrawMs;
        slot.Pending = true;
        _current = null;
    }

    /// <summary>Collects finished measurements (never waits).</summary>
    public void Poll(ID3D11DeviceContext ctx, List<(long Frame, double GpuMs, double CpuDrawMs)> results)
    {
        foreach (var slot in _slots)
        {
            if (!slot.Pending) continue;
            if (ctx.GetData(slot.Disjoint, _buf, 16, AsyncGetDataFlags.DoNotFlush).Code != 0) continue;
            var freq = Marshal.ReadInt64(_buf);
            var disjoint = Marshal.ReadInt32(_buf, 8) != 0;
            if (ctx.GetData(slot.Begin, _buf, 8, AsyncGetDataFlags.DoNotFlush).Code != 0) continue;
            var t0 = Marshal.ReadInt64(_buf);
            if (ctx.GetData(slot.End, _buf, 8, AsyncGetDataFlags.DoNotFlush).Code != 0) continue;
            var t1 = Marshal.ReadInt64(_buf);
            slot.Pending = false;
            if (disjoint || freq <= 0 || t1 < t0) continue;
            results.Add((slot.Frame, (t1 - t0) * 1000.0 / freq, slot.CpuDrawMs));
        }
    }

    public void Dispose()
    {
        foreach (var s in _slots)
        {
            if (s == null) continue;
            s.Disjoint.Dispose(); s.Begin.Dispose(); s.End.Dispose();
        }
        Marshal.FreeHGlobal(_buf);
    }
}
