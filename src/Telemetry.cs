using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Principal;
using HidSharp;
using LibreHardwareMonitor.Hardware;

namespace CompactPcUsageBar
{
    internal enum FanGroup { Board, Nzxt, Gpu }

    internal sealed class Fan
    {
        public const string CpuName = "FAN_CPU";
        public readonly string Name;
        public readonly int? Speed;
        public readonly string Unit;
        public readonly FanGroup Group;

        public Fan(string name, int? speed, string unit = "RPM", FanGroup group = FanGroup.Board)
        {
            Name = name;
            Speed = speed;
            Unit = unit;
            Group = group;
        }

        public string Value
        {
            get { return !Speed.HasValue ? "Unavailable" : Speed.Value + (Unit == "%" ? "%" : " RPM"); }
        }
    }

    internal sealed class Disk
    {
        public string Name;
        public long Used;
        public long Total;
    }

    internal sealed class Sample
    {
        public int? Cpu;
        public int? Ram;
        public int? Gpu;
        public int? Disk;
        public ulong UsedRam;
        public ulong TotalRam;
        public long UsedDisk;
        public long TotalDisk;
        public double? ReadRate;
        public double? WriteRate;
        public double? DownloadRate;
        public double? UploadRate;
        public string GpuName;
        public string BoardStatus;
        public string NzxtStatus;
        public readonly List<Disk> Disks = new List<Disk>();
        public readonly List<Fan> Fans = new List<Fan>();
    }

    internal sealed class Telemetry : IDisposable
    {
        private Computer hardware;
        private readonly NzxtFans nzxt = new NzxtFans();
        private readonly DiskRates diskRates = new DiskRates();
        private readonly NetworkRates networkRates = new NetworkRates();
        private SystemTimes previousTimes;
        private bool havePreviousTimes;
        private readonly bool isAdministrator;

        public Telemetry()
        {
            using (var identity = WindowsIdentity.GetCurrent())
                isAdministrator = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }

        public Sample Read()
        {
            var sample = new Sample();
            ReadWindows(sample);
            var gpuFans = new List<Fan>();
            ReadHardware(sample, gpuFans);
            sample.Fans.AddRange(nzxt.Read());
            sample.NzxtStatus = nzxt.Status;
            sample.Fans.AddRange(gpuFans);
            return sample;
        }

        private void ReadWindows(Sample sample)
        {
            SystemTimes now;
            if (GetSystemTimes(out now.Idle, out now.Kernel, out now.User))
            {
                if (havePreviousTimes)
                {
                    ulong total = now.Kernel - previousTimes.Kernel + now.User - previousTimes.User;
                    ulong idle = now.Idle - previousTimes.Idle;
                    if (total > 0 && idle <= total)
                        sample.Cpu = (int)Math.Round(100.0 * (total - idle) / total);
                }
                previousTimes = now;
                havePreviousTimes = true;
            }

            var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            if (GlobalMemoryStatusEx(ref memory) && memory.TotalPhysical > 0)
            {
                sample.TotalRam = memory.TotalPhysical;
                sample.UsedRam = memory.TotalPhysical - memory.AvailablePhysical;
                sample.Ram = (int)memory.MemoryLoad;
            }

            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                    long total = drive.TotalSize;
                    long used = Math.Max(0, total - drive.TotalFreeSpace);
                    sample.Disks.Add(new Disk { Name = drive.Name, Used = used, Total = total });
                    sample.TotalDisk += total;
                    sample.UsedDisk += used;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            if (sample.TotalDisk > 0)
                sample.Disk = (int)Math.Round(100.0 * sample.UsedDisk / sample.TotalDisk);
            diskRates.Read(sample);
            networkRates.Read(sample);
        }

