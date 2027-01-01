using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace PcStats;

/// <summary>Draws the whole window. Coordinates are in 96-dpi units times the zoom; the caller scales.</summary>
internal sealed class Dashboard : IDisposable
{
    public const int Samples = 60;
    private const float Pad = 16, ChipHeight = 264, MemoryHeight = 128, HintHeight = 60;
    private static readonly Color Good = Color.FromArgb(0x0a, 0xac, 0x23);
    private static readonly Color Warn = Color.FromArgb(0xf2, 0xa6, 0x00);
    private static readonly Color Bad = Color.FromArgb(0xeb, 0x62, 0x63);

    private readonly Font _small = Font(11), _body = Font(13), _title = Font(15, true), _big = Font(40, true), _unit = Font(18);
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
    // Height added to each processor and graphics graph, and the height of the memory graph.
    private float _stretch, _memoryGraph;
    private bool _wide;

    public Color Page => _theme.Page;

    public void Apply(Settings settings)
    {
        _theme = Theme.Get(settings.Theme);
        _accents = Theme.GetAccents(settings.Accent, settings.CustomAccent);
        RefreshSeconds = settings.RefreshSeconds;
        _layout = settings.Layout;
    }

    public void Add(Snapshot data)
    {
        _data = data;
        Push(_cpuHistory, data.Cpu?.Load);
        Push(_memoryHistory, data.Memory.TotalBytes > 0 ? (float)(data.Memory.UsedBytes / data.Memory.TotalBytes * 100) : null);
        Push(_gpuHistory, data.Gpu?.Load);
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

        _stretch = _memoryGraph = 0;
        var spare = windowHeight / zoom - Height;
        var graphs = _wide ? 1 : 2;
        // The memory graph needs room for itself and its label before it is worth showing.
        if (spare >= 100)
        {
            var share = (spare - 24) / (graphs + 1);
            _memoryGraph = Math.Max(share, 68);
            _stretch = Math.Max((spare - 24 - _memoryGraph) / graphs, 0);
        }
        else
        {
            _stretch = Math.Max(spare / graphs, 0);
        }
        return (zoom, width, Height);
    }

    private float Height
    {
        get
        {
            var chip = ChipHeight + _stretch;
            var chips = _wide ? chip : 2 * chip + Pad;
            var hint = ShowHint ? HintHeight + Pad : 0;
            return 44 + hint + chips + Pad + MemoryCardHeight + Pad + StorageHeight + Pad;
        }
    }

