// Live probe for the Leonardo Maddog X (MSFS 2024). A small local web server, so one long-lived process answers many
// questions: MaddogProbe VARFILE [port]. GET /vars?f=regex, /do?c=RPN[&ms=600][&drawn=1] (what changed), /cdu?n=1,
// /drawn[?f=regex], /events?c=a|b|c&gap=80 (several writes, each made unique).
using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.FlightSimulator.SimConnect;
using MSFSBlindAssist.Services.NanoVg;
using MSFSBlindAssist.Services.WasmMemory;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string dir = AppContext.BaseDirectory, dll = Path.Combine(dir, "SimConnect.dll");
if (!File.Exists(dll)) File.Copy(Path.Combine(dir, "SimConnect_msfs_2024.dll"), dll);
var names = File.ReadAllLines(args[0]).Where(l => l.Trim().Length > 0).Distinct().ToArray();
var vals = new System.Collections.Concurrent.ConcurrentDictionary<string, double>();
var links = new List<Link>();
for (int i = 0; i < names.Length; i += 450) links.Add(new Link(names[i..Math.Min(i + 450, names.Length)], vals, i == 0));
var main = links[0];
var drawn = new Drawn();
int seq = 0;
Thread.Sleep(1500);
Console.WriteLine($"{names.Length} names, {vals.Count} read");
var http = new HttpListener();
http.Prefixes.Add($"http://127.0.0.1:{(args.Length > 1 ? args[1] : "8899")}/");
http.Start();
while (true)
{
    var ctx = http.GetContext();
    string body;
    try { body = Answer(ctx.Request); } catch (Exception ex) { body = ex.ToString(); }
    var b = Encoding.UTF8.GetBytes(body + "\n");
    ctx.Response.ContentType = "text/plain; charset=utf-8";
    try { ctx.Response.OutputStream.Write(b); ctx.Response.Close(); } catch { }   // the caller went away
}

string Answer(HttpListenerRequest r)
{
    string Q(string k, string d = "") => r.QueryString[k] ?? d;
    var f = new Regex(Q("f", "."), RegexOptions.IgnoreCase);
    switch (r.Url!.AbsolutePath)
    {
        case "/vars": return string.Join("\n", vals.Where(v => f.IsMatch(v.Key) && (Q("nz") == "" || v.Value != 0)).OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => $"{v.Key}={v.Value:0.####}"));
        case "/cdu": return main.Cdu(Q("n", "1") == "2" ? 1 : 0);
        case "/drawn": return drawn.Read(f, Q("pos") != "");
        case "/calls": return drawn.Calls(Convert.ToUInt64(Q("x"), 16));
        case "/click":
        {
            string js = "(function(){var inst=[...document.querySelectorAll('wasm-instrument')].find(e=>(e.getAttribute('url')||'').indexOf('wasm_gauge=" + Q("g", "SCREEN8") + "&')>=0||(e.getAttribute('url')||'').slice(-" + Q("g", "SCREEN8").Length + ")=='" + Q("g", "SCREEN8") + "');if(!inst)return 'none '+[...document.querySelectorAll('wasm-instrument')].map(e=>e.getAttribute('url')).join(' ');var c=inst.querySelector('wasm-sim-canvas');if(!c||typeof c.OnMouseDown!=='function')return 'nocanvas';"
                + "var r=c.getBoundingClientRect();var ev={clientX:r.left+" + Q("x") + "*r.width/1024,clientY:r.top+" + Q("y") + "*r.height/768,button:" + Q("b", "0") + ",preventDefault:function(){}};c.onMouseMove(ev);c.OnMouseDown(ev);c.OnMouseUp(ev);c.onClick(ev);return 'ok '+r.width+'x'+r.height;})()";
            return MSFSBlindAssist.SimConnect.CoherentEvalClient.EvalFirstMatchAsync("WasmInstrument", js, x => x.Contains("ok ", StringComparison.Ordinal), CancellationToken.None).GetAwaiter().GetResult();
        }
        case "/raw": return drawn.Grep(Q("s"), int.Parse(Q("n", "200")));
        case "/eoap": return drawn.Eoap(Q("all") != "");
        case "/mem": return drawn.Dump(Q("a"), Q("t"));
        case "/do":
        {
            var before = vals.ToDictionary(v => v.Key, v => v.Value);
            var cdu0 = main.Cdu(0);
            var d0 = Q("drawn") != "" ? drawn.Read(f, false) : "";
            foreach (var c in Q("c").Split('|')) { main.Calc($"{++seq} 0 * {c}"); Thread.Sleep(int.Parse(Q("gap", "90"))); }
            Thread.Sleep(int.Parse(Q("ms", "700")));
            var sb = new StringBuilder();
            foreach (var v in vals.OrderBy(v => v.Key, StringComparer.Ordinal))
                if (Math.Abs(v.Value - before.GetValueOrDefault(v.Key)) > (Q("all") != "" ? 1e-4 : 0.02) && (Q("all") != "" || !Regex.IsMatch(v.Key, "AOA_PROBE|_needle|rmi_card|eng_rpm|wing_flex|ias_strip|stbyhor|rpm_percent|stabilizer_MD|yoke_|rudder"))) sb.AppendLine($"{v.Key}: {before.GetValueOrDefault(v.Key):0.###} -> {v.Value:0.###}");
            if (Q("cdu") != "") sb.AppendLine(main.Cdu(0)); else if (main.Cdu(0) != cdu0) sb.AppendLine("(CDU changed)");
            if (d0 != "") { var d1 = drawn.Read(f, false); var a = d0.Split('\n').ToHashSet(); foreach (var l in d1.Split('\n')) if (!a.Contains(l)) sb.AppendLine("+ " + l); }
            return sb.Length == 0 ? "(nothing changed)" : sb.ToString();
        }
    }
    return "?";
}