        private void ReadHardware(Sample sample, List<Fan> gpuFans)
        {
            if (hardware == null)
            {
                var computer = new Computer { IsMotherboardEnabled = true, IsGpuEnabled = true };
                try
                {
                    computer.Open();
                    hardware = computer;
                }
                catch (Exception exception)
                {
                    Trace.WriteLine(exception);
                    computer.Close();
                    sample.BoardStatus = "Motherboard readings unavailable";
                    return;
                }
            }

            var boardFans = new List<Fan>();
            foreach (var device in hardware.Hardware)
            {
                try
                {
                    device.Update();
                    if (device.HardwareType == HardwareType.Motherboard)
                    {
                        ReadBoardFans(device, boardFans);
                        continue;
                    }
                    if (device.HardwareType != HardwareType.GpuNvidia &&
                        device.HardwareType != HardwareType.GpuAmd &&
                        device.HardwareType != HardwareType.GpuIntel) continue;

                    var coreLoad = device.Sensors.FirstOrDefault(sensor =>
                        sensor.SensorType == SensorType.Load && sensor.Name == "GPU Core");
                    if (sample.GpuName == null || (coreLoad != null && !sample.Gpu.HasValue))
                    {
                        sample.GpuName = device.Name;
                        sample.Gpu = coreLoad == null ? null : Rounded(coreLoad.Value);
                    }

                    var fans = device.Sensors.Where(sensor => sensor.SensorType == SensorType.Fan)
                        .OrderBy(sensor => sensor.Index).ToArray();
                    var fanControls = device.Sensors.Where(sensor => sensor.SensorType == SensorType.Control &&
                        sensor.Name.IndexOf("fan", StringComparison.OrdinalIgnoreCase) >= 0)
                        .OrderBy(sensor => sensor.Index).ToArray();
                    var indices = fans.Select(sensor => sensor.Index)
                        .Union(fanControls.Select(sensor => sensor.Index)).OrderBy(index => index);
                    int fanNumber = 0;
                    foreach (var index in indices)
                    {
                        var tach = fans.FirstOrDefault(sensor => sensor.Index == index);
                        var control = fanControls.FirstOrDefault(sensor => sensor.Index == index);
                        var rpm = tach == null ? null : Rounded(tach.Value);
                        var percent = control == null ? null : Rounded(control.Value);
                        string name = device.Name + " fan " + (++fanNumber);
                        gpuFans.Add(new Fan(name, rpm ?? percent, rpm.HasValue ? "RPM" : "%", FanGroup.Gpu));
                    }
                }
                catch (Exception exception) { Trace.WriteLine(exception); }
            }

            if (!boardFans.Exists(fan => fan.Name == Fan.CpuName && fan.Speed.HasValue))
            {
                if (!LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled)
                    sample.BoardStatus = "Install PawnIO for CPU fan RPM";
                else if (!isAdministrator)
                    sample.BoardStatus = "Run as administrator for CPU fan RPM";
                else
                    sample.BoardStatus = "CPU_FAN sensor unavailable";
            }
            sample.Fans.AddRange(boardFans);
        }

        private static void ReadBoardFans(IHardware board, List<Fan> fans)
        {
            foreach (var chip in board.SubHardware)
            {
                chip.Update();
                foreach (var sensor in chip.Sensors.Where(sensor => sensor.SensorType == SensorType.Fan))
                {
                    bool cpu = sensor.Name.Equals("CPU Fan", StringComparison.OrdinalIgnoreCase) ||
                        (sensor.Index == 0 && board.Name.IndexOf("B450 I AORUS PRO WIFI", StringComparison.OrdinalIgnoreCase) >= 0);
                    var speed = Rounded(sensor.Value);
                    if (!speed.HasValue) continue;
                    if (cpu) fans.Insert(0, new Fan(Fan.CpuName, speed));
                    else fans.Add(new Fan(sensor.Name, speed));
                }
            }
        }

        private static int? Rounded(float? value)
        {
            if (!value.HasValue || float.IsNaN(value.Value) || float.IsInfinity(value.Value) || value.Value < 0)
                return null;
            return (int)Math.Round(value.Value);
        }

        public void Dispose()
        {
            diskRates.Dispose();
            if (hardware != null) hardware.Close();
        }

        private struct SystemTimes
        {
            public ulong Idle, Kernel, User;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatus
        {
            public uint Length, MemoryLoad;
            public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile;
            public ulong TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
        }

        [DllImport("kernel32.dll")]
        private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

        [DllImport("kernel32.dll")]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    }

    internal sealed class NzxtFans
    {
        private static readonly int[] SupportedProducts = { 0x2006, 0x200d, 0x200f, 0x2009, 0x200e, 0x2010 };
        public string Status { get; private set; }

        public IEnumerable<Fan> Read()
        {
            var devices = DeviceList.Local.GetHidDevices(0x1e71)
                .Where(device => SupportedProducts.Contains(device.ProductID))
                .OrderBy(device => device.DevicePath).ToArray();
            Status = devices.Length == 0 ? "NZXT controller not detected" : null;

            for (int deviceIndex = 0; deviceIndex < devices.Length; deviceIndex++)
            {
                var speeds = ReadDevice(devices[deviceIndex]);
                if (speeds == null)
                {
                    Status = "Open NZXT CAM for fan readings";
                    continue;
                }

                for (int channel = 0; channel < speeds.Length; channel++)
                {
                    if (speeds[channel].HasValue)
                        yield return new Fan("FAN_" + (deviceIndex * speeds.Length + channel + 1), speeds[channel],
                            group: FanGroup.Nzxt);
                }
            }
        }

