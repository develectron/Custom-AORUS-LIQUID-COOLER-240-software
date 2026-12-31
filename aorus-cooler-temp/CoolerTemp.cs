// Shows the CPU temperature, alternating with the GPU temperature, on an AORUS LIQUID COOLER (USB 1044:7A46).
// Only the temperature command (0xE0) and, with --ring 1, the layout colour command (0xE4) are sent:
// no fan, pump, image or firmware commands, and never the commit (0xB6) that Gigabyte sends after 0xE4.
// Command format from https://github.com/Ylous/AorusLiquidCoolerTemperature (tested there on the 240), with the
// meaning of each byte taken from AORUS Engine 2.3.1, which repeats this same command every 2 seconds:
//   E0, AMD flag, temperature, cores, GHz, tenths of GHz, threads, 0
//
// The screen has no CPU/GPU label that can be changed safely, so the clock speed is the marker:
// the real CPU clock during the CPU turn, 0.0 during the GPU turn. Only visible in layouts that show the clock.
//
//   CoolerTemp.exe                     normal use: reads the CPU sensor (needs administrator rights)
//   CoolerTemp.exe --cpu 10 --gpu 10   seconds to show each one (these are the defaults, --gpu 0 = CPU only)
//   CoolerTemp.exe --ring 1            blue ring during the CPU turn, red during the GPU turn (selects layout 1)
//   CoolerTemp.exe --ring 2            layout 1 for CPU, layout 2 for GPU, both with a white filter (needs the pictures from logo.ps1)
//   CoolerTemp.exe --test gpu 20       sends the real GPU temperature for 20 seconds
//   CoolerTemp.exe --test 55 20        sends a fixed 55 degrees for 20 seconds, needs no sensor
//   CoolerTemp.exe --sensor            reads both sensors once, sends nothing
//
// The cooler may use the received value for its fans. The GPU is therefore only shown while the CPU
// is below GpuAllowedBelowCpu; above that the CPU temperature is sent all the time.
//
// Build: see build.ps1. Results go to CoolerTemp.log next to the program. Exit code 0 = OK.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32.SafeHandles;

static class CoolerTemp
{
    const int IntervalMs = 2000;
    const int MaxFailedReads = 5;
    const int GpuAllowedBelowCpu = 70;
    const int FailsafeTemp = 75; // sent when the sensor stops working, so the cooler does not idle on an old low value

    const float FallbackGhz = 3.7f; // Ryzen 9 5900X base clock, used when the clock cannot be read
    const byte Cores = 12, Threads = 24;

    static readonly string Dir = AppDomain.CurrentDomain.BaseDirectory;
    static readonly string LogPath = Path.Combine(Dir, "CoolerTemp.log");

    static int Main(string[] args)
    {
        bool isNew;
        using (new Mutex(true, "Global\\AorusCoolerTemp", out isNew))
        {
            if (!isNew) return 3;
            try
            {
                AppDomain.CurrentDomain.AssemblyResolve += ResolveFromLib;
                if (args.Length == 3 && args[0] == "--test" && args[1] == "gpu") return TestGpu(int.Parse(args[2]));
                if (args.Length == 3 && args[0] == "--test") return Test(int.Parse(args[1]), int.Parse(args[2]), false);
                if (args.Length == 1 && args[0] == "--sensor") return ReadSensorOnce();
                int cpuSeconds = 10, gpuSeconds = 10, ring = 0;
                bool valid = args.Length % 2 == 0;
                for (int i = 0; valid && i < args.Length; i += 2)
                {
                    if (args[i] == "--cpu") valid = int.TryParse(args[i + 1], out cpuSeconds) && cpuSeconds >= 2 && cpuSeconds <= 600;
                    else if (args[i] == "--gpu") valid = int.TryParse(args[i + 1], out gpuSeconds) && gpuSeconds >= 0 && gpuSeconds <= 60;
                    else if (args[i] == "--ring") valid = int.TryParse(args[i + 1], out ring) && ring >= 0 && ring <= 2;
                    else valid = false;
                }
                if (valid) return Run(cpuSeconds, gpuSeconds, ring);
                Log("Unknown arguments: " + string.Join(" ", args));
                return 2;
            }
            catch (Exception e)
            {
                Log("Stopped: " + e);
                return 1;
            }
        }
    }

