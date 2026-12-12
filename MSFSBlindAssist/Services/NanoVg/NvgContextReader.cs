using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using MSFSBlindAssist.Utils.Logging;

namespace MSFSBlindAssist.Services.NanoVg;

/// <summary>One NanoVG context's last frame, read: its address, its first fill's size (the gauge's size: every gauge clears
/// itself with a full-size rectangle first), its calls and texts.</summary>
public sealed record NvgFrame(ulong Context, float Width, float Height, IReadOnlyList<NvgDrawnText> Texts, IReadOnlyList<NvgCall> Calls)
{
    /// <summary>Arrows and other filled shapes, kept as point lists by call, for shape questions (an arrow's direction).</summary>
    public IReadOnlyList<(int Call, IReadOnlyList<(float X, float Y)> Points)> Fills { get; init; } = Array.Empty<(int, IReadOnlyList<(float, float)>)>();
}

/// <summary>
/// Reads the sim's NanoVG contexts out of its process memory, read-only (QUERY_INFORMATION | VM_READ). The sim
/// keeps its NanoVG contexts in one pool (measured 2026-11-26, MSFS 2024: 42 records 0x1B0 apart in one 1 GB heap arena),
/// each starting with its id word, then NanoVG's own parameter block: edge antialias = 1 and the renderer's thirteen
/// callbacks, all pointers into the sim's executable. That shape is what is searched for, never an address: the search reads
/// the sim's big heap arenas once (about 10 s, off the UI thread), and the pool is then re-checked on every read and searched
/// again only when it has moved. The renderer's records sit just before the parameter block: the calls array (and its
/// capacity) at -0x88, the paths at -0x78, the vertices at -0x68 (every one is checked by shape before use).
/// </summary>
public sealed class NvgContextReader : IDisposable
{
    private const uint ProcessQueryInformation = 0x0400, ProcessVmRead = 0x0010;
    private const uint MemCommit = 0x1000, MemFree = 0x10000, MemPrivate = 0x20000, MemImage = 0x1000000, PageReadWrite = 0x04;
    private const int CallbackCount = 13;
    private const int MaxCalls = 4096, MaxVertices = 1 << 20;

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryBasicInformation64
    {
        public ulong BaseAddress, AllocationBase;
        public uint AllocationProtect, Alignment1;
        public ulong RegionSize;
        public uint State, Protect, Type, Alignment2;
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern UIntPtr VirtualQueryEx(IntPtr h, UIntPtr address, out MemoryBasicInformation64 info, UIntPtr length);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern unsafe bool ReadProcessMemory(IntPtr h, UIntPtr address, byte* buffer, UIntPtr size, out UIntPtr read);

    private IntPtr _handle;
    private int _pid;
    private ulong _exeLow, _exeHigh;
    private ulong[]? _callbacks;
    private List<ulong> _contexts = new();

    /// <summary>Why the last search or read found nothing (for the log and the probe).</summary>
    public string LastFailure { get; private set; } = "";

    /// <summary>The contexts found (the address of each one's id word), in pool order.</summary>
    public IReadOnlyList<ulong> Contexts => _contexts;

    /// <summary>Opens the sim (when not yet open) and finds the context pool when it is not known or no longer has its shape.
    /// Slow the first time (about 10 s): call it off the UI thread.</summary>
    public bool EnsureFound(int pid)
    {
        if (_handle != IntPtr.Zero && _pid != pid) Close();
        if (_handle == IntPtr.Zero)
        {
            _handle = OpenProcess(ProcessQueryInformation | ProcessVmRead, false, pid);
            if (_handle == IntPtr.Zero) { LastFailure = "the simulator could not be opened"; return false; }
            _pid = pid;
            _contexts.Clear();
            _callbacks = null;
        }
        if (_contexts.Count > 0 && StillThere()) return true;
        var sw = Stopwatch.StartNew();
        bool ok = Search();
        Log.Info("NanoVg", ok ? $"found {_contexts.Count} NanoVG contexts in {sw.ElapsedMilliseconds} ms" : $"no NanoVG contexts ({LastFailure}), {sw.ElapsedMilliseconds} ms");
        return ok;
    }

    /// <summary>Every context's last frame that has text or a gauge-sized first fill. Unreadable contexts are skipped.</summary>
    public List<NvgFrame> ReadFrames(IReadOnlyList<NvgFontTable> tables, IDictionary<ulong, uint>? preferredTable = null, bool fills = false)
    {
        var frames = new List<NvgFrame>();
        foreach (var ctx in _contexts)
            if (ReadFrame(ctx, tables, preferredTable, fills) is { } f) frames.Add(f);
        return frames;
    }

    public NvgFrame? ReadFrame(ulong ctx, IReadOnlyList<NvgFontTable> tables, IDictionary<ulong, uint>? preferredTable = null, bool fills = false)
    {
        var head = Read(ctx - 0x88, 0x30);
        if (head.Length < 0x30) return null;
        ulong callsAt = U64(head, 0), pathsAt = U64(head, 0x10), vertsAt = U64(head, 0x20);
        int callCap = (int)U32(head, 0x08), pathCap = (int)U32(head, 0x18), vertCap = (int)U32(head, 0x28);
        if (vertsAt == 0 || callsAt == 0 || callCap is <= 0 or > MaxCalls || pathCap is < 0 or > MaxCalls * 16 || vertCap is <= 0 or > MaxVertices) return null;
        var calls = Read(callsAt, callCap * NvgDrawList.CallSize);
        var paths = pathsAt == 0 ? Array.Empty<byte>() : Read(pathsAt, pathCap * NvgDrawList.PathSize);
        var parsed = NvgDrawList.ParseCalls(calls, paths);
        if (parsed.Count == 0) return null;
        int vertEnd = 0;
        foreach (var c in parsed) vertEnd = Math.Max(vertEnd, c.TriangleOffset + c.TriangleCount);
        foreach (var c in parsed)
            if (c.PathCount > 0)
                for (int k = c.PathOffset; k < c.PathOffset + c.PathCount && (k + 1) * NvgDrawList.PathSize <= paths.Length; k++)
                {
                    var p = paths.AsSpan(k * NvgDrawList.PathSize);
                    vertEnd = Math.Max(vertEnd, Math.Max(BinaryPrimitives.ReadInt32LittleEndian(p) + BinaryPrimitives.ReadInt32LittleEndian(p[4..]),
                        BinaryPrimitives.ReadInt32LittleEndian(p[8..]) + BinaryPrimitives.ReadInt32LittleEndian(p[12..])));
                }
        var verts = Read(vertsAt, Math.Min(vertCap, Math.Max(vertEnd, 4)) * NvgDrawList.VertexSize);
        // The first fill is the gauge's clear: (0.5, 0.5), (0.5, H - 0.5), (W - 0.5, H - 0.5), ...
        float w = verts.Length >= 48 ? BinaryPrimitives.ReadSingleLittleEndian(verts.AsSpan(32)) + 0.5f : 0;
        float h = verts.Length >= 48 ? BinaryPrimitives.ReadSingleLittleEndian(verts.AsSpan(20)) + 0.5f : 0;
        // Paints are handed out in order from a few buffers: read each run of nearby paints in one go.
        var paintAts = parsed.Where(c => c.IsText && c.Paint != 0).Select(c => c.Paint).Distinct().OrderBy(a => a).ToList();
        var paintBlocks = new List<(ulong Base, byte[] Bytes)>();
        for (int i = 0; i < paintAts.Count;)
        {
            int j = i;
            while (j + 1 < paintAts.Count && paintAts[j + 1] - paintAts[j] <= 64 * 1024) j++;
            ulong span = paintAts[j] + NvgDrawList.PaintSize - paintAts[i];
            paintBlocks.Add((paintAts[i], Read(paintAts[i], (int)Math.Min(span, 4 << 20))));
            i = j + 1;
        }
        ReadOnlySpan<byte> PaintAt(ulong at)
        {
            foreach (var (b, bytes) in paintBlocks)
                if (at >= b && at - b + NvgDrawList.PaintSize <= (ulong)bytes.Length) return bytes.AsSpan((int)(at - b), NvgDrawList.PaintSize);
            return ReadOnlySpan<byte>.Empty;
        }
        uint preferred = preferredTable != null && preferredTable.TryGetValue(ctx, out var pt) ? pt : 0;
        var texts = new List<NvgDrawnText>();
        var fillList = new List<(int, IReadOnlyList<(float, float)>)>();
        for (int i = 0; i < parsed.Count; i++)
        {
            var c = parsed[i];
            if (c.IsText)
            {
                if (NvgDrawList.DecodeText(c, verts, PaintAt(c.Paint), tables, i, preferred) is { } t)
                {
                    texts.Add(t);
                    if (t.Table != 0) preferred = t.Table;
                }
            }
            else if (fills && c.PathCount > 0 && (Math.Abs(w - 768) < 2 && Math.Abs(h - 1024) < 2 || Math.Abs(w - 1024) < 2 && Math.Abs(h - 768) < 2))   // shapes only on MFD- and tablet-sized gauges
                fillList.Add((i, NvgDrawList.FillPoints(c, paths, verts).ToList()));
        }
        if (preferredTable != null && preferred != 0) preferredTable[ctx] = preferred;
        return new NvgFrame(ctx, w, h, texts, parsed) { Fills = fillList };
    }

    private bool StillThere()
    {
        if (_callbacks == null) return false;
        var probe = Read(_contexts[0] + 8, 8 * (1 + CallbackCount));
        if (probe.Length < 8 * (1 + CallbackCount) || U64(probe, 0) != 1) return false;
        for (int i = 0; i < CallbackCount; i++) if (U64(probe, 8 + 8 * i) != _callbacks[i]) return false;
        return true;
    }

    private bool Search()
    {
        _contexts.Clear();
        _callbacks = null;
        var images = new Dictionary<ulong, ulong>();
        var arenas = new Dictionary<ulong, (ulong Reserved, List<(ulong Base, ulong Size)> Committed)>();
        ulong address = 0;
        while (address < 0x7FFF_FFFF_FFFF)
        {
            if (VirtualQueryEx(_handle, (UIntPtr)address, out var m, (UIntPtr)Marshal.SizeOf<MemoryBasicInformation64>()) == UIntPtr.Zero) break;
            if (m.Type == MemImage && m.AllocationBase != 0) images[m.AllocationBase] = images.GetValueOrDefault(m.AllocationBase) + m.RegionSize;
            if (m.State != MemFree && m.Type == MemPrivate && m.AllocationBase != 0)
            {
                if (!arenas.TryGetValue(m.AllocationBase, out var a)) a = (0, new List<(ulong, ulong)>());
                a.Reserved += m.RegionSize;
                if (m.State == MemCommit && m.Protect == PageReadWrite) a.Committed.Add((m.BaseAddress, m.RegionSize));
                arenas[m.AllocationBase] = a;
            }
            if (m.RegionSize == 0) break;
            address = m.BaseAddress + m.RegionSize;
        }
        if (images.Count == 0) { LastFailure = "no executable image"; return false; }
        // The sim's executable is its largest image (FlightSimulator2024.exe, 226 MB, against the next at 90 MB).
        var exe = images.MaxBy(kv => kv.Value);
        _exeLow = exe.Key;
        _exeHigh = exe.Key + exe.Value;
        const int Chunk = 64 << 20;
        var buffer = new byte[Chunk];
        foreach (var (_, a) in arenas)
        {
            if (a.Reserved < 1UL << 30 || a.Reserved >= 4UL << 30) continue;
            foreach (var (b, size) in a.Committed)
                for (ulong off = 0; off < size; off += Chunk)
                {
                    int n = (int)Math.Min((ulong)Chunk, size - off);
                    int got = ReadInto(b + off, buffer, n);
                    if (got >= 8 * (2 + CallbackCount)) ScanChunk(buffer.AsSpan(0, got), b + off);
                }
        }
        if (_contexts.Count == 0) { LastFailure = "no NanoVG context found in the simulator's memory"; return false; }
        _contexts.Sort();
        return true;
    }

    private void ScanChunk(ReadOnlySpan<byte> d, ulong at)
    {
        var words = MemoryMarshal.Cast<byte, ulong>(d[..(d.Length / 8 * 8)]);
        int idx = 0;
        while (idx < words.Length - (1 + CallbackCount))
        {
            int k = words[idx..^(1 + CallbackCount)].IndexOf(1UL);
            if (k < 0) break;
            k += idx;
            idx = k + 1;
            if (k == 0) continue;
            bool all = true;
            for (int i = 1; i <= CallbackCount && all; i++) all = words[k + i] >= _exeLow && words[k + i] < _exeHigh;
            if (!all) continue;
            if (_callbacks == null) _callbacks = words.Slice(k + 1, CallbackCount).ToArray();
            else if (!words.Slice(k + 1, CallbackCount).SequenceEqual(_callbacks)) continue;
            _contexts.Add(at + (ulong)(k - 1) * 8);
        }
    }

    private unsafe int ReadInto(ulong address, byte[] buffer, int count)
    {
        fixed (byte* p = buffer)
            return ReadProcessMemory(_handle, (UIntPtr)address, p, (UIntPtr)count, out var got) || got != UIntPtr.Zero ? (int)got : 0;
    }

    private byte[] Read(ulong address, int count)
    {
        if (count <= 0 || address == 0) return Array.Empty<byte>();
        var b = new byte[count];
        int got = ReadInto(address, b, count);
        return got == count ? b : got > 0 ? b[..got] : Array.Empty<byte>();
    }

    private static ulong U64(byte[] b, int at) => BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(at));
    private static uint U32(byte[] b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at));

    private void Close()
    {
        if (_handle != IntPtr.Zero) CloseHandle(_handle);
        _handle = IntPtr.Zero;
        _contexts.Clear();
        _callbacks = null;
    }

    public void Dispose() => Close();
}