        private static int?[] ReadDevice(HidDevice device)
        {
            try
            {
                HidStream stream;
                if (!device.TryOpen(out stream)) return null;
                using (stream)
                {
                    stream.ReadTimeout = 1500;
                    var report = new byte[device.GetMaxInputReportLength()];
                    var deadline = Stopwatch.StartNew();
                    while (deadline.ElapsedMilliseconds < 2200)
                    {
                        int count = stream.Read(report, 0, report.Length);
                        // The first byte is the device's HID report ID.
                        if (count < 30 || report[0] != 0x67 || report[1] != 0x02) continue;

                        var speeds = new int?[3];
                        for (int channel = 0; channel < speeds.Length; channel++)
                        {
                            int offset = 24 + channel * 2;
                            int rpm = report[offset] | report[offset + 1] << 8;
                            if (rpm > 0 || report[16 + channel] != 0) speeds[channel] = rpm;
                        }
                        return speeds;
                    }
                }
            }
            catch (IOException) { }
            catch (TimeoutException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }
    }

    internal sealed class NetworkRates
    {
        private Dictionary<string, NetworkCounters> previous = new Dictionary<string, NetworkCounters>();
        private long previousTick;

        public void Read(Sample sample)
        {
            NetworkInterface[] adapters;
            try { adapters = NetworkInterface.GetAllNetworkInterfaces(); }
            catch (NetworkInformationException) { return; }

            var current = new Dictionary<string, NetworkCounters>();
            bool active = false;
            foreach (var adapter in adapters)
            {
                if (adapter.OperationalStatus != OperationalStatus.Up ||
                    adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    adapter.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;

                active = true;
                try
                {
                    var statistics = adapter.GetIPStatistics();
                    current[adapter.Id] = new NetworkCounters
                    {
                        Received = statistics.BytesReceived,
                        Sent = statistics.BytesSent
                    };
                }
                catch (NetworkInformationException) { }
            }

            long tick = Stopwatch.GetTimestamp();
            double elapsed = (tick - previousTick) / (double)Stopwatch.Frequency;
            if (!active)
            {
                sample.DownloadRate = 0;
                sample.UploadRate = 0;
            }
            else if (previousTick != 0 && elapsed > 0)
            {
                foreach (var reading in current)
                {
                    NetworkCounters before;
                    var after = reading.Value;
                    if (!previous.TryGetValue(reading.Key, out before) ||
                        after.Received < before.Received || after.Sent < before.Sent) continue;

                    sample.DownloadRate = (sample.DownloadRate ?? 0) + (after.Received - before.Received) / elapsed;
                    sample.UploadRate = (sample.UploadRate ?? 0) + (after.Sent - before.Sent) / elapsed;
                }
            }

            previous = current;
            previousTick = tick;
        }

        private struct NetworkCounters
        {
            public long Received, Sent;
        }
    }

    internal sealed class DiskRates : IDisposable
    {
        private IntPtr query, readBytes, writeBytes;

        public DiskRates()
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0) return;
            PdhAddEnglishCounter(query, @"\PhysicalDisk(_Total)\Disk Read Bytes/sec", IntPtr.Zero, out readBytes);
            PdhAddEnglishCounter(query, @"\PhysicalDisk(_Total)\Disk Write Bytes/sec", IntPtr.Zero, out writeBytes);
        }

        public void Read(Sample sample)
        {
            if (query == IntPtr.Zero || PdhCollectQueryData(query) != 0) return;
            sample.ReadRate = Rate(readBytes);
            sample.WriteRate = Rate(writeBytes);
        }

        private static double? Rate(IntPtr counter)
        {
            uint type;
            CounterValue value;
            if (counter == IntPtr.Zero || PdhGetFormattedCounterValue(counter, 0x200, out type, out value) != 0 ||
                value.Status > 1 || value.Number < 0) return null;
            return value.Number;
        }

        public void Dispose()
        {
            if (query != IntPtr.Zero) PdhCloseQuery(query);
            query = IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct CounterValue
        {
            [FieldOffset(0)] public uint Status;
            [FieldOffset(8)] public double Number;
        }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhOpenQuery(string source, IntPtr data, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr data, out IntPtr counter);
        [DllImport("pdh.dll")]
        private static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll")]
        private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out CounterValue value);
        [DllImport("pdh.dll")]
        private static extern uint PdhCloseQuery(IntPtr query);
    }
}
