using System.Buffers.Binary;
using System.Text;

namespace MSFSBlindAssist.Services.NanoVg;

/// <summary>One glyph of a font, as the aircraft's font stash keeps it in the module's memory (a fontstash FONSglyph record,
/// 32 bytes: u32 codepoint, i32 index, i32 next, i16 size x10, i16 blur, i16 x0 y0 x1 y1 in the font atlas, i16 xadv x10,
/// xoff, yoff). The box is one atlas pixel bigger on every side than the quad the renderer cuts from it (measured
/// 2026-11-20: the quad's uv times the atlas size is the box inset by one).</summary>
public readonly record struct NvgFontGlyph(char Char, int Size, int X0, int Y0, int X1, int Y1, int XAdvance, int XOffset);

/// <summary>One display's font table: its glyphs keyed by the atlas box a quad shows (the record's box inset by one).</summary>
public sealed class NvgFontTable
{
    public NvgFontTable(uint address, IReadOnlyDictionary<(int, int, int, int), NvgFontGlyph> glyphs)
    {
        Address = address;
        Glyphs = glyphs;
    }

    /// <summary>The linear address of the table's first record (it identifies the table between reads).</summary>
    public uint Address { get; }
    public IReadOnlyDictionary<(int, int, int, int), NvgFontGlyph> Glyphs { get; }
}

/// <summary>A NanoVG draw call as the sim's renderer records it (80 bytes, measured 2026-11-26): type, image (the font atlas
/// for text), the call's paths, its triangle vertices, and a pointer to its paint (scissor, colour).</summary>
public readonly record struct NvgCall(int Type, int Image, int PathOffset, int PathCount, int TriangleOffset, int TriangleCount, ulong Paint)
{
    /// <summary>NanoVG's triangle call, the one text is drawn with (fills are 1-2, strokes 3, by the sim's numbering).</summary>
    public const int Triangles = 4;
    public bool IsText => Type == Triangles && Image != 0 && TriangleCount >= 6;
}

/// <summary>A glyph as drawn: its character (or '?' when no table names it) and its box on the screen.</summary>
public readonly record struct NvgDrawnGlyph(char Char, float X0, float Y0, float X1, float Y1)
{
    public float CentreX => (X0 + X1) / 2;
    public float CentreY => (Y0 + Y1) / 2;
}

/// <summary>One text the display drew (one nvgText call): its characters with spaces put back from the font's advances,
/// its glyph boxes, its paint colour, and whether the scissor in force hides it.</summary>
public sealed record NvgDrawnText(string Text, IReadOnlyList<NvgDrawnGlyph> Glyphs, NvgRgba Colour, bool Clipped, int Call, uint Table)
{
    public float Left => Glyphs.Count == 0 ? 0 : Glyphs.Min(g => g.X0);
    public float Right => Glyphs.Count == 0 ? 0 : Glyphs.Max(g => g.X1);
    public float Top => Glyphs.Count == 0 ? 0 : Glyphs.Min(g => g.Y0);
    /// <summary>The baseline (the lowest glyph bottom; descenders are rare in these all-capital fonts).</summary>
    public float Bottom => Glyphs.Count == 0 ? 0 : Glyphs.Max(g => g.Y1);
    public int Unknown => Glyphs.Count(g => g.Char == '?');
    public string ColourName => NvgRgba.NameOf(Colour);
}

/// <summary>
/// Reads what a WASM gauge drew from the sim's own NanoVG renderer, read-only. The sim keeps, per NanoVG context, the last
/// frame's draw calls, paths, vertices and paints; text is a triangle call whose vertices are six per glyph, each glyph a
/// rectangle cut from the font atlas, so the atlas box says which character it is (looked up in the module's font tables).
/// Pure: the bytes are handed in, nothing here touches the process.
/// </summary>
public static class NvgDrawList
{
    public const int CallSize = 80, PathSize = 16, VertexSize = 16, PaintSize = 184;
    /// <summary>The font atlas's side in pixels (measured).</summary>
    public const int AtlasSize = 512;

