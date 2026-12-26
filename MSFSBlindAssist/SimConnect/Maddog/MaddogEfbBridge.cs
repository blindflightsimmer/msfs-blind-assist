using System.Diagnostics;
using System.Globalization;
using MSFSBlindAssist.Services.NanoVg;
using MSFSBlindAssist.Aircraft.Maddog;
using MSFSBlindAssist.Utils.Logging;

namespace MSFSBlindAssist.SimConnect.Maddog;

/// <summary>
/// The Maddog's tablet for the shared accessible EFB window, as an IMcduBridge. READ from the module's own drawing (texts and
/// shapes, <see cref="NvgContextReader"/>), PRESSED through the tablet canvas's mouse handlers in the cockpit's Coherent view,
/// TYPED with Leonardo's tablet key command (70113). No camera, no real mouse. What each place on a page means is
/// <see cref="MaddogEfbPages"/>. The tablet does not say which page it shows, so the bridge goes to pages itself, from the
/// home screen. While the window is hidden nothing is read.
/// </summary>
internal sealed class MaddogEfbBridge : IMcduBridge, IDisposable
{
    private const int TickMs = 900, PowerCommand = 70111, HomeCommand = 70112, KeyCommand = 70113;
    private const char OptionSeparator = (char)0x1f;
    /// <summary>Empty on every page: a click here puts the on-screen keyboard away and takes the typed value.</summary>
    private static readonly (double X, double Y) Beside = (800, 690);

    public event EventHandler<EFBStateUpdateEventArgs>? StateUpdated;

    /// <summary>Sends calculator strings through the aircraft's paced queue; false when they cannot land.</summary>
    internal required Func<string[], Task<bool>> Send { get; init; }
    /// <summary>Given V1, VR, V2 and the four speed bugs (0 = leave).</summary>
    internal Func<double[], double[], Task<string>>? UseSpeeds { get; init; }
    /// <summary>Puts the pilot's latest SimBrief plan where the tablet and the FMS look for it; returns what to say.</summary>
    internal Func<CancellationToken, Task<string>>? FetchSimBrief { get; init; }

    private readonly MaddogMemory _memory = new();
    private readonly NvgContextReader _nvg = new();
    private readonly SynchronizationContext? _sync = SynchronizationContext.Current;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _wake = new(0, int.MaxValue);
    private readonly System.Collections.Concurrent.ConcurrentQueue<(string Command, Dictionary<string, string>? Payload)> _commands = new();
    private IReadOnlyList<NvgFontTable>? _fonts;
    private DateTime _fontsRead = DateTime.MinValue;
    private ulong _context;
    private volatile bool _active, _connected;
    private bool _started;
    private string _page = MaddogEfbPages.Home, _popup = "", _alert = "", _lastHash = "", _why = "";
    private int _alertNo;
    private EfbSnapshot _shown = EfbSnapshot.Empty;
    private Dictionary<int, Func<string?, CancellationToken, Task>> _actions = new();

    public MaddogEfbBridge() => _ = Task.Run(() => LoopAsync(_cts.Token));

    public bool IsBridgeConnected => _connected;

    public void SetActive(bool active)
    {
        _active = active;
        if (active) { _lastHash = ""; _wake.Release(); }
    }