    static int Test(int temp, int seconds, bool gpuMarker)
    {
        if (temp < 20 || temp > 95 || seconds < 1 || seconds > 120) { Log("Test values out of range"); return 2; }
        if (AorusEngineRunning()) { Log("Test skipped: AORUS Engine is running"); return 4; }
        int ok = 0, failed = 0;
        DateTime end = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < end)
        {
            string error = Send(temp, gpuMarker ? 0f : FallbackGhz);
            if (error == null) ok++; else { failed++; Log("Test send failed: " + error); }
            Thread.Sleep(IntervalMs);
        }
        Log("Test finished: " + temp + " C, accepted " + ok + ", failed " + failed);
        return ok > 0 && failed == 0 ? 0 : 1;
    }

    static int TestGpu(int seconds)
    {
        int? t;
        using (Sensors sensors = new Sensors()) t = sensors.ReadGpu();
        if (t == null) { Log("Test: no GPU temperature"); return 1; }
        return Test(t.Value, seconds, true);
    }

    static int ReadSensorOnce()
    {
        using (Sensors sensors = new Sensors())
        {
            int? cpu = null, gpu = null;
            for (int i = 0; i < 3 && (cpu == null || gpu == null); i++) { cpu = sensors.ReadCpu(); gpu = sensors.ReadGpu(); Thread.Sleep(500); }
            float? ghz = cpu == null ? null : sensors.ReadCpuGhz();
            Log("Sensors: CPU " + (cpu == null ? "not readable (needs administrator rights and PawnIO)" : cpu + " C at " + (ghz == null ? "unknown clock" : ghz.Value.ToString("0.0") + " GHz"))
                + ", GPU " + (gpu == null ? "not readable" : gpu + " C"));
            return cpu == null ? 1 : 0;
        }
    }

    static int Run(int cpuSeconds, int gpuSeconds, int ring)
    {
        using (Sensors sensors = new Sensors())
        {
            Log("Started: CPU " + cpuSeconds + " s, GPU " + gpuSeconds + " s, ring colours " + (ring == 2 ? "in two layouts" : ring == 1 ? "on" : "off"));
            Stopwatch clock = Stopwatch.StartNew();
            int failedReads = 0;
            string lastState = null;
            bool? ringIsGpu = null; // look last sent; null = unknown, send again
            Stopwatch ringSent = Stopwatch.StartNew();
            while (true)
            {
                string state;
                if (AorusEngineRunning())
                {
                    state = "Paused: AORUS Engine is running";
                    ringIsGpu = null;
                }
                else
                {
                    int? cpu = null, gpu = null;
                    string readError = "no value";
                    try { cpu = sensors.ReadCpu(); } catch (Exception e) { readError = e.Message; }
                    failedReads = cpu == null ? failedReads + 1 : 0;

                    bool gpuTurn = gpuSeconds > 0 && clock.Elapsed.TotalSeconds % (cpuSeconds + gpuSeconds) >= cpuSeconds;
                    if (gpuTurn && cpu != null && cpu < GpuAllowedBelowCpu)
                    {
                        try { gpu = sensors.ReadGpu(); } catch (Exception) { } // falls back to the CPU value
                    }

                    string sendError = null;
                    if (gpu != null) sendError = Send(gpu.Value, 0f);
                    else if (cpu != null) sendError = Send(cpu.Value, sensors.ReadCpuGhz() ?? FallbackGhz);
                    else if (failedReads >= MaxFailedReads) sendError = Send(FailsafeTemp, FallbackGhz);

                    // When the turn changes, and once a minute because the cooler can go back to its saved look by itself.
                    if (ring != 0 && sendError == null && (ringIsGpu != (gpu != null) || ringSent.Elapsed.TotalSeconds >= 60))
                    {
                        sendError = SendRing(gpu != null, ring);
                        if (sendError == null) { ringIsGpu = gpu != null; ringSent.Restart(); }
                    }
                    if (sendError != null) ringIsGpu = null;

                    if (sendError != null) state = "Cooler not reachable: " + sendError;
                    else if (failedReads >= MaxFailedReads) state = "CPU sensor failed (" + readError + "), sending failsafe " + FailsafeTemp + " C";
                    else if (failedReads > 0) state = lastState;
                    else state = "OK: sending temperatures";
                }
                if (state != lastState && state != null) { Log(state); lastState = state; } // log changes only
                Thread.Sleep(gpuSeconds > 0 ? 1000 : IntervalMs);
            }
        }
    }

    static bool AorusEngineRunning()
    {
        Process[] p = Process.GetProcessesByName("AORUS");
        foreach (Process x in p) x.Dispose();
        return p.Length > 0;
    }

    static Assembly ResolveFromLib(object sender, ResolveEventArgs e)
    {
        string path = Path.Combine(Dir, "lib", new AssemblyName(e.Name).Name + ".dll");
        return File.Exists(path) ? Assembly.LoadFrom(path) : null;
    }

    static void Log(string text)
    {
        try
        {
            if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 200000) File.Delete(LogPath);
            File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + text + Environment.NewLine);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // ---- Temperatures through LibreHardwareMonitorLib.dll in the lib folder ----
    sealed class Sensors : IDisposable
    {
        readonly Computer computer;

        public Sensors()
        {
            computer = new Computer();
            computer.IsCpuEnabled = true;
            computer.IsGpuEnabled = true;
            computer.Open();
        }

        public int? ReadCpu() { return Read("Cpu", "Core (Tctl"); }
        public int? ReadGpu() { return Read("Gpu", "GPU Core"); }

        // Fastest core, from the values ReadCpu() just refreshed.
        public float? ReadCpuGhz()
        {
            float best = 0;
            foreach (IHardware hw in computer.Hardware)
            {
                if (hw.HardwareType != HardwareType.Cpu) continue;
                foreach (ISensor s in hw.Sensors)
                    if (s.SensorType == SensorType.Clock && s.Name.StartsWith("Core") && s.Value != null && s.Value.Value < 7000)
                        best = Math.Max(best, s.Value.Value);
            }
            return best >= 400 ? best / 1000f : (float?)null;
        }

        // Returns the preferred sensor, or the hottest one if the preferred name is missing.
        int? Read(string hardwareType, string preferred)
        {
            float best = float.NaN;
            bool bestPreferred = false;
            foreach (IHardware hw in computer.Hardware)
            {
                if (!hw.HardwareType.ToString().StartsWith(hardwareType)) continue;
                hw.Update();
                foreach (ISensor s in hw.Sensors)
                {
                    if (s.SensorType != SensorType.Temperature || s.Value == null) continue;
                    float v = s.Value.Value;
                    if (!(v >= 5 && v <= 115)) continue; // ignores NaN, 0 and nonsense
                    string name = s.Name;
                    bool isPreferred = name.StartsWith(preferred);
                    if (float.IsNaN(best) || (isPreferred && !bestPreferred) || (isPreferred == bestPreferred && v > best)) { best = v; bestPreferred = isPreferred; }
                }
            }
            return float.IsNaN(best) ? (int?)null : (int)Math.Round(best);
        }

        public void Dispose() { computer.Close(); }
    }

    // ---- USB ----
    static string Send(int temp, float ghz)
    {
        temp = Math.Max(1, Math.Min(99, temp));
        int tenths = (int)Math.Round(Math.Max(0f, Math.Min(9.9f, ghz)) * 10);
        // First byte is the report ID (0), then the 8-byte command.
        return SendReport(new byte[] { 0x00, 0xE0, 0x01, (byte)temp, Cores, (byte)(tenths / 10), (byte)(tenths % 10), Threads, 0x00 });
    }

    // E4, layout 1, brightness 0, speed 0, colour 1 (the ring), colour 2; colours are RGB565. Other values as saved by RGB Fusion.
    static string SendRing(bool gpu, int ring)
    {
        if (ring == 2) return SendReport(new byte[] { 0x00, 0xE4, (byte)(gpu ? 2 : 1), 0, 0, 0xFF, 0xFF, 0xFF, 0xFF });
        return SendReport(gpu ? new byte[] { 0x00, 0xE4, 1, 0, 0, 0xF8, 0x00, 0xF8, 0x1F }   // red
                              : new byte[] { 0x00, 0xE4, 1, 0, 0, 0x07, 0xFF, 0xF8, 0x1F }); // cyan
    }

    static string SendReport(byte[] report)
    {
        string path = FindCooler();
        if (path == null) return "device 1044:7A46 not found";
        using (SafeFileHandle h = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            if (h.IsInvalid) return "open failed, error " + Marshal.GetLastWin32Error();
            return HidD_SetFeature(h, report, report.Length) ? null : "send failed, error " + Marshal.GetLastWin32Error();
        }
    }

    static string FindCooler()
    {
        Guid hid;
        HidD_GetHidGuid(out hid);
        IntPtr set = SetupDiGetClassDevs(ref hid, null, IntPtr.Zero, 0x12); // present + interface
        if (set == new IntPtr(-1)) return null;
        try
        {
            SP_DEVICE_INTERFACE_DATA d = new SP_DEVICE_INTERFACE_DATA();
            d.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
            for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hid, i, ref d); i++)
            {
                int size;
                SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out size, IntPtr.Zero);
                IntPtr buf = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(set, ref d, buf, size, out size, IntPtr.Zero)) continue;
                    string path = Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4));
                    if (path.IndexOf("vid_1044&pid_7a46&mi_01", StringComparison.OrdinalIgnoreCase) >= 0) return path;
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            return null;
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid guid; public int flags; public IntPtr reserved; }

    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_SetFeature(SafeFileHandle h, byte[] b, int len);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, string e, IntPtr w, int f);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr i, ref Guid g, int n, ref SP_DEVICE_INTERFACE_DATA d);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA d, IntPtr b, int len, out int req, IntPtr i);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sec, uint c, uint f, IntPtr t);
}