    /// <summary>The calls of the last frame, in order. The renderer resets its counts at the end of a frame but leaves the
    /// records, so a longer earlier frame can leave records after this one's: the frame ends at the first record whose type is
    /// not a NanoVG call, or whose vertices do not start where the frame's last ones ended (each frame's vertices are handed
    /// out in order, so a leftover record's start lands somewhere else).</summary>
    public static IReadOnlyList<NvgCall> ParseCalls(ReadOnlySpan<byte> calls, ReadOnlySpan<byte> paths)
    {
        var result = new List<NvgCall>();
        int end = 0;
        for (int i = 0; (i + 1) * CallSize <= calls.Length; i++)
        {
            var c = calls.Slice(i * CallSize, CallSize);
            int type = I32(c, 0), image = I32(c, 4), po = I32(c, 8), pc = I32(c, 12), to = I32(c, 16), tc = I32(c, 20);
            if (type is < 1 or > 5 || po < 0 || pc < 0 || to < 0 || tc < 0) break;
            int lo = int.MaxValue, hi = -1;
            if (pc > 0 && (long)(po + pc) * PathSize <= paths.Length)
                for (int k = po; k < po + pc; k++)
                {
                    var p = paths.Slice(k * PathSize, PathSize);
                    int fo = I32(p, 0), fc = I32(p, 4), so = I32(p, 8), sc = I32(p, 12);
                    if (fc > 0) { lo = Math.Min(lo, fo); hi = Math.Max(hi, fo + fc); }
                    if (sc > 0) { lo = Math.Min(lo, so); hi = Math.Max(hi, so + sc); }
                }
            if (tc > 0) { lo = Math.Min(lo, to); hi = Math.Max(hi, to + tc); }
            if (hi >= 0)
            {
                if (result.Count > 0 && lo != end) break;
                end = hi;
            }
            result.Add(new NvgCall(type, image, po, pc, to, tc, BinaryPrimitives.ReadUInt64LittleEndian(c.Slice(24, 8))));
        }
        return result;
    }

    /// <summary>The vertex range a call's paths and triangles use (for shapes: an arrow's triangle is a fill).</summary>
    public static IEnumerable<(float X, float Y)> FillPoints(NvgCall call, ReadOnlySpan<byte> paths, ReadOnlySpan<byte> verts)
    {
        var points = new List<(float, float)>();
        if (call.PathCount <= 0 || (long)(call.PathOffset + call.PathCount) * PathSize > paths.Length) return points;
        for (int k = call.PathOffset; k < call.PathOffset + call.PathCount; k++)
        {
            var p = paths.Slice(k * PathSize, PathSize);
            int fo = I32(p, 0), fc = I32(p, 4);
            for (int v = fo; v < fo + fc && (v + 1) * VertexSize <= verts.Length; v++)
                points.Add((F32(verts, v * VertexSize), F32(verts, v * VertexSize + 4)));
        }
        return points;
    }

    /// <summary>The paint's fill colour (NanoVG's innerCol, floats 24-27 of the paint).</summary>
    public static NvgRgba PaintColour(ReadOnlySpan<byte> paint) => paint.Length < PaintSize
        ? new NvgRgba(1, 1, 1, 1)
        : new NvgRgba(F32(paint, 96), F32(paint, 100), F32(paint, 104), F32(paint, 108));

    /// <summary>Whether a point is outside the paint's scissor. NanoVG stores the scissor as the inverse of its transform (a
    /// 3x4 matrix, floats 0-11) and its half extent (floats 32-33): a point is inside when the inverse takes it within the
    /// extent. With no scissor the matrix is zero and the extent one, which keeps every point inside.</summary>
    public static bool OutsideScissor(ReadOnlySpan<byte> paint, float x, float y)
    {
        if (paint.Length < PaintSize) return false;
        float a = F32(paint, 0), b = F32(paint, 4), c = F32(paint, 16), d = F32(paint, 20), e = F32(paint, 32), f = F32(paint, 36);
        float ex = F32(paint, 128), ey = F32(paint, 132);
        float qx = a * x + c * y + e, qy = b * x + d * y + f;
        return Math.Abs(qx) > ex + 0.5f || Math.Abs(qy) > ey + 0.5f;
    }

