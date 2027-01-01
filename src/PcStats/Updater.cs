using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace PcStats;

internal sealed record Update(Version Version, Uri Download, string Sha256);

/// <summary>Installs newer releases published on GitHub.</summary>
internal static class Updater
{
    private const string LatestRelease = "https://api.github.com/repos/sxm-LoL/pc-stats/releases/latest";
    private const string Installer = "PcStats-Setup.exe";

    public static Version Current { get; } = Trim(typeof(Updater).Assembly.GetName().Version!);

    // Only an installed copy can update itself. Program Files is also where the download is
    // safe: other programs cannot swap it before it runs with administrator rights.
    public static bool Installed => AppContext.BaseDirectory.StartsWith(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + Path.DirectorySeparatorChar,
        StringComparison.OrdinalIgnoreCase);

    /// <summary>The newer release, or null if this one is up to date.</summary>
    public static async Task<Update?> FindAsync()
    {
        using var client = Client();
        using var release = JsonDocument.Parse(await client.GetStringAsync(LatestRelease));
        var root = release.RootElement;
        if (!Version.TryParse(root.GetProperty("tag_name").GetString()?.TrimStart('v'), out var version)
            || Trim(version) <= Current) return null;

        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != Installer) continue;
            var url = new Uri(asset.GetProperty("browser_download_url").GetString()!);
            var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() : null;
            if (url.Scheme != Uri.UriSchemeHttps || url.Host != "github.com"
                || digest?.StartsWith("sha256:") != true) return null;
            return new Update(Trim(version), url, digest["sha256:".Length..]);
        }
        return null;
    }

    /// <summary>Downloads the installer, checks it and starts it. The caller should then exit.</summary>
    public static async Task InstallAsync(Update update, bool reopenInTray)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "updates");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, Installer);

        using var client = Client();
        var bytes = await client.GetByteArrayAsync(update.Download);
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The downloaded update is damaged.");
        await File.WriteAllBytesAsync(file, bytes);

        var start = new ProcessStartInfo(file) { UseShellExecute = false };
        foreach (var argument in new[] { "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/UPDATE" })
            start.ArgumentList.Add(argument);
        if (reopenInTray) start.ArgumentList.Add("/TRAY");
        Process.Start(start)!.Dispose();
    }

    private static HttpClient Client()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PcStats");
        return client;
    }

    private static Version Trim(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));
}
