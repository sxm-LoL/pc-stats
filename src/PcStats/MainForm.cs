using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace PcStats;

internal sealed class MainForm : Form
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly WebView2 _view = new() { Dock = DockStyle.Fill };
    private readonly CancellationTokenSource _closing = new();

    public MainForm()
    {
        Text = "PC Stats";
        BackColor = Color.FromArgb(0x0f, 0x11, 0x15);
        _view.DefaultBackgroundColor = BackColor;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(980, 720);
        MinimumSize = new Size(420, 480);
        StartPosition = FormStartPosition.CenterScreen;
        Controls.Add(_view);
        Load += async (_, _) =>
        {
            // Display scaling can make the default size larger than the screen.
            var area = Screen.FromControl(this).WorkingArea;
            Bounds = Rectangle.Intersect(Bounds, area);
            await StartAsync();
        };
        FormClosing += (_, _) => _closing.Cancel();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var dark = 1;
        _ = DwmSetWindowAttribute(Handle, 20 /* dark title bar */, ref dark, sizeof(int));
    }

    private async Task StartAsync()
    {
        try
        {
            var data = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PcStats");
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: data);
            await _view.EnsureCoreWebView2Async(environment);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "PC Stats needs the Microsoft Edge WebView2 Runtime.\n\n" + ex.Message, Text);
            Close();
            return;
        }

        var settings = _view.CoreWebView2.Settings;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreDevToolsEnabled = false;
        settings.IsStatusBarEnabled = false;

        var loaded = new TaskCompletionSource();
        _view.NavigationCompleted += (_, _) => loaded.TrySetResult();
        using var html = typeof(MainForm).Assembly.GetManifestResourceStream("dashboard.html")!;
        _view.NavigateToString(new StreamReader(html).ReadToEnd());
        await loaded.Task;

        await PollAsync(_closing.Token);
    }

    private async Task PollAsync(CancellationToken token)
    {
        SensorReader? reader = null;
        try
        {
            // Opening and reading hardware is slow enough to stutter the window, so do it off the UI thread.
            reader = await Task.Run(() => new SensorReader());
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            do
            {
                var snapshot = await Task.Run(reader.Read);
                if (token.IsCancellationRequested) break;
                _view.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(snapshot, Json));
            }
            while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            MessageBox.Show(this, "Could not read the hardware sensors.\n\n" + ex.Message, Text);
        }
        finally
        {
            reader?.Dispose();
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
