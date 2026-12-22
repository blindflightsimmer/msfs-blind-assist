using System.Runtime.InteropServices;

namespace MSFSBlindAssist.Forms.Maddog;

/// <summary>
/// The Maddog's Ctrl+P window: every flight guidance button and rating as a button labelled with its live state. A press is not
/// announced here: the screen reader reads the button, and the flight mode monitor speaks the change.
/// </summary>
public sealed class MaddogAutopilotWindow : Form
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);

    public sealed record Row(string Label, Func<string> State, Action Press);
    /// <summary>A list after the buttons. <paramref name="Current"/> is the item's key, or null while a pick is on its way or nothing is known.</summary>
    public sealed record Choice(string Label, IReadOnlyDictionary<double, string> Items, Func<double?> Current, Action<double> Pick);

    private readonly List<(Button button, Row row)> _buttons = new();
    private readonly List<(ComboBox list, double[] keys, Choice choice)> _lists = new();
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 500 };
    private IntPtr _previousWindow;

    public MaddogAutopilotWindow(IEnumerable<Row> rows, IEnumerable<Choice> choices, string aircraftName)
    {
        Text = $"{aircraftName} Autopilot";
        AccessibleName = $"{aircraftName} Autopilot";
        KeyPreview = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        StartPosition = FormStartPosition.CenterScreen;
        var panel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill, Padding = new Padding(8),
        };
        foreach (var r in rows)
        {
            var b = new Button { AutoSize = true, MinimumSize = new Size(320, 0), TextAlign = ContentAlignment.MiddleLeft };
            b.Text = Caption(r);
            b.Click += (_, _) => r.Press();
            _buttons.Add((b, r));
            panel.Controls.Add(b);
        }
        foreach (var c in choices)
        {
            var keys = c.Items.Keys.OrderBy(k => k).ToArray();
            var list = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 320, AccessibleName = c.Label };
            foreach (double k in keys) list.Items.Add(c.Items[k]);
            // committed: the pilot's own pick, never the refresh below
            list.SelectionChangeCommitted += (_, _) => { if (list.SelectedIndex >= 0) c.Pick(keys[list.SelectedIndex]); };
            _lists.Add((list, keys, c));
            panel.Controls.Add(new Label { Text = c.Label, AutoSize = true });
            panel.Controls.Add(list);
        }
        var close = new Button { Text = "Close", AutoSize = true };
        close.Click += (_, _) => Close();
        panel.Controls.Add(close);
        Controls.Add(panel);
        CancelButton = close;
        _refresh.Tick += (_, _) => RefreshStates();
        FormClosing += (_, e) =>
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                if (_previousWindow != IntPtr.Zero) SetForegroundWindow(_previousWindow);
            }
        };
        VisibleChanged += (_, _) => { if (Visible) _refresh.Start(); else _refresh.Stop(); };
    }

    private static string Caption(Row r)
    {
        string s = "";
        try { s = r.State(); } catch { }
        return s.Length > 0 ? $"{r.Label}: {s}" : r.Label;
    }

    private void RefreshStates()
    {
        foreach (var (b, r) in _buttons)
        {
            string c = Caption(r);
            if (b.Text != c) b.Text = c;
        }
        foreach (var (list, keys, choice) in _lists)
        {
            if (list.DroppedDown || choice.Current() is not double now) continue;
            int i = Array.IndexOf(keys, now);
            if (i >= 0 && list.SelectedIndex != i) list.SelectedIndex = i;
        }
    }

    public void ShowForm()
    {
        _previousWindow = GetForegroundWindow();
        RefreshStates();
        Show();
        BringToFront();
        Activate();
        if (_buttons.Count > 0) _buttons[0].button.Focus();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _refresh.Stop(); _refresh.Dispose(); }
        base.Dispose(disposing);
    }
}
