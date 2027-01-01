using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace PcStats;

internal sealed class MainForm : Form
{
    private readonly Settings _settings;
    private readonly Dashboard _dashboard = new();
    private readonly System.Windows.Forms.Timer _timer = new();
    // First check shortly after launch, then daily. It runs in the tray too.
    private readonly System.Windows.Forms.Timer _updateTimer = new() { Interval = 20_000, Enabled = true };
    private bool _updating;
    private readonly NotifyIcon _tray = new() { Text = "PC Stats" };
    private readonly ContextMenuStrip _menu = new();
    private SensorReader? _reader;
    private Task<Snapshot>? _pending;
    private (int Chart, int Sample) _hover;
    private float _zoom = 1, _width = 980;
    // Runs only while cards are moving.
    private readonly System.Windows.Forms.Timer _frames = new() { Interval = 15 };
    private long _lastFrame;
    private Card? _pressed;
    private Point _pressedAt;
    private bool _startHidden, _exiting;

    public MainForm(Settings settings, bool startHidden)
    {
        _settings = settings;
        _startHidden = startHidden;
        Text = "PC Stats";
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AutoScaleMode = AutoScaleMode.None;
        AutoScroll = true;
        var scale = DeviceDpi / 96f;
        ClientSize = new Size((int)(980 * scale), (int)(720 * scale));
        MinimumSize = new Size((int)(420 * scale), (int)(420 * scale));
        RestoreBoundsFromSettings();

        Icon = _tray.Icon = CreateIcon();
        _tray.Visible = true;
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) Reveal(); };
        _menu.Opening += (_, e) => { BuildMenu(); e.Cancel = false; };
        _tray.ContextMenuStrip = ContextMenuStrip = _menu;
        _timer.Tick += (_, _) => Poll();
        _frames.Tick += (_, _) => Animate();
        _updateTimer.Tick += (_, _) =>
        {
            _updateTimer.Interval = (int)TimeSpan.FromDays(1).TotalMilliseconds;
            if (_settings.AutoUpdate) CheckForUpdate(asked: false);
        };
        ApplySettings();
    }

    public void Reveal()
    {
        Show();
        if (WindowState == FormWindowState.Minimized)
            WindowState = _settings.Maximized ? FormWindowState.Maximized : FormWindowState.Normal;
        Activate();
    }

    /// <summary>Runs once the message loop has ended.</summary>
    public void Shutdown()
    {
        _exiting = true;
        _timer.Dispose();
        _frames.Dispose();
        _updateTimer.Dispose();
        _tray.Dispose();
        SaveSettings();
        try { _pending?.Wait(TimeSpan.FromSeconds(3)); }
        catch (AggregateException) { /* Already reported by Poll. */ }
        _reader?.Dispose();
        _dashboard.Dispose();
    }

    protected override void SetVisibleCore(bool value)
    {
        if (_startHidden)
        {
            _startHidden = false;
            value = false;
            if (!IsHandleCreated) CreateHandle();
        }
        base.SetVisibleCore(value);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyTitleBar();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        UpdateActivity();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized && _settings?.MinimizeToTray == true) Hide();
        if (_settings is null) return;
        UpdateActivity();
        UpdateScrollSize();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        UpdateScrollSize();
        Invalidate();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && _settings.CloseToTray && !_exiting)
        {
            e.Cancel = true;
            Hide();
        }
        SaveSettings();
        base.OnFormClosing(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(_dashboard.Page);
        g.TranslateTransform(AutoScrollPosition.X, AutoScrollPosition.Y);
        g.ScaleTransform(Scaling, Scaling);
        _dashboard.Draw(g, _width, _hover);
    }

    private float Scaling => DeviceDpi / 96f * _zoom;

    protected override void OnScroll(ScrollEventArgs se)
    {
        base.OnScroll(se);
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var point = ToDashboard(e.Location);

        // A press turns into a drag once the pointer has clearly moved.
        if (_pressed is { } card && e.Button == MouseButtons.Left && !_dashboard.Dragging
            && (Math.Abs(e.X - _pressedAt.X) > SystemInformation.DragSize.Width
                || Math.Abs(e.Y - _pressedAt.Y) > SystemInformation.DragSize.Height))
        {
            _hover = (0, 0);
            _dashboard.BeginDrag(card, ToDashboard(_pressedAt));
        }
        if (_dashboard.Dragging)
        {
            Cursor = Cursors.SizeAll;
            if (_dashboard.DragTo(point)) UpdateScrollSize();
            StartAnimating();
            return;
        }
        Cursor = _dashboard.SettingsButton.Contains(point) ? Cursors.Hand : Cursors.Default;
        SetHover(_dashboard.Hit(point));
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        SetHover((0, 0));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _pressedAt = e.Location;
        _pressed = _dashboard.CardAt(ToDashboard(e.Location));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        Drop();
    }

    // Also covers losing the mouse half way, such as when another window takes over.
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        Drop();
    }

    private void Drop()
    {
        _pressed = null;
        if (!_dashboard.Dragging) return;
        _dashboard.EndDrag();
        Cursor = Cursors.Default;
        _settings.CardOrder = _dashboard.Order;
        _settings.Save();
        UpdateScrollSize();
        StartAnimating();
    }

    private void StartAnimating()
    {
        if (_frames.Enabled) return;
        _lastFrame = Stopwatch.GetTimestamp();
        _frames.Start();
    }

    private void Animate()
    {
        var seconds = (float)Stopwatch.GetElapsedTime(_lastFrame).TotalSeconds;
        _lastFrame = Stopwatch.GetTimestamp();

        // Dragging near the top or bottom edge scrolls a window too small to show everything.
        if (_dashboard.Dragging && VerticalScroll.Visible)
        {
            var y = PointToClient(Cursor.Position).Y;
            var scroll = y < 40 ? -12 : y > ClientSize.Height - 40 ? 12 : 0;
            if (scroll != 0)
            {
                AutoScrollPosition = new Point(0, -AutoScrollPosition.Y + scroll);
                if (_dashboard.DragTo(ToDashboard(PointToClient(Cursor.Position)))) UpdateScrollSize();
            }
        }

        // Respects the Windows setting that turns animations off.
        var animate = SystemInformation.UIEffectsEnabled;
        var moving = _dashboard.Step(seconds, animate) || _dashboard.Dragging;
        var sweeping = _dashboard.Sweep(animate ? seconds : 1);

        // Moving boxes need the whole window redrawn; sweeping dials only their own patches.
        if (moving) Invalidate();
        else
        {
            foreach (var area in _dashboard.DialAreas) Invalidate(ToClient(area));
        }
        _frames.Interval = moving ? 15 : 33;
        if (!moving && !sweeping) _frames.Stop();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && _dashboard.SettingsButton.Contains(ToDashboard(e.Location)))
            _menu.Show(this, e.Location);
    }

    private PointF ToDashboard(Point p)
    {
        return new PointF((p.X - AutoScrollPosition.X) / Scaling, (p.Y - AutoScrollPosition.Y) / Scaling);
    }

    private Rectangle ToClient(RectangleF area) => Rectangle.Ceiling(new RectangleF(
        area.X * Scaling + AutoScrollPosition.X, area.Y * Scaling + AutoScrollPosition.Y,
        area.Width * Scaling, area.Height * Scaling));

    private void SetHover((int, int) hover)
    {
        if (_hover == hover) return;
        _hover = hover;
        Invalidate();
    }

    // Nothing is read or drawn while the window is minimised or in the tray.
    private void UpdateActivity()
    {
        var active = Visible && WindowState != FormWindowState.Minimized && !_exiting;
        if (active == _timer.Enabled) return;
        _timer.Enabled = active;
        if (!active) return;
        _dashboard.ClearHistory();
        Poll();
    }

    private async void Poll()
    {
        if (_pending is not null) return;
        try
        {
            // Opening and reading hardware is slow enough to stutter the window, so do it off the UI thread.
            _pending = Task.Run(() => (_reader ??= new SensorReader()).Read());
            var snapshot = await _pending;
            if (_exiting || IsDisposed) return;
            _dashboard.Add(snapshot);
            UpdateScrollSize();
            // Small changes land in this one redraw; only a big jump starts the animation.
            var sweeping = _dashboard.Sweep(SystemInformation.UIEffectsEnabled ? 0.033f : 1);
            Invalidate();
            if (sweeping) StartAnimating();
        }
        catch (Exception ex)
        {
            _timer.Stop();
            if (!_exiting) MessageBox.Show(this, "Could not read the hardware sensors.\n\n" + ex.Message, Text);
        }
        finally
        {
            _pending = null;
        }
    }

    private void UpdateScrollSize()
    {
        if (WindowState == FormWindowState.Minimized) return;
        var dpi = DeviceDpi / 96f;
        var fit = _dashboard.Fit(ClientSize.Width / dpi, ClientSize.Height / dpi);
        (_zoom, _width) = (fit.Zoom, fit.Width);
        var size = new Size(0, (int)(fit.Height * Scaling));
        if (AutoScrollMinSize != size) AutoScrollMinSize = size;
    }

    private void ApplySettings()
    {
        _dashboard.Apply(_settings);
        BackColor = _dashboard.Page;
        Opacity = _settings.Opacity / 100.0;
        TopMost = _settings.AlwaysOnTop;
        _timer.Interval = _settings.RefreshSeconds * 1000;
        if (IsHandleCreated)
        {
            ApplyTitleBar();
            UpdateScrollSize();
            StartAnimating();
        }
        Invalidate();
    }

    private void Change(Action change)
    {
        change();
        ApplySettings();
        _settings.Save();
    }

    private void BuildMenu()
    {
        _menu.Items.Clear();
        _menu.Items.Add("Open PC Stats", null, (_, _) => Reveal());

        // Right-clicking a card in two columns also offers to widen it.
        var pointer = PointToClient(Cursor.Position);
        if (Visible && ClientRectangle.Contains(pointer) && _dashboard.TwoColumns
            && _dashboard.CardAt(ToDashboard(pointer)) is { } card)
        {
            Toggle($"Full-width {card.ToString().ToLowerInvariant()} box", _dashboard.IsFullWidth(card), _ =>
            {
                _dashboard.ToggleWidth(card);
                _settings.FullWidth = _dashboard.FullWidth;
                _settings.CardOrder = _dashboard.Order;
                StartAnimating();
            });
        }
        _menu.Items.Add(new ToolStripSeparator());

        var themes = Submenu("Theme");
        foreach (var name in Theme.All.Keys)
            Check(themes, name, _settings.Theme == name, () => _settings.Theme = name);

        var colours = Submenu("Accent colour");
        foreach (var name in Theme.Accents.Keys)
            Check(colours, name, _settings.Accent == name, () => _settings.Accent = name);
        colours.DropDownItems.Add(new ToolStripMenuItem("Custom…", null, (_, _) => PickColour())
        {
            Checked = _settings.Accent == "Custom",
        });

        var layouts = Submenu("Layout");
        foreach (var name in new[] { "Auto", "One column", "Two columns" })
            Check(layouts, name, _settings.Layout == name, () => _settings.Layout = name);

        Toggle("Show usage history graphs", _settings.ShowHistory, v => _settings.ShowHistory = v);
        Toggle("Smooth dial movement", _settings.SmoothDials, v => _settings.SmoothDials = v);
        _menu.Items.Add("Reset box positions", null, (_, _) => Change(() =>
        {
            _settings.CardOrder = null;
            _settings.FullWidth = null;
        }));

        var opacity = Submenu("Transparency");
        foreach (var percent in new[] { 100, 90, 80, 70, 60, 50 })
        {
            var label = percent == 100 ? "Off (solid)" : $"{100 - percent}%";
            Check(opacity, label, _settings.Opacity == percent, () => _settings.Opacity = percent);
        }

        var refresh = Submenu("Update every");
        foreach (var seconds in new[] { 1, 2, 5, 10 })
        {
            Check(refresh, seconds == 1 ? "1 second" : $"{seconds} seconds", _settings.RefreshSeconds == seconds, () =>
            {
                _settings.RefreshSeconds = seconds;
                _dashboard.ClearHistory();
            });
        }

        _menu.Items.Add(new ToolStripSeparator());
        var startup = Startup.IsEnabled(_settings);
        _menu.Items.Add(new ToolStripMenuItem("Run on startup", null, (_, _) =>
        {
            if (!Startup.Set(!startup, _settings))
                MessageBox.Show(this, "Windows would not change the startup task.", Text);
            _settings.Save();
        })
        { Checked = startup });
        Toggle("Start minimised to tray", _settings.StartMinimized, v => _settings.StartMinimized = v);
        Toggle("Minimise to tray", _settings.MinimizeToTray, v => _settings.MinimizeToTray = v);
        Toggle("Close button keeps it in tray", _settings.CloseToTray, v => _settings.CloseToTray = v);
        Toggle("Always on top", _settings.AlwaysOnTop, v => _settings.AlwaysOnTop = v);

        _menu.Items.Add(new ToolStripSeparator());
        if (Updater.Installed)
        {
            Toggle("Update automatically", _settings.AutoUpdate, v => _settings.AutoUpdate = v);
            _menu.Items.Add($"Check for updates (version {Updater.Current})", null, (_, _) => CheckForUpdate(asked: true));
        }
        _menu.Items.Add("Exit", null, (_, _) => Quit());
    }

    private void Quit()
    {
        _exiting = true;
        SaveSettings();
        Application.Exit();
    }

    private async void CheckForUpdate(bool asked)
    {
        if (_updating || !Updater.Installed) return;
        _updating = true;
        try
        {
            var update = await Updater.FindAsync();
            if (_exiting) return;
            var version = update?.Version.ToString();
            // An update that did not take is not retried on its own, to avoid a restart loop.
            if (update is null || !asked && version == _settings.TriedUpdate)
            {
                if (asked) MessageBox.Show("You have the latest version.", Text);
                return;
            }
            _settings.TriedUpdate = version;
            _settings.Save();
            await Updater.InstallAsync(update, reopenInTray: !Visible || WindowState == FormWindowState.Minimized);
            Quit();
        }
        catch (Exception ex)
        {
            // Being offline is normal, so only a check the user asked for reports problems.
            if (asked && !_exiting) MessageBox.Show("Could not update.\n\n" + ex.Message, Text);
        }
        finally
        {
            _updating = false;
        }
    }

    private ToolStripMenuItem Submenu(string text)
    {
        var item = new ToolStripMenuItem(text);
        _menu.Items.Add(item);
        return item;
    }

    private void Check(ToolStripMenuItem parent, string text, bool selected, Action choose) =>
        parent.DropDownItems.Add(new ToolStripMenuItem(text, null, (_, _) => Change(choose)) { Checked = selected });

    private void Toggle(string text, bool value, Action<bool> set) =>
        _menu.Items.Add(new ToolStripMenuItem(text, null, (_, _) => Change(() => set(!value))) { Checked = value });

    private void PickColour()
    {
        using var dialog = new ColorDialog { FullOpen = true };
        if (dialog.ShowDialog() != DialogResult.OK) return;
        Change(() =>
        {
            _settings.Accent = "Custom";
            _settings.CustomAccent = $"#{dialog.Color.R:x2}{dialog.Color.G:x2}{dialog.Color.B:x2}";
        });
    }

    private void RestoreBoundsFromSettings()
    {
        StartPosition = FormStartPosition.CenterScreen;
        var area = Screen.PrimaryScreen!.WorkingArea;
        if (_settings.Bounds is [var x, var y, var w, var h])
        {
            var saved = new Rectangle(x, y, w, h);
            // Ignore a position on a monitor that is no longer connected.
            if (Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(x, y, w, 40))))
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = saved;
                if (_settings.Maximized) WindowState = FormWindowState.Maximized;
                return;
            }
        }
        // Display scaling can make the default size larger than the screen.
        Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
    }

    private void SaveSettings()
    {
        var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        if (IsHandleCreated && bounds is { Width: > 0, Height: > 0 })
            _settings.Bounds = [bounds.X, bounds.Y, bounds.Width, bounds.Height];
        if (WindowState != FormWindowState.Minimized) _settings.Maximized = WindowState == FormWindowState.Maximized;
        _settings.Save();
    }

    private void ApplyTitleBar()
    {
        var dark = Theme.Get(_settings.Theme).Dark ? 1 : 0;
        _ = DwmSetWindowAttribute(Handle, 20 /* dark title bar */, ref dark, sizeof(int));
    }

    private static Icon CreateIcon()
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var back = new SolidBrush(Color.FromArgb(0x18, 0x1b, 0x21));
            g.FillEllipse(back, 0, 0, 31, 31);
            int[] heights = [10, 18, 14];
            var colours = Theme.GetAccents("Multicolour", "");
            for (var i = 0; i < 3; i++)
            {
                using var bar = new SolidBrush(colours[i]);
                g.FillRectangle(bar, 7 + i * 7, 25 - heights[i], 5, heights[i]);
            }
        }
        return Icon.FromHandle(bitmap.GetHicon());
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