[StructLayout(LayoutKind.Sequential, Pack = 1)] struct Block { [MarshalAs(UnmanagedType.ByValArray, SizeConst = 450)] public double[] V; }
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi, Pack = 1)] struct Cmd { [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 1024)] public string S; }
[StructLayout(LayoutKind.Sequential, Pack = 1)] struct CduData { [MarshalAs(UnmanagedType.ByValArray, SizeConst = 680)] public byte[] B; }

sealed class Link
{
    enum D { Vars = 1, Cmd = 2, Cdu = 3 } enum C { Cmd = 10, Cdu1 = 11, Cdu2 = 12 } enum R { Vars = 20, Cdu1 = 21, Cdu2 = 22, Once1 = 23, Once2 = 24 }
    readonly SimConnect _sc; readonly string[] _names; readonly IDictionary<string, double> _vals; readonly byte[][] _cdu = { new byte[680], new byte[680] };
    public Link(string[] names, IDictionary<string, double> vals, bool main)
    {
        _names = names; _vals = vals;
        _sc = new SimConnect("MaddogProbe" + names[0], IntPtr.Zero, 0, null, 0);
        _sc.OnRecvException += (_, e) => Console.WriteLine("exception " + (SIMCONNECT_EXCEPTION)e.dwException);
        for (int i = 0; i < 450; i++) _sc.AddToDataDefinition(D.Vars, "L:" + (i < names.Length ? names[i] : names[0]), "number", SIMCONNECT_DATATYPE.FLOAT64, 0, (uint)i);
        _sc.RegisterDataDefineStruct<Block>(D.Vars);
        _sc.OnRecvSimobjectData += (_, e) => { var b = (Block)e.dwData[0]; for (int i = 0; i < _names.Length; i++) _vals[_names[i]] = b.V[i]; };
        _sc.RequestDataOnSimObject(R.Vars, D.Vars, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_PERIOD.VISUAL_FRAME, 0, 0, 4, 0);
        if (main)
        {
            _sc.MapClientDataNameToID("MobiFlight.Command", C.Cmd); _sc.AddToClientDataDefinition(D.Cmd, 0, 1024, 0, 0); _sc.RegisterStruct<SIMCONNECT_RECV_CLIENT_DATA, Cmd>(D.Cmd);
            _sc.MapClientDataNameToID("MaddogX CDU1 Data Atrb", C.Cdu1); _sc.MapClientDataNameToID("MaddogX CDU2 Data Atrb", C.Cdu2);
            _sc.AddToClientDataDefinition(D.Cdu, 0, 680, 0, 0); _sc.RegisterStruct<SIMCONNECT_RECV_CLIENT_DATA, CduData>(D.Cdu);
            _sc.OnRecvClientData += (_, e) => { int n = e.dwRequestID is (uint)R.Cdu2 or (uint)R.Once2 ? 1 : 0; _cdu[n] = ((CduData)e.dwData[0]).B; };
            foreach (var (c, r, o) in new[] { (C.Cdu1, R.Cdu1, R.Once1), (C.Cdu2, R.Cdu2, R.Once2) })
            {
                _sc.RequestClientData(c, o, D.Cdu, SIMCONNECT_CLIENT_DATA_PERIOD.ONCE, SIMCONNECT_CLIENT_DATA_REQUEST_FLAG.DEFAULT, 0, 0, 0);
                _sc.RequestClientData(c, r, D.Cdu, SIMCONNECT_CLIENT_DATA_PERIOD.ON_SET, SIMCONNECT_CLIENT_DATA_REQUEST_FLAG.CHANGED, 0, 0, 0);
            }
        }
        new Thread(() => { while (true) { try { _sc.ReceiveMessage(); } catch { } Thread.Sleep(5); } }) { IsBackground = true }.Start();
    }
    public void Calc(string rpn) => _sc.SetClientData(C.Cmd, D.Cmd, SIMCONNECT_CLIENT_DATA_SET_FLAG.DEFAULT, 0, new Cmd { S = "MF.SimVars.Set." + rpn });
    public string Cdu(int n)
    {
        var b = _cdu[n]; var sb = new StringBuilder($"type {b[0]} exec {b[1]} menu {b[2]} msg {b[3]} ofst {b[4]} disp {b[5]}\n");
        for (int r = 0; r < 14; r++)
        {
            for (int c = 0; c < 24; c++) { byte ch = b[8 + r * 24 + c]; sb.Append(ch < 32 ? ' ' : (char)ch); }
            sb.Append("  |"); for (int c = 0; c < 24; c++) sb.Append(b[344 + r * 24 + c] >= 0x80 ? 's' : b[344 + r * 24 + c] >= 0x10 ? 'R' : (char)('0' + (b[344 + r * 24 + c] & 15))); sb.Append('\n');
        }
        return sb.ToString();
    }
}

