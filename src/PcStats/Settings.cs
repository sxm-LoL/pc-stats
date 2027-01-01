using System.Text.Json;

namespace PcStats;

internal sealed class Settings
{
    public string Theme { get; set; } = "Dark";
    public string Accent { get; set; } = "Multicolour";
    public string CustomAccent { get; set; } = "#338ced";
    public string Layout { get; set; } = "Auto";
    public string[]? CardOrder { get; set; }
    public string[]? FullWidth { get; set; }
    public bool ShowHistory { get; set; }
    public bool SmoothDials { get; set; } = true;
    public int Opacity { get; set; } = 100;
    public int RefreshSeconds { get; set; } = 2;
    public bool AlwaysOnTop { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public bool CloseToTray { get; set; }
    public bool StartMinimized { get; set; } = true;
    public bool AutoUpdate { get; set; } = true;
    public string? TriedUpdate { get; set; }
    public string? StartupPath { get; set; }
    public int[]? Bounds { get; set; }
    public bool Maximized { get; set; }

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PcStats", "settings.json");

    public static Settings Load()
    {
        try
        {
            var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
            settings.Opacity = Math.Clamp(settings.Opacity, 30, 100);
            settings.RefreshSeconds = Math.Clamp(settings.RefreshSeconds, 1, 10);
            return settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new Settings();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Settings are a convenience; carry on without saving them.
        }
    }
}
