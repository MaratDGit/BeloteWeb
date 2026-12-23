namespace Belote.Agent;

/// <summary>
/// «Ширина сторон Chrome…» in the tray menu: makes the panes of the agent's split Chrome wider or narrower
/// (<see cref="SplitControl"/>). A slider (applied when it is let go) and −/+ for each side; shows the widths as they are, also
/// after the person moved the border in Chrome.
/// </summary>
public sealed class SplitWindow : Form
{
    private const int Least = 10;
    private readonly SplitControl _split = new();
    private readonly TrackBar _bar = new() { Minimum = Least, Maximum = 100 - Least, TickFrequency = 10, SmallChange = 5, LargeChange = 10, Dock = DockStyle.Fill, Value = 50 };
    private readonly Label _left = Caption(), _right = Caption();
    private readonly Label _note = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.Firebrick, AutoEllipsis = true };
    private readonly Button _even;
    private readonly List<Control> _controls = [];
    private readonly System.Windows.Forms.Timer _watch = new() { Interval = 1000 };
    private bool _busy;
    /// <summary>the slider is being set from Chrome's widths, or held by the person</summary>
    private bool _setting, _held;
    private int? _wanted;

    public SplitWindow()
    {
        Text = "Ширина сторон Chrome";
        Font = new Font("Segoe UI", 10);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = true;
        // stays in sight while Chrome comes to the front for the change
        TopMost = true;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(440, 190);
        Padding = new Padding(12);

        _even = Press("Поровну", () => _split.MoveToAsync(0.5, Moved));
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 4 };
        foreach (var w in new[] { 18f, 18f, 28f, 18f, 18f }) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, w));
        foreach (var h in new[] { 28f, 24f, 28f, 20f }) grid.RowStyles.Add(new RowStyle(SizeType.Percent, h));
        void Add(Control c, int col, int row, int span = 1)
        {
            grid.Controls.Add(c, col, row);
            grid.SetColumnSpan(c, span);
        }
        Add(_left, 0, 0, 2);
        Add(_right, 3, 0, 2);
        Add(_bar, 0, 1, 5);
        Add(Press("−", () => _split.StepAsync(right: false), "Левая уже"), 0, 2);
        Add(Press("+", () => _split.StepAsync(right: true), "Левая шире"), 1, 2);
        Add(_even, 2, 2);
        Add(Press("−", () => _split.StepAsync(right: true), "Правая уже"), 3, 2);
        Add(Press("+", () => _split.StepAsync(right: false), "Правая шире"), 4, 2);
        Add(_note, 0, 3, 5);
        Controls.Add(grid);
        _controls.Add(_bar);
        // until Chrome's widths are known
        foreach (var c in _controls) c.Enabled = false;

        _bar.MouseDown += (_, _) => _held = true;
        _bar.MouseUp += (_, _) =>
        {
            _held = false;
            Apply();
        };
        _bar.ValueChanged += (_, _) =>
        {
            if (_setting) return;
            Widths(_bar.Value / 100.0);
            // the keyboard or the wheel; a held slider is applied when it is let go
            if (!_held) Apply();
        };
        _watch.Tick += async (_, _) =>
        {
            if (!_busy && !_held) await RunAsync(_split.ReadAsync, change: false);
        };
        Shown += async (_, _) =>
        {
            Activate();
            await RunAsync(_split.ReadAsync, change: false);
            _watch.Start();
        };
        FormClosed += (_, _) => _watch.Dispose();
    }

    private static Label Caption() => new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter };

    private Button Press(string text, Func<Task<SplitControl.Reading>> act, string? name = null)
    {
        var b = new Button { Text = text, Dock = DockStyle.Fill, AccessibleName = name ?? text };
        b.Click += async (_, _) => await RunAsync(act, change: true);
        _controls.Add(b);
        return b;
    }

    private void Apply()
    {
        _wanted = _bar.Value;
        _ = ApplyAsync();
    }

    /// <summary>The slider's latest value; one chosen while Chrome still moves comes after it.</summary>
    private async Task ApplyAsync()
    {
        while (!_busy && _wanted is { } w)
        {
            _wanted = null;
            await RunAsync(() => _split.MoveToAsync(w / 100.0, Moved), change: true);
        }
    }

    private void Moved(double left)
    {
        if (!IsDisposed && IsHandleCreated) BeginInvoke(() => { if (!_held) Widths(left); });
    }

    private async Task RunAsync(Func<Task<SplitControl.Reading>> act, bool change)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var r = await Task.Run(act);
            if (IsDisposed) return;
            var ok = r.State == SplitControl.State.Ok;
            foreach (var c in _controls) if (c.Enabled != ok) c.Enabled = ok;
            _note.Text = r.State switch
            {
                SplitControl.State.NoChrome => "Chrome агента не открыт: нажмите «Открыть Chrome» в меню.",
                SplitControl.State.NoWindow => "Окно Chrome свёрнуто или закрыто.",
                SplitControl.State.NoSplit => "В этой вкладке Chrome экран не разделён.",
                _ => "",
            };
            if (!ok) _left.Text = _right.Text = "";
            else if (!_held && _wanted is null)
            {
                Widths(r.Left);
                _setting = true;
                _bar.Value = Math.Clamp((int)Math.Round(r.Left * 100), _bar.Minimum, _bar.Maximum);
                _setting = false;
            }
            if (change && ok) SplitMemory.Save(r.Left);
            // Chrome was in front for the change: back to this window, for the next press
            if (change) Activate();
        }
        catch (Exception e)
        {
            Log.Write("split: " + e.Message);
            if (!IsDisposed) _note.Text = "Не удалось изменить ширину.";
        }
        finally
        {
            _busy = false;
        }
        if (_wanted is not null && !IsDisposed) await ApplyAsync();
    }

    private void Widths(double left)
    {
        var l = (int)Math.Round(left * 100);
        _left.Text = $"Левая: {l}%";
        _right.Text = $"Правая: {100 - l}%";
    }
}
