using System.Runtime.InteropServices;

namespace MSFSBlindAssist.Forms.Maddog;

/// <summary>
/// A window of typed values (radios, altimeters, speed bugs, the takeoff computer): one edit field per value, Enter applies it.
/// The definition moves the aircraft's own knobs and speaks the read-back; this window only collects the text.
/// </summary>
public sealed class MaddogFieldsWindow : Form
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);

    /// <param name="Label">Field name, with its access key.</param>
    /// <param name="Current">The value now set, for the field's caption.</param>
    /// <param name="Apply">Called with the typed text on Enter.</param>
    public sealed record Field(string Label, Func<string> Current, Action<string> Apply);

    private readonly List<(Label caption, TextBox box, Field field)> _rows = new();
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 1000 };
    private readonly Action _onShown;
    private IntPtr _previousWindow;

    public MaddogFieldsWindow(string aircraft, IEnumerable<Field> fields, Action read, Action onShown, string? title = null, string? button = null)
    {
        _onShown = onShown;
        Text = $"{aircraft} {title ?? "Navigation Radios"}";
        AccessibleName = Text;
        KeyPreview = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        StartPosition = FormStartPosition.CenterScreen;
        var table = new TableLayoutPanel
        {
            ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8),
        };
        foreach (var f in fields)
        {
            var caption = new Label { Text = f.Label + ":", AutoSize = true, Anchor = AnchorStyles.Left };
            var box = new TextBox { Width = 120 };
            box.KeyDown += (_, e) =>
            {
                if (e.KeyCode != Keys.Return) return;
                e.Handled = true; e.SuppressKeyPress = true;
                string text = box.Text.Trim();
                box.Clear();
                if (text.Length > 0) f.Apply(text);
            };
            _rows.Add((caption, box, f));
            table.Controls.Add(caption);
            table.Controls.Add(box);
        }
        var readButton = new Button { Text = button ?? "&Read radios", AutoSize = true };
        readButton.Click += (_, _) => read();
        var close = new Button { Text = "Close", AutoSize = true };
        close.Click += (_, _) => Close();
        table.Controls.Add(readButton);
        table.Controls.Add(close);
        Controls.Add(table);
        CancelButton = close;
        _refresh.Tick += (_, _) => RefreshNames();
        FormClosing += (_, e) =>
        {
            if (e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            Hide();
            if (_previousWindow != IntPtr.Zero) SetForegroundWindow(_previousWindow);
        };
        VisibleChanged += (_, _) => { if (Visible) _refresh.Start(); else _refresh.Stop(); };
        RefreshNames();
    }

    /// <summary>The value now set rides in each field's accessible name ("ILS frequency, now
    /// 108.55"), so tabbing onto a field says what it holds without a separate announcement.</summary>
    private void RefreshNames()
    {
        foreach (var (_, box, f) in _rows)
        {
            string s = "";
            try { s = f.Current(); } catch { }
            string plain = f.Label.Replace("&", "");
            string name = s.Length > 0 ? $"{plain}, now {s}" : plain;
            if (box.AccessibleName != name) box.AccessibleName = name;
        }
    }

    public void ShowForm()
    {
        _previousWindow = GetForegroundWindow();
        _onShown();
        Show();
        BringToFront();
        Activate();
        if (_rows.Count > 0) _rows[0].box.Focus();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _refresh.Dispose();
        base.Dispose(disposing);
    }
}
