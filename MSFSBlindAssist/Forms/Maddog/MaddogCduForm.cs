using System.Runtime.InteropServices;
using MSFSBlindAssist.Accessibility;
using MSFSBlindAssist.Aircraft;
using MSFSBlindAssist.Aircraft.Maddog;
using MSFSBlindAssist.Settings;
using MSFSBlindAssist.SimConnect;
using MSFSBlindAssist.Utils.Logging;

namespace MSFSBlindAssist.Forms.Maddog;

/// <summary>
/// The Maddog X's FMS: Honeywell or Canadian Marconi, whichever the airline option fits. The screen is the aircraft's own
/// client data (<see cref="MaddogCduDataManager"/>, polled every 250 ms while the window is shown); keys are cockpit clicks
/// (<see cref="MaddogXDefinition.CduKeyRpn"/>), each pressed, held <see cref="KeyHoldMs"/> and released, because CLR held clears the
/// whole line. Laid out as the app's other CDU windows: title, label and data rows with the line number, scratchpad, then the
/// unit's lights. Alt+U switches between the captain's and the first officer's unit. Typed text is confirmed by reading the
/// scratchpad back, so what is spoken is what the CDU shows.
/// </summary>
public sealed class MaddogCduForm : Form
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);

    private const int KeyGapMs = 130, KeyHoldMs = 250;
    /// <summary>A screen still absent or blank this long after the last fresh request asks again.</summary>
    private const int RequestRetryMs = 5000;

    private static readonly (string Label, string Key, string Tip)[] PageKeys =
    {
        ("&INIT REF", "INIT_REF", "Alt+I"), ("&RTE", "RTE", "Alt+R"), ("&LEGS", "LEGS", "Alt+L"), ("&DEP ARR", "DEP_ARR", "Alt+D"),
        ("DIR IN&TC", "DIR_INTC", "Alt+T"), ("&HOLD", "HOLD", "Alt+H"), ("&PROG", "PROG", "Alt+P"), ("&FIX", "FIX", "Alt+F"),
        ("&CLB", "CLB", "Alt+C"), ("CR&Z", "CRZ", "Alt+Z"), ("DES, or V&NAV", "DES", "Alt+N"), ("&MENU", "MENU", "Alt+M"), ("&EXEC", "EXEC", "Alt+E"),
        ("Previous page", "PREV", "Alt+Left or Page Up"), ("Next page", "NEXT", "Alt+Right or Page Down"), ("CLR", "CLR", "Backspace"), ("DEL", "DEL", "Delete"),
    };

    private static readonly Dictionary<Keys, string> AltKeys = new()
    {
        [Keys.I] = "INIT_REF", [Keys.R] = "RTE", [Keys.L] = "LEGS", [Keys.D] = "DEP_ARR", [Keys.T] = "DIR_INTC", [Keys.H] = "HOLD", [Keys.P] = "PROG",
        [Keys.F] = "FIX", [Keys.C] = "CLB", [Keys.Z] = "CRZ", [Keys.N] = "DES", [Keys.M] = "MENU", [Keys.E] = "EXEC",
    };

    private readonly SimConnectManager _sim;
    private readonly ScreenReaderAnnouncer _announcer;
    private readonly MaddogCduBlankHold _blankHold = new();
    private readonly CduScratchpadAnnouncer _scratch = new("Scratchpad cleared", stablePolls: 2);
    private readonly System.Windows.Forms.Timer _poll = new() { Interval = 250 };
    private readonly SemaphoreSlim _keyGate = new(1, 1);

    private readonly Label _status = new() { AutoSize = true, Text = "CDU" };
    private readonly ListBox _display = new() { IntegralHeight = false, Font = new Font("Consolas", 11f) };
    private readonly TextBox _scratchpad = new() { AccessibleName = "Scratchpad entry" };

    private MaddogCduUnit _unit = MaddogCduUnit.Captain;
    private IntPtr _previousWindow;
    private DateTime _lastRequestUtc = DateTime.MinValue;
    private string _lastTitle = "", _footer = "", _shownFooter = "";
    private string[] _rows = new string[MaddogCduText.Rows];
    private bool _disposed;

    internal MaddogCduForm(SimConnectManager sim, ScreenReaderAnnouncer announcer)
    {
        _sim = sim;
        _announcer = announcer;
        Text = "Maddog CDU";
        AccessibleName = Text;
        KeyPreview = true;
        Width = 760; Height = 640;
        StartPosition = FormStartPosition.CenterScreen;
        BuildLayout();
        _poll.Tick += (_, _) => Poll();
        KeyDown += Form_KeyDown;
        _scratchpad.KeyDown += Scratchpad_KeyDown;
        FormClosing += (_, e) =>
        {
            if (e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            Hide();
            if (_previousWindow != IntPtr.Zero) SetForegroundWindow(_previousWindow);
        };
    }

    private void BuildLayout()
    {
        var panel = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = true };
        foreach (var (label, key, tip) in PageKeys)
        {
            var b = new Button { Text = label, AutoSize = true, AccessibleDescription = tip };
            b.Click += (_, _) => { if (key == "CLR") Clear(); else Press(key); };
            panel.Controls.Add(b);
        }
        var scratchRow = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        scratchRow.Controls.Add(new Label { Text = "&Scratchpad:", AutoSize = true });
        _scratchpad.Width = 400;
        scratchRow.Controls.Add(_scratchpad);
        _display.Dock = DockStyle.Fill;
        _display.AccessibleName = "CDU screen";
        _status.Dock = DockStyle.Top;
        Controls.Add(_display);
        Controls.Add(scratchRow);
        Controls.Add(panel);
        Controls.Add(_status);
    }

    public void ShowForm(MaddogCduUnit unit)
    {
        if (!Visible) _previousWindow = GetForegroundWindow();
        bool restart = !Visible || _unit != unit;
        _unit = unit;
        Show();
        BringToFront();
        Activate();
        _display.Focus();
        if (restart) Restart();
        _poll.Start();
        RequestScreens();
    }

    private void Restart()
    {
        _scratch.Reset();
        _blankHold.Reset();
        _lastTitle = "";
    }

    private bool RequestScreens()
    {
        _lastRequestUtc = DateTime.UtcNow;
        _sim.MaddogCduDataManager?.RequestAll();
        return _sim.MaddogCduDataManager != null;
    }

    private void SetStatus(string s)
    {
        if (_status.Text != s) _status.Text = s;
    }

    /// <summary>While no screen has arrived, or it has stayed blank past the between-pages hold, a fresh snapshot is asked for
    /// every <see cref="RequestRetryMs"/>.</summary>
    private void Poll()
    {
        if (!Visible) return;
        try
        {
            var now = DateTime.UtcNow;
            var screen = _sim.MaddogCduDataManager?.GetScreen(_unit);
            bool stuck = screen == null || (screen.IsBlank && _blankHold.BlankFor(now).TotalMilliseconds >= MaddogCduBlankHold.SettleMs);
            if (stuck && (now - _lastRequestUtc).TotalMilliseconds >= RequestRetryMs) RequestScreens();
            if (screen == null)
            {
                SetStatus(_sim.IsConnected ? "Waiting for the CDU screen..." : "Not connected to the simulator.");
                return;
            }
            if (!_blankHold.ShouldShow(screen, now)) return;
            var rows = new string[MaddogCduText.Rows];
            for (int r = 0; r < rows.Length; r++) rows[r] = MaddogXDefinition.ReadCduRow(screen, r, Tidy(screen.Lines[r]));
            _footer = MaddogXDefinition.CduFooter(screen);
            SetStatus(rows.Any(r => r.Length > 0) ? "CDU connected" : "CDU connected - the screen is blank (aircraft unpowered?)");
            Render(rows);
            if (_scratch.OnPoll(rows[^1], now) is { } said) _announcer.Announce(said);
        }
        catch (Exception ex)
        {
            Log.Error("MaddogCDU", $"poll failed: {ex.Message}");
        }
    }

    /// <summary>Collapses the wide gap between a line's left and right fields, keeping single word spaces.</summary>
    internal static string Tidy(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text.Trim(), " {3,}", "   ");

    private void Render(string[] rows)
    {
        if (rows.SequenceEqual(_rows) && _footer == _shownFooter) return;
        _rows = rows;
        _shownFooter = _footer;
        var lines = new List<string> { rows[0] };
        for (int pair = 0; pair < 6; pair++)
        {
            string label = rows[1 + pair * 2], data = rows[2 + pair * 2];
            if (label.Length > 0) lines.Add("   " + label);
            lines.Add(data.Length > 0 ? $"{pair + 1}: {data}" : $"{pair + 1}:");
        }
        lines.Add(rows[13]);
        if (_footer.Length > 0) lines.Add(_footer);
        int saved = _display.SelectedIndex;
        DisplayList.UpdateInPlace(_display, lines);
        string title = rows[0];
        if (title.Length > 0 && title != _lastTitle)
        {
            // Moving the focused list to the title row makes the screen reader read it; announce only
            // when that will not happen (focus elsewhere, or already on row 0), never both.
            bool selectionSpeaks = _display.Focused && saved != 0 && _display.Items.Count > 0;
            if (_lastTitle.Length > 0 && !selectionSpeaks) _announcer.Announce(title);
            _lastTitle = title;
            if (_display.Items.Count > 0) _display.SelectedIndex = 0;
        }
        else if (saved >= 0 && saved < _display.Items.Count)
            _display.SelectedIndex = saved;
    }

    // ---------------- keys ----------------

    private void Say(string msg)
    {
        // keys are sent from a pool thread; the announcer speaks only from the UI thread
        try
        {
            if (InvokeRequired) BeginInvoke(() => _announcer.AnnounceImmediate(msg));
            else _announcer.AnnounceImmediate(msg);
        }
        catch (InvalidOperationException) { }
    }

    /// <summary>Press, hold, release; refused out loud when it cannot land or this FMS has no such key.</summary>
    private async Task<bool> SendKeyAsync(string key)
    {
        if (!_sim.CalcWriteCanLand) { Say("CDU keys unavailable: the MobiFlight module is not responding."); return false; }
        var unit = _unit;
        bool honeywell = MaddogCduText.IsHoneywell(_sim.MaddogCduDataManager?.GetScreen(unit));
        if (MaddogXDefinition.CduKeyRpn(unit, honeywell, key, true) is not { } down)
        {
            Say($"This CDU has no {key.Replace('_', ' ')} key");
            return false;
        }
        Send(down);
        await Task.Delay(KeyHoldMs);   // a release the aircraft reads first loses the press
        if (_sim.CalcWriteCanLand) Send(MaddogXDefinition.CduKeyRpn(unit, honeywell, key, false)!);
        return true;
    }

    private int _seq;
    private void Send(string rpn) => _sim.ExecuteCalculatorCode($"{Interlocked.Increment(ref _seq)} 0 * {rpn}");

    private void Press(string key) => _ = Task.Run(() => SendAllAsync(new[] { key }));

    private async Task SendAllAsync(IReadOnlyList<string> keys)
    {
        try
        {
            await _keyGate.WaitAsync();
            try { foreach (var k in keys) { if (!await SendKeyAsync(k)) break; await Task.Delay(KeyGapMs); } }
            finally { _keyGate.Release(); }
        }
        catch (ObjectDisposedException) { }   // the window was closed for good with keys still queued
    }

    private void Clear()
    {
        _scratch.SuppressUntil = DateTime.UtcNow.AddMilliseconds(400);
        Press("CLR");
    }

    private void Type(string text)
    {
        if (!text.Any(c => MaddogCduText.KeyForChar(c) != null)) return;
        if (!_sim.CalcWriteCanLand) { Say("CDU keys unavailable: the MobiFlight module is not responding."); return; }
        var unit = _unit;
        MaddogCduScreen? Screen() => _sim.MaddogCduDataManager?.GetScreen(unit);
        var typer = new MaddogCduTyper(() => Screen()?.Lines[^1] ?? "", (key, press) =>
        {
            if (!_sim.CalcWriteCanLand || MaddogXDefinition.CduKeyRpn(unit, MaddogCduText.IsHoneywell(Screen()), key, press) is not { } rpn) return false;
            Send(rpn);
            return true;
        }, Task.Delay);
        _scratch.SuppressUntil = DateTime.MaxValue;     // the poll reads the whole entry back once it is in
        _ = Task.Run(async () =>
        {
            try
            {
                await _keyGate.WaitAsync();
                try { if (await typer.TypeAsync(text) is char c) Say($"The CDU did not take {c}. Typing stopped."); }
                finally { _keyGate.Release(); _scratch.SuppressUntil = DateTime.UtcNow.AddMilliseconds(300); }
            }
            catch (ObjectDisposedException) { }
        });
    }

    private void SwitchUnit()
    {
        _unit = _unit == MaddogCduUnit.Captain ? MaddogCduUnit.FirstOfficer : MaddogCduUnit.Captain;
        Restart();
        _announcer.AnnounceImmediate(_unit == MaddogCduUnit.Captain ? "Captain's CDU" : "First officer's CDU");
    }

    private void Form_KeyDown(object? sender, KeyEventArgs e)
    {
        string? key = null;
        bool plain = !e.Control && !e.Alt, altOnly = e.Alt && !e.Control, ctrlOnly = e.Control && !e.Alt;
        if (SettingsManager.Current.MCDUUseAlternateLSKKeys)
        {
            if (plain && e.KeyCode is >= Keys.F1 and <= Keys.F6) key = $"LSK{e.KeyCode - Keys.F1 + 1}L";
            else if (plain && e.KeyCode is >= Keys.F7 and <= Keys.F12) key = $"LSK{e.KeyCode - Keys.F7 + 1}R";
        }
        else if (e.KeyCode is >= Keys.D1 and <= Keys.D6)
            key = ctrlOnly ? $"LSK{e.KeyCode - Keys.D1 + 1}L" : altOnly ? $"LSK{e.KeyCode - Keys.D1 + 1}R" : null;
        if ((plain && e.KeyCode == Keys.PageDown) || (altOnly && e.KeyCode is Keys.Down or Keys.Right)) key ??= "NEXT";
        if ((plain && e.KeyCode == Keys.PageUp) || (altOnly && e.KeyCode is Keys.Up or Keys.Left)) key ??= "PREV";
        if (key == null && altOnly && !e.Shift)
        {
            if (AltKeys.TryGetValue(e.KeyCode, out var page)) key = page;
            else if (e.KeyCode == Keys.U) { SwitchUnit(); Handled(e); return; }
            else if (e.KeyCode == Keys.S) { _scratchpad.Focus(); Handled(e); return; }
            else if (e.KeyCode == Keys.Home) { _display.Focus(); Handled(e); return; }
        }
        if (key == null && plain && ActiveControl == _display && e.KeyCode == Keys.Back) { Clear(); Handled(e); return; }
        if (key == null && plain && ActiveControl == _display && e.KeyCode == Keys.Delete) key = "DEL";
        if (key == null && e.KeyCode == Keys.Escape) { Close(); Handled(e); return; }
        if (key != null) { Press(key); Handled(e); }
    }

    private static void Handled(KeyEventArgs e) { e.Handled = true; e.SuppressKeyPress = true; }

    private void Scratchpad_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Return)
        {
            string text = _scratchpad.Text;
            _scratchpad.Clear();
            Handled(e);
            Type(text);
        }
        else if (e.KeyCode == Keys.Back && _scratchpad.Text.Length == 0)
        {
            Clear();
            Handled(e);
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible) _poll.Stop();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _poll.Stop();
            _poll.Dispose();
            _keyGate.Dispose();
        }
        base.Dispose(disposing);
    }
}