sealed class Drawn
{
    readonly NvgContextReader _nvg = new(); SimProcess _p; ulong _base; int _pid;
    byte[] Mem()
    {
        _p ??= SimProcess.TryOpen("FlightSimulator2024", out _);
        _pid = System.Diagnostics.Process.GetProcessesByName("FlightSimulator2024")[0].Id;
        if (_base == 0)
        {
            var groups = _p!.Regions().Where(r => r.AllocationBase != 0).GroupBy(r => r.AllocationBase).Where(g => g.Max(r => r.BaseAddress + r.Size) - g.Key >= 1UL << 32).ToList();
            foreach (var g in groups)
            {
                var m = Copy(g.Key, 2 << 20);
                if (m.AsSpan().IndexOf("CM1_FMS_event"u8) >= 0) { _base = g.Key; break; }
            }
            if (_base == 0) throw new Exception("module not found among " + groups.Count);
            Console.WriteLine($"module 0x{_base:x}");
        }
        return Copy(_base, 256 << 20);
    }
    byte[] Copy(ulong b, int max)
    {
        var regs = _p!.Regions().Where(r => r.AllocationBase == b && r.IsCommitted && r.IsReadable && r.BaseAddress - b < (ulong)max).ToList();
        var buf = new byte[regs.Count == 0 ? 0 : (int)Math.Min((ulong)max, regs.Max(r => r.BaseAddress + r.Size) - b)];
        foreach (var r in regs) { int at = (int)(r.BaseAddress - b); for (int o = 0; o < (int)Math.Min(r.Size, (ulong)(buf.Length - at)); o += 1 << 20) { int n = (int)Math.Min(1 << 20, Math.Min((long)r.Size - o, buf.Length - at - o)); _p.TryRead(r.BaseAddress + (ulong)o, buf.AsSpan(at + o, n)); } }
        return buf;
    }
    public string Grep(string s, int n)
    {
        var m = Mem(); var sb = new StringBuilder($"module {m.Length:x}\n"); int at = 0, k = 0; var needle = Encoding.ASCII.GetBytes(s);
        while (k++ < 20) { int i = m.AsSpan(at).IndexOf(needle); if (i < 0) break; i += at; sb.AppendLine($"{i:x}: " + Encoding.Latin1.GetString(m, i, Math.Min(n, m.Length - i)).Replace('\0', '.').Replace('\n', ' ')); at = i + 1; }
        return sb.ToString();
    }
    /// <summary>The overhead annunciator messages: 32 bytes of numbers (id, category, active, cue) then 32 of text.</summary>
    public string Eoap(bool all)
    {
        var m = Mem(); int i = m.AsSpan().IndexOf("AC CROSSTIE LOCKOUT\0"u8) - 32; var sb = new StringBuilder($"table at {i:x}\n");
        for (int at = i; at + 64 <= m.Length; at += 64)
        {
            int I(int o) => BitConverter.ToInt32(m, at + o);
            if (I(0) is < 8 or > 92) break;
            string t = Encoding.Latin1.GetString(m, at + 32, 32).Split('\0')[0];
            if (all || I(8) != 0) sb.AppendLine($"{I(0)} {t}: cat {I(4)} active {I(8)} {I(12)} {I(16)} {I(20)} {I(24)} {I(28)}");
        }
        return sb.ToString();
    }
    /// <summary>Numbers out of the module: a = comma separated decimal addresses, t = i (int) or d (double).</summary>
    public string Dump(string a, string t) { var m = Mem(); return string.Join("\n", a.Split(',').Select(int.Parse).Select(x => $"{x}: {(t == "d" ? BitConverter.ToDouble(m, x) : BitConverter.ToInt32(m, x))}")); }
    byte[] Abs(ulong a, int n) { var b = new byte[n]; return _p!.TryRead(a, b) ? b : Array.Empty<byte>(); }
    public string Calls(ulong ctx)
    {
        Mem();
        var h = Abs(ctx - 0x88, 0x88); ulong P(int o) => BitConverter.ToUInt64(h, o); int I(int o) => BitConverter.ToInt32(h, o);
        var sb = new StringBuilder($"calls {P(0):x} cap {I(8)} n {I(12)} paths {P(0x10):x} cap {I(0x18)} n {I(0x1c)} verts {P(0x20):x} cap {I(0x28)} n {I(0x2c)}\n");
        for (int o = 0x30; o < 0x88; o += 8) sb.Append($"{P(o):x} "); sb.Append('\n');
        var c = Abs(P(0), I(8) * 80);
        for (int i = 0; (i + 1) * 80 <= c.Length && i < 400; i++)
            sb.AppendLine($"{i}: type {BitConverter.ToInt32(c, i * 80)} img {BitConverter.ToInt32(c, i * 80 + 4)} path {BitConverter.ToInt32(c, i * 80 + 8)}+{BitConverter.ToInt32(c, i * 80 + 12)} tri {BitConverter.ToInt32(c, i * 80 + 16)}+{BitConverter.ToInt32(c, i * 80 + 20)} paint {BitConverter.ToUInt64(c, i * 80 + 24):x}");
        return sb.ToString();
    }
    public string Read(Regex f, bool pos)
    {
        var m = Mem();
        var tables = NvgDrawList.FontTables(new[] { (0u, (ReadOnlyMemory<byte>)m) });
        if (!_nvg.EnsureFound(_pid)) return _nvg.LastFailure;
        var sb = new StringBuilder($"{tables.Count} tables ({string.Join(",", tables.Select(t => t.Glyphs.Count))}), {_nvg.Contexts.Count} contexts\n");
        foreach (var fr in _nvg.ReadFrames(tables, null, pos))
        {
            var t = string.Join("\n", fr.Texts.Where(x => !x.Clipped).OrderBy(x => Math.Round(x.Top / 8)).ThenBy(x => x.Left).Select(x => "   " + (pos ? $"[{x.Left:0},{x.Top:0} {x.Right - x.Left:0}x{x.Bottom - x.Top:0} {x.ColourName}] " : "") + x.Text));
            string head = $"== {fr.Context:x} {fr.Width:0}x{fr.Height:0} calls {fr.Calls.Count} texts {fr.Texts.Count}";
            if (pos) t += string.Join("", fr.Fills.Select(x => $"\n   fill {x.Call} img {fr.Calls[x.Call].Image} {x.Points.Min(q => q.X):0},{x.Points.Min(q => q.Y):0} - {x.Points.Max(q => q.X):0},{x.Points.Max(q => q.Y):0}"));
            if (f.IsMatch(head + t)) sb.AppendLine(head + "\n" + t);
        }
        return sb.ToString();
    }
}