    /// <summary>A text call's glyphs (six vertices each: x, y, u, v; the first and second vertices are opposite corners).</summary>
    public static IReadOnlyList<(float X0, float Y0, float X1, float Y1, (int, int, int, int) Key)> Quads(NvgCall call, ReadOnlySpan<byte> verts)
    {
        var quads = new List<(float, float, float, float, (int, int, int, int))>();
        for (int g = 0; g + 6 <= call.TriangleCount; g += 6)
        {
            int at = (call.TriangleOffset + g) * VertexSize;
            if (at + 6 * VertexSize > verts.Length) break;
            float x0 = F32(verts, at), y0 = F32(verts, at + 4), u0 = F32(verts, at + 8), v0 = F32(verts, at + 12);
            float x1 = F32(verts, at + 16), y1 = F32(verts, at + 20), u1 = F32(verts, at + 24), v1 = F32(verts, at + 28);
            quads.Add((x0, y0, x1, y1, (Atlas(u0), Atlas(v0), Atlas(u1), Atlas(v1))));
        }
        return quads;
    }

    private static int Atlas(float uv) => (int)MathF.Round(uv * AtlasSize);

    /// <summary>Decodes a text call with the table that names the most of its glyphs (ties go to <paramref name="preferred"/>,
    /// the table this display used last), putting spaces back where the next glyph's pen position lies a quarter em or more
    /// past the previous glyph's advance (a space draws nothing, so only the gap tells).</summary>
    public static NvgDrawnText? DecodeText(NvgCall call, ReadOnlySpan<byte> verts, ReadOnlySpan<byte> paint,
        IReadOnlyList<NvgFontTable> tables, int index, uint preferred = 0)
    {
        var quads = Quads(call, verts);
        if (quads.Count == 0) return null;
        NvgFontTable? best = null;
        int bestHits = 0;
        foreach (var t in tables)
        {
            int hits = 0;
            foreach (var q in quads) if (t.Glyphs.ContainsKey(q.Key)) hits++;
            if (hits > bestHits || hits == bestHits && hits > 0 && t.Address == preferred) { best = t; bestHits = hits; }
        }
        var glyphs = new List<NvgDrawnGlyph>(quads.Count);
        var sb = new StringBuilder(quads.Count + 4);
        float? nextPen = null;
        float lastSize = 0;
        foreach (var q in quads)
        {
            if (best != null && best.Glyphs.TryGetValue(q.Key, out var fg))
            {
                // Screen pixels per atlas pixel: the quad is the record's box less one pixel each side.
                float scale = (q.X1 - q.X0) / Math.Max(1, fg.X1 - fg.X0 - 2);
                float pen = q.X0 - (fg.XOffset + 1) * scale;
                float em = fg.Size / 10f * scale;
                if (nextPen is float np && pen - np > 0.25f * em) sb.Append(' ');
                sb.Append(fg.Char);
                nextPen = pen + fg.XAdvance / 10f * scale;
                lastSize = em;
            }
            else
            {
                // Unknown glyph: fall back to a gap rule against the previous glyph.
                if (glyphs.Count > 0 && q.X0 - glyphs[^1].X1 > Math.Max(4, 0.3f * lastSize)) sb.Append(' ');
                sb.Append('?');
                nextPen = null;
            }
            glyphs.Add(new NvgDrawnGlyph(sb[^1], q.X0, q.Y0, q.X1, q.Y1));
        }
        float cx = (glyphs.Min(g => g.X0) + glyphs.Max(g => g.X1)) / 2, cy = (glyphs.Min(g => g.Y0) + glyphs.Max(g => g.Y1)) / 2;
        return new NvgDrawnText(sb.ToString().Trim(), glyphs, PaintColour(paint), OutsideScissor(paint, cx, cy), index, best?.Address ?? 0);
    }

