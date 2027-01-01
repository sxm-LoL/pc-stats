using System.Runtime.InteropServices;
using System.Text;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;

namespace PcStats;

internal sealed record Chip(string Name, float? Load, float? Temp);
internal sealed record Memory(double UsedBytes, double TotalBytes);
internal sealed record Drive(string Name, string Label, double UsedBytes, double TotalBytes);
internal sealed record Snapshot(Chip? Cpu, Chip? Gpu, Memory Memory, List<Drive> Drives, bool DriverMissing);

internal sealed class SensorReader : IDisposable
{
    private readonly Computer _computer = new() { IsCpuEnabled = true, IsGpuEnabled = true };

    private static readonly TimeSpan DriveInterval = TimeSpan.FromSeconds(30);

    private readonly IHardware? _cpu, _gpu;
    private List<Drive> _drives = [];
    private long _drivesRead;

    public SensorReader()
    {
        _computer.Open();
        Update();
        _cpu = _computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
        _gpu = PickGpu();
    }

    public Snapshot Read()
    {
        var cpu = _cpu;
        var gpu = _gpu;
        // Only the two devices on screen are polled.
        cpu?.Update();
        gpu?.Update();

        // Drive space changes slowly, so it is not worth asking every time.
        if (_drivesRead == 0 || System.Diagnostics.Stopwatch.GetElapsedTime(_drivesRead) >= DriveInterval)
        {
            _drives = ReadDrives();
            _drivesRead = System.Diagnostics.Stopwatch.GetTimestamp();
        }

        return new Snapshot(
            cpu is null ? null : new Chip(
                cpu.Name,
                Value(cpu, SensorType.Load, "CPU Total"),
                // Intel reports "CPU Package", AMD reports "Core (Tctl/Tdie)".
                Temperature(cpu, "CPU Package", "Core (Tctl/Tdie)", "Core (Tctl)", "Core Average", "Core Max")),
            gpu is null ? null : new Chip(
                gpu.Name,
                Value(gpu, SensorType.Load, "GPU Core") ?? Value(gpu, SensorType.Load, "D3D 3D"),
                Temperature(gpu, "GPU Core", "GPU Hot Spot")),
            ReadMemory(),
            _drives,
            !PawnIo.IsInstalled);
    }

    public string Dump()
    {
        Update();
        var text = new StringBuilder($"PawnIO installed: {PawnIo.IsInstalled}\n");
        foreach (var hardware in _computer.Hardware)
        {
            text.AppendLine($"{hardware.HardwareType}: {hardware.Name}");
            foreach (var s in hardware.Sensors)
                text.AppendLine($"  {s.SensorType} | {s.Name} | {s.Value}");
        }
        var memory = ReadMemory();
        text.AppendLine($"Memory: {memory.UsedBytes} / {memory.TotalBytes}");
        foreach (var drive in ReadDrives())
            text.AppendLine($"Drive {drive.Name}: {drive.UsedBytes} / {drive.TotalBytes}");
        return text.ToString();
    }

    public void Dispose() => _computer.Close();

    private void Update()
    {
        foreach (var hardware in _computer.Hardware)
            hardware.Update();
    }

    // With both integrated and dedicated graphics, show the dedicated card: it has the most video memory.
    private IHardware? PickGpu() => _computer.Hardware
        .Where(h => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
        .OrderByDescending(h => h.HardwareType == HardwareType.GpuNvidia)
        .ThenByDescending(h => Value(h, SensorType.SmallData, "GPU Memory Total") ?? 0)
        .FirstOrDefault();

    private static float? Value(IHardware hardware, SensorType type, string name)
    {
        var value = hardware.Sensors.FirstOrDefault(s => s.SensorType == type && s.Name == name)?.Value;
        return value is { } v && float.IsFinite(v) ? v : null;
    }

    // A reading of 0 °C means the sensor could not be read.
    private static float? Temperature(IHardware hardware, params string[] names) => names
        .Select(name => Value(hardware, SensorType.Temperature, name))
        .FirstOrDefault(v => v > 0);

    private static Memory ReadMemory()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref status)) return new Memory(0, 0);
        return new Memory(status.TotalPhysical - status.AvailablePhysical, status.TotalPhysical);
    }

    private static List<Drive> ReadDrives()
    {
        var drives = new List<Drive>();
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
        {
            try
            {
                if (!drive.IsReady || drive.TotalSize == 0) continue;
                drives.Add(new Drive(drive.Name.TrimEnd('\\'), drive.VolumeLabel,
                    drive.TotalSize - drive.TotalFreeSpace, drive.TotalSize));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Locked or failing drives are left off the list.
            }
        }
        return drives;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile;
        public ulong TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
