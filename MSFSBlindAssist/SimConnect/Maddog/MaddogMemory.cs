using System.Text;
using MSFSBlindAssist.Services.WasmMemory;
using MSFSBlindAssist.Utils.Logging;

namespace MSFSBlindAssist.SimConnect.Maddog;

/// <summary>One overhead annunciator message.</summary>
/// <param name="Category">1 electrical, 2 ice, 4 engine, 8 flight controls, 16 miscellaneous, 32 hydraulic, 64 monitor, 128 door.</param>
internal sealed record MaddogMessage(int Id, int Category, string Text, bool Active);

/// <summary>
/// READ-ONLY view of the Maddog module's memory inside the simulator. Two things have no other way out: the overhead annunciator's
/// message table, and the fonts the tablet is drawn with. Nothing here is a fixed address: the module is found by its own
/// variable name and the table by its first message, so each variant and version is located for itself; a table that does not
/// check out reads as "not available", never as "no messages".
/// </summary>
internal sealed class MaddogMemory : IDisposable
{
    public const int RecordSize = 64, TextAt = 32, ActiveAt = 8;
    private const int ModuleBytes = 256 << 20;
    private static readonly byte[] ModuleMark = "CM1_FMS_event"u8.ToArray();
    private static readonly byte[] FirstMessage = "AC CROSSTIE LOCKOUT\0"u8.ToArray();

    private readonly object _lock = new();
    private SimProcess? _process;
    private ulong _module;
    private ulong _table;
    private int _tableBytes;
    private DateTime _nextSearch = DateTime.MinValue;

    /// <summary>The messages, or null when the table could not be read. The first call scans the module (about a second): never
    /// on the UI thread.</summary>
    public IReadOnlyList<MaddogMessage>? ReadMessages()
    {
        lock (_lock)
        {
            if (_table != 0 && Read(_table, _tableBytes) is { } now && ParseTable(now) is { Count: > 0 } quick) return quick;
            _table = 0;
            if (DateTime.UtcNow < _nextSearch) return null;
            _nextSearch = DateTime.UtcNow.AddSeconds(15);
            var module = ReadModuleCore();
            if (module == null) return null;
            if (FindTable(module) is not { } at) { Log.Info("maddog", "annunciator table not found"); return null; }
            _table = _module + (ulong)at.Offset;
            _tableBytes = at.Length;
            Log.Info("maddog", $"annunciator table: {at.Length / RecordSize} messages");
            return ParseTable(module.AsSpan(at.Offset, at.Length));
        }
    }

    /// <summary>The module's memory (the drawn fonts live in it); null when it is not loaded.</summary>
    public byte[]? ReadModule() { lock (_lock) return ReadModuleCore(); }

    internal static (int Offset, int Length)? FindTable(ReadOnlySpan<byte> m)
    {
        for (int from = 0; from < m.Length;)
        {
            int i = m[from..].IndexOf(FirstMessage);
            if (i < 0) return null;
            int at = from + i - TextAt;
            from += i + 1;
            if (at < 0 || !IsRecord(m, at)) continue;
            int start = at, end = at + RecordSize;
            while (start >= RecordSize && IsRecord(m, start - RecordSize)) start -= RecordSize;
            while (IsRecord(m, end)) end += RecordSize;
            if ((end - start) / RecordSize >= 20) return (start, end - start);
        }
        return null;
    }

    private static bool IsRecord(ReadOnlySpan<byte> m, int at)
    {
        if (at < 0 || at + RecordSize > m.Length) return false;
        int id = BitConverter.ToInt32(m[at..]), category = BitConverter.ToInt32(m[(at + 4)..]), active = BitConverter.ToInt32(m[(at + ActiveAt)..]);
        return id is > 0 and < 200 && category is > 0 and <= 255 && active is 0 or 1 && m[at + TextAt] is >= (byte)'A' and <= (byte)'Z';
    }

    internal static IReadOnlyList<MaddogMessage> ParseTable(ReadOnlySpan<byte> t)
    {
        var list = new List<MaddogMessage>();
        for (int at = 0; IsRecord(t, at); at += RecordSize)
        {
            string text = Encoding.Latin1.GetString(t.Slice(at + TextAt, RecordSize - TextAt)).Split('\0')[0].Trim();
            list.Add(new(BitConverter.ToInt32(t[at..]), BitConverter.ToInt32(t[(at + 4)..]), text, BitConverter.ToInt32(t[(at + ActiveAt)..]) != 0));
        }
        return list;
    }

    private byte[]? ReadModuleCore()
    {
        if (_process == null && (_process = SimProcess.TryOpen("FlightSimulator2024", out _)) == null) return null;
        if (_module == 0 || Read(_module, 4096) == null)
        {
            _module = 0;
            // A WASM module lives in one reservation of 4 GB or more. The variable name alone is not proof: MobiFlight's
            // module holds every L:var name it has been asked to write, this one included (Daniel, 2026-12-21). The one that
            // also holds the annunciator message table is the Maddog's; with none, the first named one, as before.
            ulong first = 0;
            foreach (var g in _process.Regions().Where(r => r.AllocationBase != 0).GroupBy(r => r.AllocationBase).ToList())
            {
                if (g.Max(r => r.BaseAddress + r.Size) - g.Key < 1UL << 32) continue;
                if (Copy(g.Key, 2 << 20).AsSpan().IndexOf(ModuleMark) < 0) continue;
                if (first == 0) first = g.Key;
                var whole = Copy(g.Key, ModuleBytes);
                if (FindTable(whole) != null) { _module = g.Key; return whole; }
            }
            _module = first;
            if (_module == 0) { _process.Dispose(); _process = null; return null; }
        }
        return Copy(_module, ModuleBytes);
    }

    private byte[] Copy(ulong origin, int max)
    {
        var regions = _process!.Regions().Where(r => r.AllocationBase == origin && r.IsCommitted && r.IsReadable && r.BaseAddress - origin < (ulong)max).ToList();
        if (regions.Count == 0) return Array.Empty<byte>();
        var buffer = new byte[(int)Math.Min((ulong)max, regions.Max(r => r.BaseAddress + r.Size) - origin)];
        foreach (var r in regions)
        {
            int at = (int)(r.BaseAddress - origin);
            long size = Math.Min((long)r.Size, buffer.Length - at);
            for (long o = 0; o < size; o += 1 << 20)
                _process.TryRead(r.BaseAddress + (ulong)o, buffer.AsSpan(at + (int)o, (int)Math.Min(1 << 20, size - o)));
        }
        return buffer;
    }

    private byte[]? Read(ulong address, int size)
    {
        var b = new byte[size];
        return _process != null && _process.TryRead(address, b) ? b : null;
    }

    public void Dispose()
    {
        lock (_lock) { _process?.Dispose(); _process = null; _module = _table = 0; }
    }
}