    private float MemoryCardHeight => MemoryHeight + (_memoryGraph > 0 ? _memoryGraph + 24 : 0);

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
            Card(g, hint, Warn);
            Text(g, "CPU temperature needs the PawnIO driver.", _title, _theme.Text, hint.X + 18, y + 11, hint.Width - 36);
            Text(g, "Install it from pawnio.eu, then restart PC Stats.", _body, _theme.Muted, hint.X + 18, y + 34, hint.Width - 36);
            y += HintHeight + Pad;
        }

        var half = _wide ? (width - 3 * Pad) / 2 : width - 2 * Pad;
        var chipHeight = ChipHeight + _stretch;
        var cpu = new RectangleF(Pad, y, half, chipHeight);
        var gpu = _wide
            ? new RectangleF(2 * Pad + half, y, half, chipHeight)
            : new RectangleF(Pad, y + chipHeight + Pad, half, chipHeight);
        _cpuChart = Chip(g, cpu, "Processor", _data?.Cpu, _cpuHistory, _accents[0], hover.Chart == 1 ? hover.Sample : -1);
        _gpuChart = Chip(g, gpu, "Graphics", _data?.Gpu, _gpuHistory, _accents[1], hover.Chart == 2 ? hover.Sample : -1);
        y = gpu.Bottom + Pad;

        var memory = new RectangleF(Pad, y, width - 2 * Pad, MemoryCardHeight);
        Header(g, memory, "Memory", _accents[2],
            _data is null ? "" : $"{Size(_data.Memory.UsedBytes)} of {Size(_data.Memory.TotalBytes)} used");
        var used = _data is { Memory.TotalBytes: > 0 } ? (float)(_data.Memory.UsedBytes / _data.Memory.TotalBytes * 100) : (float?)null;
        Number(g, used, "%", memory.X + 20, y + 44);
        Bar(g, memory.X + 20, y + 102, memory.Width - 40, used, _accents[2]);
        _memoryChart = RectangleF.Empty;
        if (_memoryGraph > 0)
        {
            Text(g, $"Memory, last {Span} (0–100%)", _small, _theme.Muted, memory.X + 20, memory.Y + 122);
            _memoryChart = new RectangleF(memory.X + 20, memory.Y + 142, memory.Width - 40, _memoryGraph);
            Graph(g, _memoryChart, _memoryHistory, _accents[2], hover.Chart == 3 ? hover.Sample : -1);
        }
        y = memory.Bottom + Pad;

        var storage = new RectangleF(Pad, y, width - 2 * Pad, StorageHeight);
        Header(g, storage, "Storage", _accents[3], "");
        y += 46;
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
        foreach (var item in new IDisposable[] { _small, _body, _title, _big, _unit, _format })
            item.Dispose();
    }

    private bool ShowHint => _data is { DriverMissing: true, Cpu.Temp: null };
    private float StorageHeight => 50 + (_data?.Drives.Sum(d => d.UsedBytes / d.TotalBytes >= 0.9 ? 64 : 46) ?? 46);
    private string Span => Samples * RefreshSeconds is var s && s < 120 ? $"{s} seconds" : $"{s / 60} minutes";
    private static int Sample(RectangleF chart, float x) =>
        (int)Math.Clamp(Math.Round((x - chart.X) / chart.Width * (Samples - 1)), 0, Samples - 1);

    private RectangleF Chip(Graphics g, RectangleF card, string title, Chip? chip, Queue<float?> history, Color accent, int hover)
    {
        Header(g, card, title, accent, chip?.Name ?? (_data is null ? "Detecting…" : "Not detected"));

        var column = (card.Width - 56) / 2;
        float x = card.X + 20, right = x + column + 16, y = card.Y + 46;
        Text(g, "Usage", _small, _theme.Muted, x, y);
        Number(g, chip?.Load, "%", x, y + 16);
        Bar(g, x, y + 74, column, chip?.Load, accent);

        var temp = chip?.Temp;
        var (color, icon, word) =
            temp is null ? (_theme.Muted, "", "No reading") :
            temp >= 85 ? (Bad, "▲", "Hot") :
            temp >= 70 ? (Warn, "◆", "Warm") : (Good, "●", "Normal");
        Text(g, "Temperature", _small, _theme.Muted, right, y);
        Number(g, temp, "°C", right, y + 16);
        Bar(g, right, y + 74, column, temp, color);
        Status(g, right, y + 88, icon, color, word);

        Text(g, $"Usage, last {Span} (0–100%)", _small, _theme.Muted, x, y + 112);
        var chart = new RectangleF(x, y + 132, card.Width - 40, 68 + _stretch);
        Graph(g, chart, history, accent, hover);
        return chart;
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
        Card(g, card, _theme.Line);
        using (var dot = new SolidBrush(accent))
            g.FillEllipse(dot, card.X + 20, card.Y + 21, 9, 9);
        Text(g, title, _title, _theme.Text, card.X + 39, card.Y + 16);
        var room = card.Width - 59 - Width(g, title, _title) - 14;
        var w = Math.Min(Width(g, detail, _body), room);
        Text(g, detail, _body, _theme.Muted, card.Right - 20 - w, card.Y + 17, w + 1);
    }

    private void Number(Graphics g, float? value, string unit, float x, float y)
    {
        var text = value is null ? "–" : $"{value:0}";
        Text(g, text, _big, _theme.Text, x, y);
        Text(g, unit, _unit, _theme.Muted, x + Width(g, text, _big) + 3, y + 22);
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

    private void Card(Graphics g, RectangleF area, Color border)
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