    public void EnqueueCommand(string command, Dictionary<string, string>? payload = null)
    {
        _commands.Enqueue((command, payload));
        _wake.Release();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _memory.Dispose();
        _nvg.Dispose();
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await _wake.WaitAsync(TickMs, ct); } catch (OperationCanceledException) { return; }
            try
            {
                if (_active && !_started)
                {
                    // on, and on its home screen: from here on the bridge knows which page is up
                    if (await WakeAsync(ct) is { } failed) Say(failed);
                    await GoHomeAsync(ct);
                    _started = true;
                }
                while (_commands.TryDequeue(out var cmd)) await HandleAsync(cmd.Command, cmd.Payload, ct);
                if (_active) Refresh(force: false);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { Log.Debug("maddog", "tablet: " + ex.Message); }
        }
    }

    private async Task HandleAsync(string command, Dictionary<string, string>? payload, CancellationToken ct)
    {
        if (command == "get_display_elements") { Refresh(force: true); return; }
        if (command is not ("click_display_element" or "set_element_value")) return;
        if (payload == null || !payload.TryGetValue("index", out var s) || !int.TryParse(s, out int i) || !_actions.TryGetValue(i, out var act)) return;
        payload.TryGetValue("value", out var value);
        _alert = "";
        // switched off in the cockpit meanwhile
        if (Read() is { } now && !MaddogEfbPages.IsAwake(now))
        {
            string? failed = await WakeAsync(ct);
            await GoHomeAsync(ct);
            Say(failed ?? "The tablet was off and is on again, at its home screen. Choose the page again.");
            Refresh(force: true);
            return;
        }
        await act(command == "set_element_value" ? value : null, ct);
        await Task.Delay(250, ct);
        Refresh(force: true);
    }

    // ---------------- reading ----------------

    private EfbSnapshot? Read()
    {
        int pid = Process.GetProcessesByName("FlightSimulator2024").FirstOrDefault()?.Id ?? 0;
        if (pid == 0) { _why = "Microsoft Flight Simulator 2024 is not running"; return null; }
        if (_fonts == null && !ReadFonts()) return null;
        if (!_nvg.EnsureFound(pid)) { _why = "the aircraft's displays were not found"; return null; }
        NvgFrame? frame = _context == 0 ? null : _nvg.ReadFrame(_context, _fonts!, null, fills: true);
        // A remembered tablet that has gone dark is looked for again: both tablets are 1024 x 768, and after a panel state
        // load the one that comes on can be the OTHER one. Holding on to the dark one read "off" on every press, and the
        // power command (a toggle) then switched the lit tablet off and on with each page the pilot chose (2026-12-21).
        if (frame is not { Width: > 1000 and < 1040, Height: > 750 and < 790 } || frame.Calls.Count <= 4)
        {
            // the lit one: while it starts it draws a single picture, as few calls as the dark one's black rectangle
            frame = _nvg.ReadFrames(_fonts!, null, fills: true).Where(f => f.Width is > 1000 and < 1040 && f.Height is > 750 and < 790)
                .OrderByDescending(f => MaddogEfbPages.TabletRank(Snapshot(f), f.Calls.Count)).ThenBy(f => f.Context).FirstOrDefault();
            if (frame == null) { _why = "the tablet is not drawing. Look at the cockpit from the captain's seat, then press F5"; return null; }
            _context = frame.Calls.Count > 4 ? frame.Context : 0;
        }
        // a character drawn for the first time is not in the fonts read earlier
        if (frame.Texts.Any(t => t.Unknown > 0) && DateTime.UtcNow - _fontsRead > TimeSpan.FromSeconds(4) && ReadFonts())
            frame = _nvg.ReadFrame(frame.Context, _fonts!, null, fills: true) ?? frame;
        return Snapshot(frame);
    }

    private static EfbSnapshot Snapshot(NvgFrame frame) => new(
        frame.Texts.Where(t => !t.Clipped && t.Text.Trim().Length > 0).Select(t => new EfbText(t.Text, t.Left, t.Top, t.Right, t.Bottom)).ToList(),
        frame.Fills.Where(f => f.Points.Count > 0).Select(f => new EfbFill(frame.Calls[f.Call].Image,
            f.Points.Min(p => p.X), f.Points.Min(p => p.Y), f.Points.Max(p => p.X), f.Points.Max(p => p.Y))).ToList());

    private bool ReadFonts()
    {
        _fontsRead = DateTime.UtcNow;
        var module = _memory.ReadModule();
        if (module == null || module.Length == 0) { _why = "the Maddog is not loaded"; return false; }
        _fonts = NvgDrawList.FontTables(new[] { (0u, (ReadOnlyMemory<byte>)module) });
        return true;
    }

    // ---------------- the page as elements ----------------

    private void Refresh(bool force)
    {
        var snap = Read();
        _connected = snap != null;
        var data = new Dictionary<string, string>(StringComparer.Ordinal);
        var actions = new Dictionary<int, Func<string?, CancellationToken, Task>>();
        int n = 0;

        void Add(string text, string kind = "", string type = "", int level = 0, string value = "", string key = "", IReadOnlyList<string>? options = null,
            Func<string?, CancellationToken, Task>? act = null, string live = "")
        {
            int i = n++;
            data[$"items.{i}.aidx"] = (i + 1).ToString(CultureInfo.InvariantCulture);
            data[$"items.{i}.text"] = text;
            data[$"items.{i}.tag"] = data[$"items.{i}.role"] = "";
            data[$"items.{i}.value"] = value;
            data[$"items.{i}.type"] = type;
            data[$"items.{i}.clickable"] = act != null ? "true" : "false";
            data[$"items.{i}.kind"] = kind;
            data[$"items.{i}.level"] = level.ToString(CultureInfo.InvariantCulture);
            data[$"items.{i}.live"] = live;
            data[$"items.{i}.disabled"] = "false";
            data[$"items.{i}.key"] = key.Length > 0 ? key : "t:" + text;
            if (options != null) data[$"items.{i}.options"] = string.Join(OptionSeparator, options);
            if (type == "text") data[$"items.{i}.commit"] = "enter";
            if (act != null) actions[i + 1] = act;
        }
        void Head(string text) => Add(text, level: 2, key: "h:" + text);
        void Button(string text, Func<CancellationToken, Task> act, string? key = null) => Add(text, kind: "button", key: "b:" + (key ?? text), act: (_, c) => act(c));

        var page = MaddogEfbPages.Find(_page);
        data["page"] = _popup switch { "ofp" => "Choose a flight plan", "gsx" => "GSX menu", _ => page?.Name ?? "Tablet home" };
        if (_alert.Length > 0) Add(_alert, kind: "alert", key: "alert" + _alertNo, live: "assertive");
        if (snap == null) Add($"The tablet could not be read: {_why}.", kind: "alert", key: "unread", live: "assertive");
        else
        {
            _shown = snap;
            if (_popup == "ofp")
            {
                var rows = MaddogEfbPages.PlanList(snap);
                if (rows.Count == 0) Add("No flight plans are in the Maddog's Routes folder.");
                foreach (var (text, x, y) in rows)
                    Button(text, async c => { await ClickAsync(x, y, c); _popup = ""; await Task.Delay(2500, c); Say("Flight plan loaded into the tablet. Check the weights, then use instant load or boarding."); });
                Button("Close the list", async c => { await ClickAsync(396, 181, c); _popup = ""; });
            }
            else if (_popup == "gsx")
            {
                foreach (var (text, x, y) in MaddogEfbPages.GsxRows(snap))
                    if (y < 145) Head(text); else Button(text, async c => { await ClickAsync(x, y, c); await Task.Delay(1200, c); });
                if (MaddogEfbPages.GsxRows(snap).Count == 0) Add("The GSX menu is empty. GSX must be running, and the Maddog's GSX option switched on in its Load Manager.");
                Button("Close the GSX menu", async c => { await ClickAsync(743, 120, c); _popup = ""; });
            }
            else if (page != null) AddPage(page, snap);
        }

        Head("Pages");
        foreach (var p in MaddogEfbPages.Pages)
        {
            if (p.App == "Technical log" && !_hasLog) continue;
            var target = p;
            Button(p.Id == _page ? $"{p.Name} (current page)" : p.Name, c => OpenAsync(target, c), "page:" + p.Id);
        }

        string hash = string.Join("\n", data.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + "=" + k.Value));
        _actions = actions;
        if (!force && hash == _lastHash) return;
        _lastHash = hash;
        Post("fbw_efb_elements", data);

        void AddPage(EfbPage p, EfbSnapshot s)
        {
            string K(EfbControl c) => p.Id + ":" + c.Label;
            foreach (var c in p.Controls)
            {
                string value = MaddogEfbPages.Value(s, c.X, c.Y, c.Reach) ?? "";
                switch (c.Kind)
                {
                    case EfbKind.Heading: Head(c.Label); break;
                    case EfbKind.Value: if (value.Length > 0) Add($"{c.Label}: {value}", key: K(c)); break;
                    case EfbKind.Entry: Add(c.Label, type: "text", value: value, key: K(c), act: (v, t) => EnterAsync(c, v, t)); break;
                    case EfbKind.Cycle when c.Options != null: Add(c.Label, type: "select", value: value, key: K(c), options: c.Options, act: (v, t) => StepToAsync(c, v, t)); break;
                    // the values are not known beforehand (an airport's runways): typed, or stepped with the button
                    case EfbKind.Cycle:
                        Add(c.Label, type: "text", value: value, key: K(c), act: (v, t) => StepToAsync(c, v, t));
                        Button($"Next {c.Label.ToLowerInvariant()}{(value.Length > 0 ? $" (now {value})" : "")}", t => ClickAsync(c.X, c.Y, t), K(c) + ":next");
                        break;
                    case EfbKind.Toggle:
                        bool on = MaddogEfbPages.IsOn(s, c);
                        Add(c.Label, type: "checkbox", value: on ? "true" : "false", key: K(c), act: (_, t) => ClickAsync(c.X, c.Y, t));
                        break;
                    case EfbKind.Choice: Add(c.Label, type: "select", value: MaddogEfbPages.Chosen(s, c) ?? "", key: K(c), options: c.Options, act: (v, t) => ChooseAsync(c, v, t)); break;
                    case EfbKind.Area: Button($"{c.Label}: {(MaddogEfbPages.IsOn(s, c) ? c.On : c.Off)}", t => PressAreaAsync(c, t), K(c)); break;
                    case EfbKind.Button:
                        string state = p.Id == MaddogEfbPages.Ground ? MaddogEfbPages.Value(s, c.X, c.Y, 80) ?? "" : "";
                        Button(state.Length > 0 ? $"{c.Label}: {state}" : c.Label, async t =>
                        {
                            bool taken = await ClickAsync(c.X, c.Y, t);
                            if (c.Pressed != null) Say(taken ? c.Pressed : $"{c.Label}: the tablet did not take the press.");
                            await Task.Delay(1200, t);
                            if (c.Label != "Calculate") return;
                            // the old results are taken away at once, the new ones come a few seconds later
                            for (int w = 0; w < 24 && Read() is { } r && !HasResults(p, r); w++) await Task.Delay(250, t);
                            if (Read() is { } end && !HasResults(p, end)) Say("No result. Check that every field is filled in.");
                        }, K(c));
                        break;
                }
            }
            switch (p.Id)
            {
                case MaddogEfbPages.TakeOff or MaddogEfbPages.Landing:
                    if (MaddogEfbPages.HasAutoFill(s)) Button("Fill in from the flight plan", async t => { await ClickAsync(497, 285, t); await Task.Delay(1200, t); });
                    if (UseSpeeds != null && Speeds(p.Id, s) is { } sp) Button(p.Id == MaddogEfbPages.TakeOff ? "Set the speed bugs and the takeoff call-outs to these speeds" : "Set the speed bugs to these speeds",
                        async _ => Say(await UseSpeeds(sp.Calls, sp.Bugs)));
                    break;
                case MaddogEfbPages.Weight or MaddogEfbPages.Folder:
                    if (p.Id == MaddogEfbPages.Folder) AddFolder(s);
                    Head("Flight plan");
                    if (FetchSimBrief != null) Button("Get my latest SimBrief plan", async t => Say(await FetchSimBrief(t)));
                    var plans = MaddogEfbPages.PlanButtons(s);
                    for (int i = 0; i < plans.Count; i++)
                    {
                        var (x, y) = plans[i];
                        if (i == 0) Button("Load a flight plan into the tablet", async t => { await ClickAsync(x, y, t); _popup = "ofp"; await Task.Delay(800, t); });
                        else Button("Import from SimBrief with the Maddog's own importer", async t => { await ClickAsync(x, y, t); await Task.Delay(4000, t); });
                    }
                    break;
                case MaddogEfbPages.Doors:
                    string boarding = MaddogEfbPages.Value(s, 142, 308, 90) ?? "";
                    Button(boarding.Length > 0 ? boarding : "Start or stop boarding", async t => { await ClickAsync(142, 308, t); await Task.Delay(1000, t); }, "boarding");
                    AddGsx();
                    break;
                case MaddogEfbPages.Ground: AddGsx(); break;
                case MaddogEfbPages.Documents: AddDocuments(); break;
                case MaddogEfbPages.Log or MaddogEfbPages.LogHistory or MaddogEfbPages.LogDeferred or MaddogEfbPages.LogReport: AddLog(p, s); break;
            }
            if (p.Id is MaddogEfbPages.Folder or MaddogEfbPages.Documents or MaddogEfbPages.Log or MaddogEfbPages.LogHistory or MaddogEfbPages.LogDeferred or MaddogEfbPages.LogReport) return;
            var loose = MaddogEfbPages.Loose(s, p);
            if (loose.Count > 0) { Head("Also on the page"); foreach (var l in loose) Add(l); }
        }

        void AddGsx() => Button("GSX menu", async t => { await ClickAsync(142, 641, t); _popup = "gsx"; await Task.Delay(1200, t); });

        void AddFolder(EfbSnapshot s)
        {
            var text = MaddogEfbPages.FolderText(s);
            if (text.Count == 0) Add("The flight folder is empty. Load a flight plan first.");
            else
            {
                Head("Sections");
                foreach (var (name, x, y) in MaddogEfbPages.FolderSections(s)) Button(name, t => ClickAsync(x, y, t), "section:" + name);
                Head("Text");
                int row = 0;
                foreach (var line in text) Add(line, key: $"line{row++}:{line}");
                if (MaddogEfbPages.HasPageArrow(s, down: true)) Button("Next page", t => ClickAsync(995, 672, t));
                if (MaddogEfbPages.HasPageArrow(s, down: false)) Button("Previous page", t => ClickAsync(995, 96, t));
            }
        }

        void AddLog(EfbPage p, EfbSnapshot s)
        {
            var rows = MaddogEfbPages.Lines(s.Texts.Where(t => t.CY > 290));
            if (rows.Count == 0) Add("Nothing is listed.");
            foreach (var (text, x, y) in rows)
            {
                // a small button at the end of a row: request, defer, repair
                var button = s.Fills.FirstOrDefault(f => f.Image > 0 && f.W is > 110 and < 130 && f.H is > 18 and < 30 && Math.Abs((f.Y0 + f.Y1) / 2 - y) < 14);
                if (button != null) Button($"{text}: press its button", t => ClickAsync((button.X0 + button.X1) / 2, (button.Y0 + button.Y1) / 2, t), "log:" + text);
                else if (p.Id == MaddogEfbPages.LogReport) Button(text, t => ClickAsync(x, y, t), "log:" + text);
                else Add(text);
            }
        }

        void AddDocuments()
        {
            Add("The tablet shows its documents as pictures. These are the same documents as files, opened in your own reader.");
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Maddog X Files", "Docs");
            var files = Directory.Exists(root) ? Directory.GetFiles(root, "*.pdf", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList() : new();
            if (files.Count == 0) Add("No documents were found in the Maddog X Files folder.");
            foreach (var f in files)
            {
                string folder = Path.GetFileName(Path.GetDirectoryName(f)!);
                string name = Path.GetFileNameWithoutExtension(f).Replace('_', ' ');
                Button(folder == "Docs" ? name : $"{folder}, {name}", _ => { Process.Start(new ProcessStartInfo(f) { UseShellExecute = true }); return Task.CompletedTask; }, "doc:" + f);
            }
        }
    }

    private static bool HasResults(EfbPage p, EfbSnapshot s) => p.Controls.Any(c => c.Kind == EfbKind.Value && c.Label.StartsWith("Maximum", StringComparison.Ordinal) && MaddogEfbPages.Value(s, c.X, c.Y, c.Reach) != null);

    /// <summary>The speeds a performance page shows: the call-outs (V1, VR, V2) and the four bugs, lowest first.</summary>
    internal static (double[] Calls, double[] Bugs)? Speeds(string page, EfbSnapshot s)
    {
        double V(double x, double y) => double.TryParse(MaddogEfbPages.Value(s, x, y, 20), NumberStyles.None, CultureInfo.InvariantCulture, out double v) ? v : 0;
        double flap = V(757, 416), slat = V(757, 478), man = V(757, 540), low = V(757, 602);
        if (page == MaddogEfbPages.Landing) return low > 0 && man > 0 ? (Array.Empty<double>(), new[] { low, man, slat, flap }) : null;
        double v1 = V(537, 416), vr = V(537, 478), v2 = V(537, 540);
        return v1 > 0 && vr > 0 && v2 > 0 ? (new[] { v1, vr, v2 }, new[] { v1, v2, flap, slat }) : null;
    }

    // ---------------- going places ----------------

    private bool _hasLog;

    /// <summary>The power command is a TOGGLE whatever its parameter (measured), so it is sent only while the tablet is
    /// dark. Pressed at a bad moment the tablet can also be left black with its tiles still drawn and dead to touch;
    /// the same press brings it out of that. The tablet takes some seconds to start (its start picture alone stands for 2.5 s,
    /// 2026-12-26), so another press comes only after a long wait has found it still dark. Returns null when it is on (or
    /// cannot be read), else what to tell the pilot.</summary>
    private async Task<string?> WakeAsync(CancellationToken ct)
    {
        for (int press = 0; ; press++)
        {
            if (Read() is not { } s) return null; // nothing readable: never press blind
            if (MaddogEfbPages.IsAwake(s))
            {
                await WaitReadyAsync(ct);
                return null;
            }
            if (press == 3) break;
            if (!await Send(new[] { MaddogRpn.Set(PowerCommand, 1) }))
                return "The tablet could not be switched on: the command could not be sent. Check that the MobiFlight module is installed, then choose a page to try again.";
            _page = MaddogEfbPages.Home;
            _popup = "";
            await WaitReadyAsync(ct);
        }
        Log.Info("maddog", "tablet: still dark after 3 power presses");
        return "The tablet did not come on. Choose a page to try again.";
    }

    /// <summary>Up to 8 seconds, until the tablet shows more than its start picture.</summary>
    private async Task WaitReadyAsync(CancellationToken ct)
    {
        for (int i = 0; i < 20 && !(Read() is { } s && MaddogEfbPages.IsReady(s)); i++) await Task.Delay(400, ct);
    }

    private async Task GoHomeAsync(CancellationToken ct)
    {
        if (_popup == "ofp") await ClickAsync(396, 181, ct);
        else if (_popup == "gsx") await ClickAsync(743, 120, ct);
        else if (_page == MaddogEfbPages.Quick) await ClickAsync(Beside.X, Beside.Y, ct);
        _popup = "";
        await Send(new[] { MaddogRpn.Set(HomeCommand, 1) });
        await Task.Delay(900, ct);
        _page = MaddogEfbPages.Home;
        if (Read() is { } s) _hasLog = MaddogEfbPages.HomeHasLog(s);
    }

    private async Task OpenAsync(EfbPage p, CancellationToken ct)
    {
        bool sameApp = _popup.Length == 0 && MaddogEfbPages.Find(_page)?.App == p.App;
        if (!sameApp || p.TabX == 0)
        {
            await GoHomeAsync(ct);
            if (p.Id == MaddogEfbPages.Quick) await ClickAsync(990, 20, ct);
            else if (MaddogEfbPages.Tile(p.App, _hasLog) is { } tile) await ClickAsync(tile.X, tile.Y, ct);
            await Task.Delay(1400, ct);
        }
        if (p.TabX > 0) { await ClickAsync(p.TabX, p.TabY, ct); await Task.Delay(700, ct); }
        _page = p.Id;
    }

    private void Say(string text) { _alert = text; _alertNo++; }

    // ---------------- working a control ----------------

    private async Task EnterAsync(EfbControl c, string? text, CancellationToken ct)
    {
        if (text == null) return;
        if (MaddogEfbPages.Typed(c, text) is not { } keys) { Say($"{c.Label.Split(',')[0]}: enter {c.Hint ?? "a number"}."); return; }
        await ClickAsync(c.X, c.Y, ct);
        await Task.Delay(500, ct);
        if (!await Send(keys.Select(k => MaddogRpn.Set(KeyCommand, k)).ToArray())) { Say("The MobiFlight module is not responding."); return; }
        await Task.Delay(250, ct);
        await ClickAsync(Beside.X, Beside.Y, ct);
        await Task.Delay(700, ct);
        string shows = Read() is { } s ? MaddogEfbPages.Value(s, c.X, c.Y, c.Reach) ?? "" : "";
        if (shows.Replace("/", "", StringComparison.Ordinal).TrimStart('0') != keys.TrimStart('0')) Say($"{c.Label.Split(',')[0]} shows {(shows.Length > 0 ? shows : "nothing")}.");
    }

    /// <summary>Clicks a stepping field until it shows the wanted value, or has been all the way round.</summary>
    private async Task StepToAsync(EfbControl c, string? want, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(want)) return;
        want = want.Trim().ToUpperInvariant();
        string? start = null;
        var seen = new List<string>();
        for (int i = 0; i < 45; i++)
        {
            string now = Read() is { } s ? MaddogEfbPages.Value(s, c.X, c.Y, c.Reach) ?? "" : "";
            if (string.Equals(now, want, StringComparison.OrdinalIgnoreCase)) return;
            if (start == null) start = now; else if (now == start) break;
            seen.Add(now);
            await ClickAsync(c.X, c.Y, ct);
            for (int w = 0; w < 10; w++)
            {
                await Task.Delay(120, ct);
                if (Read() is { } after && (MaddogEfbPages.Value(after, c.X, c.Y, c.Reach) ?? "") != now) break;
            }
        }
        Say($"{want} is not offered. {c.Label} has {string.Join(", ", seen.Where(v => v.Length > 0).Distinct().Take(8))}.");
    }

    private async Task ChooseAsync(EfbControl c, string? want, CancellationToken ct)
    {
        int i = c.Options!.ToList().FindIndex(o => string.Equals(o, want?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (i < 0) return;
        await ClickAsync(c.Points![i].X, c.Points[i].Y, ct);
        await Task.Delay(500, ct);
        if (Read() is { } s && MaddogEfbPages.Chosen(s, c) != c.Options![i]) Say($"{c.Label} did not change.");
    }

    private async Task PressAreaAsync(EfbControl c, CancellationToken ct)
    {
        bool was = MaddogEfbPages.IsOn(_shown, c);
        await ClickAsync(c.X, c.Y, ct);
        await Task.Delay(1200, ct);
        if (Read() is { } s && MaddogEfbPages.IsOn(s, c) == was)
            Say($"{c.Label} is still {(was ? c.On : c.Off).ToLowerInvariant()}. Doors stay shut with the cabin pressurized or the engines running, and services wait for the parking brake or GSX.");
    }

    /// <summary>False when the press did not reach the tablet.</summary>
    private static async Task<bool> ClickAsync(double x, double y, CancellationToken ct)
    {
        string js = "(function(){var inst=[...document.querySelectorAll('wasm-instrument')].find(e=>/wasm_gauge=SCREEN8(&|$)/.test(e.getAttribute('url')||''));"
                  + "if(!inst)return 'none';var c=inst.querySelector('wasm-sim-canvas');if(!c||typeof c.OnMouseDown!=='function')return 'none';"
                  + string.Create(CultureInfo.InvariantCulture, $"var r=c.getBoundingClientRect();var ev={{clientX:r.left+{x:0.#}*r.width/1024,clientY:r.top+{y:0.#}*r.height/768,button:0,preventDefault:function(){{}}}};")
                  + "c.onMouseMove(ev);c.OnMouseDown(ev);c.OnMouseUp(ev);c.onClick(ev);return 'ok';})()";
        string r = await CoherentEvalClient.EvalFirstMatchAsync("WasmInstrument", js, s => s.Contains("ok", StringComparison.Ordinal), ct);
        bool taken = r.Contains("ok", StringComparison.Ordinal);
        if (!taken) Log.Info("maddog", $"tablet click at {x:0},{y:0} not delivered ({r})");
        await Task.Delay(150, ct);
        return taken;
    }

    private void Post(string type, Dictionary<string, string> data)
    {
        var args = new EFBStateUpdateEventArgs { Type = type, Data = data };
        if (_sync != null) _sync.Post(_ => StateUpdated?.Invoke(this, args), null);
        else StateUpdated?.Invoke(this, args);
    }
}
