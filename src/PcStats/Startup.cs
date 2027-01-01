using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace PcStats;

/// <summary>
/// Start-up uses a scheduled task: Windows skips administrator apps in the ordinary
/// start-up list, while a task can start one at sign-in without a prompt.
/// </summary>
internal static class Startup
{
    private const string TaskName = "PC Stats";

    public static bool IsEnabled(Settings settings) =>
        settings.StartupPath == Environment.ProcessPath && Run("/Query", "/TN", TaskName) == 0;

    public static bool Set(bool enabled, Settings settings)
    {
        if (!enabled)
        {
            settings.StartupPath = null;
            return Run("/Query", "/TN", TaskName) != 0 || Run("/Delete", "/TN", TaskName, "/F") == 0;
        }

        var user = WindowsIdentity.GetCurrent().User!.Value;
        var xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Triggers>
                <LogonTrigger><UserId>{user}</UserId><Delay>PT10S</Delay></LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{user}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{SecurityElement.Escape(Environment.ProcessPath)}</Command>
                  <Arguments>--startup</Arguments>
                </Exec>
              </Actions>
            </Task>
            """;

        var file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            File.WriteAllText(file, xml, Encoding.Unicode);
            if (Run("/Create", "/TN", TaskName, "/XML", file, "/F") != 0) return false;
            settings.StartupPath = Environment.ProcessPath;
            return true;
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static int Run(params string[] arguments)
    {
        // Full path: an elevated process should not pick up a look-alike from the search path.
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), arguments)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
        };
        using var process = Process.Start(start)!;
        process.WaitForExit();
        return process.ExitCode;
    }
}
