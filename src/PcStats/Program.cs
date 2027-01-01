namespace PcStats;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        switch (args)
        {
            // Lists every sensor, for troubleshooting.
            case ["--dump", var path]:
                using (var reader = new SensorReader())
                    File.WriteAllText(path, reader.Dump());
                return 0;
            // Draws the dashboard with sample readings to a picture.
            case ["--screenshot", var path, var theme, var accent, var width, var height, var layout]:
                Dashboard.SaveSample(path, theme, accent, int.Parse(width), int.Parse(height), layout);
                return 0;
            case ["--startup", "on" or "off"]:
                var settings = Settings.Load();
                var ok = Startup.Set(args[1] == "on", settings);
                settings.Save();
                return ok ? 0 : 1;
        }

        // A second launch brings the running window forward instead of reading the sensors twice.
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PcStats.Show");
        using var mutex = new Mutex(true, @"Local\PcStats", out var first);
        if (!first)
        {
            show.Set();
            return 0;
        }

        var options = Settings.Load();
        var hidden = args.Contains("--tray") || args.Contains("--startup") && options.StartMinimized;
        using var form = new MainForm(options, hidden);
        var wait = ThreadPool.RegisterWaitForSingleObject(
            show, (_, _) => form.BeginInvoke(form.Reveal), null, Timeout.Infinite, false);
        Application.Run(form);
        wait.Unregister(null);
        form.Shutdown();
        return 0;
    }
}
