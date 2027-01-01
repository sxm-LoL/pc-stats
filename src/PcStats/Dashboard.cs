using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace PcStats;

internal enum Card { Processor, Graphics, Memory, Storage }

/// <summary>Draws the whole window. Coordinates are in 96-dpi units times the zoom; the caller scales.</summary>
internal sealed class Dashboard : IDisposable
{
    public const int Samples = 60;
    private const float Pad = 16, ChipHeight = 264, MemoryHeight = 216, HistoryHeight = 100, HintHeight = 60;
    private static readonly Color Good = Color.FromArgb(0x0a, 0xac, 0x23);
    private static readonly Color Warn = Color.FromArgb(0xf2, 0xa6, 0x00);
    private static readonly Color Bad = Color.FromArgb(0xeb, 0x62, 0x63);

    private readonly Font _small = Font(11), _body = Font(13), _title = Font(15, true);
    private readonly StringFormat _format = new(StringFormat.GenericTypographic)
    {
        Trimming = StringTrimming.EllipsisCharacter,
        FormatFlags = StringFormatFlags.NoWrap,
    };

    private readonly Queue<float?> _cpuHistory = new(), _gpuHistory = new(), _memoryHistory = new();
    private Snapshot? _data;
    private Theme _theme = Theme.Get("Dark");
    private Color[] _accents = Theme.GetAccents("Multicolour", "");

    public int RefreshSeconds { get; set; } = 2;
    private string _layout = "Auto";
    public RectangleF SettingsButton { get; private set; }
    private RectangleF _cpuChart, _gpuChart, _memoryChart;
    private bool _wide;
    private float _contentHeight;

    private readonly List<Card> _order = [.. Enum.GetValues<Card>()];
    private readonly HashSet<Card> _fullWidth = [Card.Memory, Card.Storage];
    // Where each card belongs, and where it is drawn while it moves there.
    private readonly Dictionary<Card, RectangleF> _target = [], _shown = [];
    private readonly Dictionary<Card, RectangleF> _speed = [];
    private Card? _dragged, _lastOver;
    private PointF _pointer, _grab;
    private bool _moving;

    private bool _history, _smooth = true;
    // The value each dial is showing, on its way to the latest reading.
    private readonly Dictionary<string, float> _dials = [];
    private readonly HashSet<string> _sweeping = [];
    private readonly List<RectangleF> _dialAreas = [];
    private readonly Dictionary<(int, bool), Font> _sized = [];

    public Color Page => _theme.Page;

    public void Apply(Settings settings)
    {
        _theme = Theme.Get(settings.Theme);
        _accents = Theme.GetAccents(settings.Accent, settings.CustomAccent);
        RefreshSeconds = settings.RefreshSeconds;
        _layout = settings.Layout;
        _history = settings.ShowHistory;
        _smooth = settings.SmoothDials;

        _order.Clear();
        foreach (var name in settings.CardOrder ?? [])
        {
            if (Enum.TryParse<Card>(name, out var card) && Enum.IsDefined(card) && !_order.Contains(card)) _order.Add(card);
        }
        _order.AddRange(Enum.GetValues<Card>().Except(_order));

        _fullWidth.Clear();
        foreach (var name in settings.FullWidth ?? ["Memory", "Storage"])
        {
            if (Enum.TryParse<Card>(name, out var card)) _fullWidth.Add(card);
        }
    }

    public void Add(Snapshot data)
    {
        _data = data;
        Push(_cpuHistory, data.Cpu?.Load);
        Push(_memoryHistory, data.Memory.TotalBytes > 0 ? (float)(data.Memory.UsedBytes / data.Memory.TotalBytes * 100) : null);
        Push(_gpuHistory, data.Gpu?.Load);
        if (!_smooth) Settle();
    }

    public void ClearHistory()
    {
        _cpuHistory.Clear();
        _gpuHistory.Clear();
        _memoryHistory.Clear();
    }