    /// <summary>The font tables in a module's memory: every run of FONSglyph-shaped records, a table being records no more than
    /// 4 KB apart. Tables grow as a display shows new characters, so read them again when a glyph is not named.</summary>
    public static IReadOnlyList<NvgFontTable> FontTables(IEnumerable<(uint Linear, ReadOnlyMemory<byte> Bytes)> pieces)
    {
        var records = new List<(uint At, NvgFontGlyph Glyph)>();
        foreach (var (linear, mem) in pieces)
        {
            var d = mem.Span;
            for (int i = 0; i + 32 <= d.Length; i += 4)
            {
                uint cp = BinaryPrimitives.ReadUInt32LittleEndian(d.Slice(i, 4));
                if (cp < 32 || cp >= 0x2600) continue;
                short size = I16(d, i + 12), blur = I16(d, i + 14);
                // size is pixels x10 and need not be whole: the RMPs' font is 105.6 px (1056, measured 2026-11-26)
                if (size <= 40 || size >= 3000 || blur != 0) continue;
                short x0 = I16(d, i + 16), y0 = I16(d, i + 18), x1 = I16(d, i + 20), y1 = I16(d, i + 22);
                if (x0 < 0 || y0 < 0 || x1 <= x0 + 1 || y1 <= y0 + 1 || x1 > 2048 || y1 > 2048 || x1 - x0 >= 200 || y1 - y0 >= 200) continue;
                // the record's index is the glyph's in its font (small and positive), its next a hash chain link (-1 or an index)
                int index = I32(d, i + 4), next = I32(d, i + 8);
                if (index < 0 || index > 100000 || next < -1 || next > 100000) continue;
                records.Add((linear + (uint)i, new NvgFontGlyph((char)cp, size, x0, y0, x1, y1, I16(d, i + 24), I16(d, i + 26))));
            }
        }
        records.Sort((a, b) => a.At.CompareTo(b.At));
        var tables = new List<NvgFontTable>();
        var current = new Dictionary<(int, int, int, int), NvgFontGlyph>();
        uint start = 0, last = 0;
        foreach (var (at, g) in records)
        {
            if (current.Count > 0 && at - last > 4096)
            {
                tables.Add(new NvgFontTable(start, current));
                current = new();
            }
            if (current.Count == 0) start = at;
            current[(g.X0 + 1, g.Y0 + 1, g.X1 - 1, g.Y1 - 1)] = g;
            last = at;
        }
        if (current.Count > 0) tables.Add(new NvgFontTable(start, current));
        return tables;
    }

    /// <summary>Which way an arrow drawn inside a box points (+1 up, -1 down, 0 not an arrow): a triangle narrow at one end.</summary>
    public static int ArrowDirection(IReadOnlyList<(float X, float Y)> points)
    {
        if (points.Count < 3) return 0;
        float minY = points.Min(p => p.Y), maxY = points.Max(p => p.Y), h = maxY - minY;
        if (h < 3) return 0;
        static float Width(IEnumerable<(float X, float Y)> ps) { var l = ps.ToList(); return l.Count == 0 ? 0 : l.Max(p => p.X) - l.Min(p => p.X); }
        float top = Width(points.Where(p => p.Y <= minY + h * 0.2f)), bottom = Width(points.Where(p => p.Y >= maxY - h * 0.2f));
        if (top < bottom * 0.4f) return 1;
        if (bottom < top * 0.4f) return -1;
        return 0;
    }

    private static int I32(ReadOnlySpan<byte> s, int at) => BinaryPrimitives.ReadInt32LittleEndian(s.Slice(at, 4));
    private static short I16(ReadOnlySpan<byte> s, int at) => BinaryPrimitives.ReadInt16LittleEndian(s.Slice(at, 2));
    private static float F32(ReadOnlySpan<byte> s, int at) => BinaryPrimitives.ReadSingleLittleEndian(s.Slice(at, 4));
}
