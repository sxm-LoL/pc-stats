namespace PcStats;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // "PcStats.exe --dump sensors.txt" lists every sensor, for troubleshooting.
        if (args is ["--dump", var path])
        {
            using var reader = new SensorReader();
            File.WriteAllText(path, reader.Dump());
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