    /// <summary>
    /// Fits the layout to a window: larger text on big screens, one column on tall ones,
    /// and graphs that take up any height left over.
    /// </summary>
    public (float Zoom, float Width, float Height) Fit(float windowWidth, float windowHeight)
    {
        var tall = windowHeight > windowWidth * 1.3f;
        _wide = _layout == "Two columns" || _layout != "One column" && !tall && windowWidth >= 736;
        var zoom = Math.Clamp(Math.Min(windowWidth / (_wide ? 980 : 560), windowHeight / (_wide ? 700 : 1000)), 1, 2.5f);
        // Two columns chosen for a narrow window: shrink rather than squash them.
        if (_wide) zoom = Math.Min(zoom, windowWidth / 760);
        var width = windowWidth / zoom;
        Arrange(width, windowHeight / zoom);
        return (zoom, width, _contentHeight);
    }

    // Places the cards in their order, then shares any spare height between the rows with graphs.
    private void Arrange(float width, float height)
    {
        var rows = new List<List<Card>>();
        for (var i = 0; i < _order.Count; i++)
        {
            var pair = _wide && !_fullWidth.Contains(_order[i])
                && i + 1 < _order.Count && !_fullWidth.Contains(_order[i + 1]);
            rows.Add(pair ? [_order[i], _order[++i]] : [_order[i]]);
        }

        var heights = rows.Select(row => row.Max(BaseHeight)).ToList();
        var top = 44 + (ShowHint ? HintHeight + Pad : 0);
        var spare = Math.Max(height - top - heights.Sum() - rows.Count * Pad, 0);

        var growing = rows.Select((row, i) => (row, i)).Where(r => r.row.Any(c => c != Card.Storage)).ToList();
        foreach (var (_, i) in growing)
            heights[i] += spare / growing.Count;

        var y = top;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var w = (width - (row.Count + 1) * Pad) / row.Count;
            for (var column = 0; column < row.Count; column++)
                Place(row[column], new RectangleF(Pad + column * (w + Pad), y, w, heights[i]));
            y += heights[i] + Pad;
        }
        _contentHeight = y;
    }

    private float BaseHeight(Card card) => card switch
    {
        Card.Storage => StorageHeight,
        Card.Memory => MemoryHeight + (_history ? HistoryHeight : 0),
        _ => ChipHeight + (_history ? HistoryHeight : 0),
    };

    private void Place(Card card, RectangleF area)
    {
        _target[card] = area;
        if (_moving && _shown.ContainsKey(card)) return;
        _shown[card] = area;
        _speed[card] = RectangleF.Empty;
    }

    public Card? CardAt(PointF point)
    {
        foreach (var (card, area) in _target)
        {
            if (area.Contains(point)) return card;
        }
        return null;
    }

    public bool Dragging => _dragged is not null;
    public bool IsFullWidth(Card card) => _fullWidth.Contains(card);
    public bool TwoColumns => _wide;

    public string[] Order => _order.Select(c => c.ToString()).ToArray();
    public string[] FullWidth => _fullWidth.Select(c => c.ToString()).ToArray();

    public void BeginDrag(Card card, PointF point)
    {
        _dragged = card;
        _lastOver = null;
        _pointer = point;
        var area = _shown[card];
        // Held at the same relative spot, even if the card changes size on the way.
        _grab = new PointF((point.X - area.X) / area.Width, (point.Y - area.Y) / area.Height);
        _moving = true;
    }

    /// <summary>Returns true when the other cards have to move, which needs a new layout.</summary>
    public bool DragTo(PointF point)
    {
        if (_dragged is not { } card) return false;
        _pointer = point;
        _moving = true;

        var over = CardAt(point);
        if (over == card) return false;
        // Swap once on entering a card, so a card that moves under the pointer does not swap straight back.
        if (over == _lastOver) return false;
        _lastOver = over;
        if (over is not { } other) return false;

        var index = _order.IndexOf(other);
        _order.Remove(card);
        _order.Insert(index, card);
        return true;
    }

    public void EndDrag()
    {
        _dragged = null;
        _moving = true;
    }

    /// <summary>Moves the cards on by one frame. Returns false once everything has come to rest.</summary>
    public bool Step(float seconds, bool animate)
    {
        var busy = false;
        foreach (var card in _order)
        {
            if (!_shown.TryGetValue(card, out var now)) continue;
            var goal = _target[card];
            var speed = _speed[card];

            float[] at = [now.X, now.Y, now.Width, now.Height], to = [goal.X, goal.Y, goal.Width, goal.Height];
            float[] v = [speed.X, speed.Y, speed.Width, speed.Height];
            for (var i = 0; i < 4; i++)
            {
                // A lightly under-damped spring, in small steps to stay stable.
                for (var left = Math.Min(seconds, 0.05f); animate && left > 0; left -= 0.004f)
                {
                    var step = Math.Min(left, 0.004f);
                    v[i] += (320 * (to[i] - at[i]) - 30 * v[i]) * step;
                    at[i] += v[i] * step;
                }
                if (!animate || Math.Abs(to[i] - at[i]) < 0.4f && Math.Abs(v[i]) < 8) (at[i], v[i]) = (to[i], 0);
                else busy = true;
            }

            var next = new RectangleF(at[0], at[1], at[2], at[3]);
            if (card == _dragged)
            {
                next.X = _pointer.X - _grab.X * next.Width;
                next.Y = _pointer.Y - _grab.Y * next.Height;
                (v[0], v[1]) = (0, 0);
            }
            _shown[card] = next;
            _speed[card] = new RectangleF(v[0], v[1], v[2], v[3]);
        }
        _moving = busy || Dragging;
        return busy;
    }

    public void ToggleWidth(Card card)
    {
        if (!_fullWidth.Remove(card)) _fullWidth.Add(card);
        _moving = true;
    }

    /// <summary>The graph sample under the pointer, used to redraw only when it changes.</summary>
    public (int Chart, int Sample) Hit(PointF point)
    {
        if (_cpuChart.Contains(point)) return (1, Sample(_cpuChart, point.X));
        if (_gpuChart.Contains(point)) return (2, Sample(_gpuChart, point.X));
        if (_memoryChart.Contains(point)) return (3, Sample(_memoryChart, point.X));
        return (0, 0);
    }

    public void Draw(Graphics g, float width, (int Chart, int Sample) hover)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        Text(g, "PC Stats", _title, _theme.Text, Pad + 2, 14);
        SettingsButton = new RectangleF(width - Pad - 84, 9, 84, 28);
        Fill(g, _theme.Card, SettingsButton, 8);
        Text(g, "Settings ▾", _body, _theme.Text, SettingsButton.X + 13, SettingsButton.Y + 6);

        var y = 44f;
        if (ShowHint)
        {
            var hint = new RectangleF(Pad, y, width - 2 * Pad, HintHeight);
            Panel(g, hint, Warn);
            Text(g, "CPU temperature needs the PawnIO driver.", _title, _theme.Text, hint.X + 18, y + 11, hint.Width - 36);
            Text(g, "Install it from pawnio.eu, then restart PC Stats.", _body, _theme.Muted, hint.X + 18, y + 34, hint.Width - 36);
            y += HintHeight + Pad;
        }

        _cpuChart = _gpuChart = _memoryChart = RectangleF.Empty;
        _dialAreas.Clear();
        foreach (var card in _order)
        {
            if (card != _dragged) DrawCard(g, card, _shown[card], hover);
        }

        if (_dragged is { } dragged)
        {
            // Outline where it will land, then the card itself, lifted above the rest.
            using (var slot = Rounded(_target[dragged], 14))
            using (var pen = new Pen(_theme.Muted, 1) { DashStyle = DashStyle.Dash })
                g.DrawPath(pen, slot);
            var area = _shown[dragged];
            using (var shadow = new SolidBrush(Color.FromArgb(70, Color.Black)))
            using (var path = Rounded(new RectangleF(area.X + 4, area.Y + 10, area.Width, area.Height), 16))
                g.FillPath(shadow, path);
            DrawCard(g, dragged, area, (0, 0));
        }
    }

    private void DrawCard(Graphics g, Card card, RectangleF area, (int Chart, int Sample) hover)
    {
        // While a card changes size, nothing spills outside it.
        var state = g.Save();
        g.SetClip(RectangleF.Inflate(area, 1, 1), CombineMode.Intersect);
        switch (card)
        {
            case Card.Processor:
                _cpuChart = Chip(g, area, "Processor", "cpu", _data?.Cpu, _cpuHistory, _accents[0], hover.Chart == 1 ? hover.Sample : -1);
                break;
            case Card.Graphics:
                _gpuChart = Chip(g, area, "Graphics", "gpu", _data?.Gpu, _gpuHistory, _accents[1], hover.Chart == 2 ? hover.Sample : -1);
                break;
            case Card.Memory:
                DrawMemory(g, area, hover.Chart == 3 ? hover.Sample : -1);
                break;
            default:
                DrawStorage(g, area);
                break;
        }
        g.Restore(state);
    }

    private void DrawMemory(Graphics g, RectangleF card, int hover)
    {
        Header(g, card, "Memory", _accents[2],
            _data is null ? "" : $"{Size(_data.Memory.UsedBytes)} of {Size(_data.Memory.TotalBytes)} used");
        var body = new RectangleF(card.X + 20, card.Y + 46, card.Width - 40, card.Height - 58);
        if (_history)
        {
            body.Height -= ChartBlock(card, MemoryHeight);
            _memoryChart = History(g, card, body.Bottom, $"Memory, last {Span} (0–100%)", _memoryHistory, _accents[2], hover);
        }
        var size = Math.Min(body.Width, body.Height);
        Dial(g, new RectangleF(body.X + (body.Width - size) / 2, body.Y + (body.Height - size) / 2, size, size),
            "ram", MemoryPercent, "%", "In use", _accents[2], "");
    }

    private void DrawStorage(Graphics g, RectangleF storage)
    {
        Header(g, storage, "Storage", _accents[3], "");
        var y = storage.Y + 46;
        foreach (var drive in _data?.Drives ?? [])
        {
            var percent = (float)(drive.UsedBytes / drive.TotalBytes * 100);
            var inner = storage.Width - 40;
            var detail = $"{Size(drive.TotalBytes - drive.UsedBytes)} free of {Size(drive.TotalBytes)} · {percent:0}% used";
            var detailWidth = Width(g, detail, _body);
            Text(g, $"{drive.Name}  {drive.Label}", _body, _theme.Text, storage.X + 20, y, inner - detailWidth - 12);
            Text(g, detail, _body, _theme.Muted, storage.Right - 20 - detailWidth, y);
            Bar(g, storage.X + 20, y + 22, inner, percent, percent >= 90 ? Bad : _accents[3]);
            if (percent >= 90)
            {
                Status(g, storage.X + 20, y + 35, "▲", Bad, "Almost full");
                y += 18;
            }
            y += 46;
        }
    }

    public static void SaveSample(string path, string theme, string accent, int width, int height, string layout)
    {
        using var dashboard = new Dashboard();
        dashboard.Apply(new Settings { Theme = theme, Accent = accent, Layout = layout });
        const double gb = 1024.0 * 1024 * 1024;
        for (var i = 0; i < Samples; i++)
        {
            dashboard.Add(new Snapshot(
                new Chip("AMD Ryzen 7 7800X3D", (float)(30 + 20 * Math.Sin(i / 6.0) + i % 7 * 3), 62),
                new Chip("NVIDIA GeForce RTX 4070", (float)(70 + 18 * Math.Sin(i / 9.0) + i % 5 * 2), 74),
                new Memory(18.4 * gb, 31.8 * gb),
                [new Drive("C:", "Windows", 612 * gb, 931 * gb), new Drive("D:", "Games", 1790 * gb, 1863 * gb)],
                false));
        }
        dashboard.Settle();
        var fit = dashboard.Fit(width, height);
        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(dashboard.Page);
        g.ScaleTransform(fit.Zoom, fit.Zoom);
        dashboard.Draw(g, fit.Width, (0, 0));
        bitmap.Save(path, ImageFormat.Png);
    }

    public void Dispose()
    {
        foreach (var item in new IDisposable[] { _small, _body, _title, _format }.Concat(_sized.Values))
            item.Dispose();
    }

    private bool ShowHint => _data is { DriverMissing: true, Cpu.Temp: null };
    private float StorageHeight => 50 + (_data?.Drives.Sum(d => d.UsedBytes / d.TotalBytes >= 0.9 ? 64 : 46) ?? 46);
    private string Span => Samples * RefreshSeconds is var s && s < 120 ? $"{s} seconds" : $"{s / 60} minutes";
    private static int Sample(RectangleF chart, float x) =>
        (int)Math.Clamp(Math.Round((x - chart.X) / chart.Width * (Samples - 1)), 0, Samples - 1);

    // A temperature dial and a usage dial side by side. A tall, narrow card instead
    // gives the temperature one large dial, with usage as a bar underneath.
    private RectangleF Chip(Graphics g, RectangleF card, string title, string key, Chip? chip, Queue<float?> history, Color accent, int hover)
    {
        Header(g, card, title, accent, chip?.Name ?? (_data is null ? "Detecting…" : "Not detected"));

        var body = new RectangleF(card.X + 20, card.Y + 46, card.Width - 40, card.Height - 58);
        var chart = RectangleF.Empty;
        if (_history)
        {
            body.Height -= ChartBlock(card, ChipHeight);
            chart = History(g, card, body.Bottom, $"Usage, last {Span} (0–100%)", history, accent, hover);
        }

        var temp = chip?.Temp;
        var (color, icon, word) =
            temp is null ? (_theme.Muted, "", "No reading") :
            temp >= 85 ? (Bad, "▲", "Hot") :
            temp >= 70 ? (Warn, "◆", "Warm") : (Good, "●", "Normal");
        var status = icon.Length > 0 ? $"{icon} {word}" : word;

        var pair = Math.Min((body.Width - 16) / 2, body.Height);
        var single = Math.Min(body.Width, body.Height - 48);
        if (single > pair * 1.35f)
        {
            var top = body.Y + (body.Height - single - 48) / 2;
            Dial(g, new RectangleF(body.X + (body.Width - single) / 2, top, single, single),
                key + "Temp", temp, "°C", "Temperature", color, status);
            var y = top + single + 8;
            var load = Shown(key + "Load", chip?.Load);
            Text(g, "Usage", _body, _theme.Muted, body.X, y);
            var value = load is null ? "–" : $"{load:0}%";
            Text(g, value, _title, _theme.Text, body.Right - Width(g, value, _title), y - 2);
            var bar = new RectangleF(body.X, y + 24, body.Width, 8);
            Bar(g, bar.X, bar.Y, bar.Width, load, accent);
            _dialAreas.Add(new RectangleF(body.X, y - 4, body.Width, 40));
        }
        else
        {
            var left = body.X + (body.Width - 2 * pair - 16) / 2;
            var top = body.Y + (body.Height - pair) / 2;
            Dial(g, new RectangleF(left, top, pair, pair), key + "Temp", temp, "°C", "Temperature", color, status);
            Dial(g, new RectangleF(left + pair + 16, top, pair, pair), key + "Load", chip?.Load, "%", "Usage", accent, "");
        }
        return chart;
    }

    // A three-quarter ring that fills with the value, with the number large in the middle.
    private void Dial(Graphics g, RectangleF area, string key, float? reading, string unit, string label, Color color, string status)
    {
        var size = area.Width;
        if (size < 40) return;
        _dialAreas.Add(area);
        var value = Shown(key, reading);

        var thickness = size * 0.085f;
        var ring = RectangleF.Inflate(area, -thickness, -thickness);
        const float start = 135, sweep = 270;
        using (var track = RoundPen(_theme.Line, thickness))
            g.DrawArc(track, ring, start, sweep);

        var filled = sweep * Math.Clamp(value ?? 0, 0, 100) / 100;
        if (filled > 0.5f)
        {
            // A soft glow under the arc.
            using var glow = RoundPen(Color.FromArgb(45, color), thickness * 1.7f);
            using var arc = RoundPen(color, thickness);
            g.DrawArc(glow, ring, start, filled);
            g.DrawArc(arc, ring, start, filled);
        }

        var middle = area.X + size / 2;
        var big = Sized(size * 0.27f, true);
        // The words stop growing well before the number does.
        var small = Sized(Math.Clamp(size * 0.075f, 10, 22), false);
        var note = Sized(Math.Clamp(size * 0.085f, 10, 28), false);
        var symbol = Sized(Math.Max(size * 0.095f, 10), false);
        var number = value is null ? "–" : $"{value:0}";
        var numberWidth = Width(g, number, big);
        var unitWidth = Width(g, unit, symbol);
        var x = middle - (numberWidth + unitWidth + 3) / 2;
        var y = area.Y + size * 0.31f;
        Text(g, number, big, _theme.Text, x, y);
        Text(g, unit, symbol, _theme.Muted, x + numberWidth + 3, y + big.Size * 0.65f);

        Centre(g, status, note, status.Length > 0 && reading is not null ? color : _theme.Muted, middle, area.Y + size * 0.64f);
        Centre(g, label, small, _theme.Muted, middle, area.Y + size * 0.84f);
    }

    private void Centre(Graphics g, string text, Font font, Color color, float x, float y)
    {
        var width = Width(g, text, font);
        Text(g, text, font, color, x - width / 2, y, width + 2);
    }

    private static Pen RoundPen(Color color, float width) =>
        new(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round };

    // Fonts are kept by size, in steps of two pixels so that a resizing dial does not make hundreds.
    private Font Sized(float pixels, bool bold)
    {
        var size = Math.Max((int)Math.Round(pixels / 2) * 2, 8);
        if (!_sized.TryGetValue((size, bold), out var font)) _sized[(size, bold)] = font = Font(size, bold);
        return font;
    }

    private float? MemoryPercent => _data is { Memory.TotalBytes: > 0 }
        ? (float)(_data.Memory.UsedBytes / _data.Memory.TotalBytes * 100) : null;

    // The height the history graph and its label take from a card.
    private static float ChartBlock(RectangleF card, float baseHeight) =>
        HistoryHeight + Math.Max(card.Height - baseHeight - HistoryHeight, 0) * 0.35f;

    private RectangleF History(Graphics g, RectangleF card, float y, string label, Queue<float?> history, Color accent, int hover)
    {
        Text(g, label, _small, _theme.Muted, card.X + 20, y + 4);
        var chart = new RectangleF(card.X + 20, y + 24, card.Width - 40, Math.Max(card.Bottom - y - 40, 1));
        Graph(g, chart, history, accent, hover);
        return chart;
    }

    private float? Shown(string key, float? reading) =>
        reading is null ? null : _dials.GetValueOrDefault(key);

    private IEnumerable<(string Key, float? Reading)> Readings =>
    [
        ("cpuTemp", _data?.Cpu?.Temp), ("cpuLoad", _data?.Cpu?.Load),
        ("gpuTemp", _data?.Gpu?.Temp), ("gpuLoad", _data?.Gpu?.Load),
        ("ram", MemoryPercent),
    ];

    /// <summary>The parts of the window that change while the dials sweep.</summary>
    public IReadOnlyList<RectangleF> DialAreas => _dialAreas;

    /// <summary>Moves the dials towards the latest readings. Returns false once they have arrived.</summary>
    public bool Sweep(float seconds)
    {
        var busy = false;
        var part = 1 - MathF.Exp(-seconds / 0.09f);
        foreach (var (key, reading) in Readings)
        {
            if (reading is not { } goal) continue;
            var now = _dials.GetValueOrDefault(key);
            // Small wobbles are shown at once: a sweep is only worth its frames for a real jump.
            var gap = Math.Abs(goal - now);
            if (_smooth && gap >= (_sweeping.Contains(key) ? 1 : 4)) _sweeping.Add(key);
            else _sweeping.Remove(key);
            now = _sweeping.Contains(key) ? now + (goal - now) * part : goal;
            if (now != goal) busy = true;
            _dials[key] = now;
        }
        return busy;
    }

    private void Settle()
    {
        foreach (var (key, reading) in Readings)
        {
            if (reading is { } value) _dials[key] = value;
        }
    }

    private void Graph(Graphics g, RectangleF chart, Queue<float?> history, Color accent, int hover)
    {
        using (var grid = new Pen(_theme.Line, 1))
        {
            foreach (var line in new[] { chart.Top, chart.Top + chart.Height / 2, chart.Bottom })
                g.DrawLine(grid, chart.Left, line, chart.Right, line);
        }

        var values = history.ToArray();
        var offset = Samples - values.Length;
        PointF Point(int i, float value) => new(
            chart.X + (i + offset) * chart.Width / (Samples - 1),
            chart.Bottom - Math.Clamp(value, 0, 100) * chart.Height / 100);

        using var pen = new Pen(accent, 2) { LineJoin = LineJoin.Round };
        using var area = new SolidBrush(Color.FromArgb(70, accent));
        var run = new List<PointF>();
        for (var i = 0; i <= values.Length; i++)
        {
            if (i < values.Length && values[i] is { } value)
            {
                run.Add(Point(i, value));
                continue;
            }
            if (run.Count > 1)
            {
                // Filled down to the baseline, so a tall graph reads as a chart and not a stray line.
                g.FillPolygon(area, [new PointF(run[0].X, chart.Bottom), .. run, new PointF(run[^1].X, chart.Bottom)]);
                g.DrawLines(pen, run.ToArray());
            }
            run.Clear();
        }

        var index = hover - offset;
        if (hover >= 0 && index >= 0 && values[index] is { } hovered)
        {
            var point = Point(index, hovered);
            using var cursor = new Pen(_theme.Muted, 1);
            g.DrawLine(cursor, point.X, chart.Top, point.X, chart.Bottom);
            var label = $"{hovered:0}% · {(values.Length - 1 - index) * RefreshSeconds}s ago";
            var w = Width(g, label, _small) + 16;
            var tip = new RectangleF(Math.Clamp(point.X - w / 2, chart.Left, chart.Right - w), chart.Top, w, 20);
            Fill(g, _theme.Page, tip, 6);
            Text(g, label, _small, _theme.Text, tip.X + 8, tip.Y + 3);
        }
    }

    private void Header(Graphics g, RectangleF card, string title, Color accent, string detail)
    {
        Panel(g, card, _theme.Line);
        using (var dot = new SolidBrush(accent))
            g.FillEllipse(dot, card.X + 20, card.Y + 21, 9, 9);
        Text(g, title, _title, _theme.Text, card.X + 39, card.Y + 16);
        var room = card.Width - 59 - Width(g, title, _title) - 14;
        var w = Math.Min(Width(g, detail, _body), room);
        Text(g, detail, _body, _theme.Muted, card.Right - 20 - w, card.Y + 17, w + 1);
    }

    private void Status(Graphics g, float x, float y, string icon, Color color, string word)
    {
        if (icon.Length > 0)
        {
            Text(g, icon, _small, color, x, y);
            x += 16;
        }
        Text(g, word, _small, _theme.Muted, x, y);
    }

    private void Bar(Graphics g, float x, float y, float width, float? percent, Color color)
    {
        Fill(g, _theme.Line, new RectangleF(x, y, width, 8), 4);
        var filled = width * Math.Clamp(percent ?? 0, 0, 100) / 100;
        if (filled >= 1) Fill(g, color, new RectangleF(x, y, filled, 8), 4);
    }

    private void Panel(Graphics g, RectangleF area, Color border)
    {
        using var path = Rounded(area, 14);
        using var brush = new SolidBrush(_theme.Card);
        using var pen = new Pen(border, 1);
        g.FillPath(brush, path);
        g.DrawPath(pen, path);
    }

    private static void Fill(Graphics g, Color color, RectangleF area, float radius)
    {
        using var path = Rounded(area, radius);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private void Text(Graphics g, string text, Font font, Color color, float x, float y, float width = 2000)
    {
        if (width <= 0) return;
        using var brush = new SolidBrush(color);
        g.DrawString(text, font, brush, new RectangleF(x, y, width, font.Size * 1.6f), _format);
    }

    private float Width(Graphics g, string text, Font font) => g.MeasureString(text, font, 2000, _format).Width;

    private static Font Font(float pixels, bool bold = false) =>
        new("Segoe UI", pixels, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);

    private static void Push(Queue<float?> history, float? value)
    {
        history.Enqueue(value);
        if (history.Count > Samples) history.Dequeue();
    }

    private static string Size(double bytes)
    {
        var gb = bytes / (1024.0 * 1024 * 1024);
        return gb >= 1000 ? $"{gb / 1024:0.00} TB" : gb < 100 ? $"{gb:0.0} GB" : $"{gb:0} GB";
    }
}
