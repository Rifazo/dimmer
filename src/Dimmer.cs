// Dimmer - a tiny tray app to control screen brightness.
// Click the tray icon -> slider. Right-click -> menu.
// Backends: WMI (laptop panels), DDC/CI (external monitors), gamma ramp (software fallback).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Program
{
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    [STAThread]
    static void Main()
    {
        bool created;
        using (var mutex = new Mutex(true, "Dimmer_SingleInstance", out created))
        {
            if (!created) return;
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new TrayApp());
        }
    }
}

static class Settings
{
    const string KeyPath = @"Software\Dimmer";
    const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "Dimmer";

    public static int GetInt(string name, int def)
    {
        using (var k = Registry.CurrentUser.OpenSubKey(KeyPath))
        {
            object v = k == null ? null : k.GetValue(name);
            return v is int ? (int)v : def;
        }
    }

    public static void SetInt(string name, int value)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(KeyPath)) k.SetValue(name, value, RegistryValueKind.DWord);
    }

    public static bool StartupEnabled
    {
        get
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunPath))
                return k != null && k.GetValue(RunName) != null;
        }
        set
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunPath))
            {
                if (value) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\"");
                else if (k.GetValue(RunName) != null) k.DeleteValue(RunName);
            }
        }
    }
}

class Backend
{
    // ---- DDC/CI (external monitors) ----
    delegate bool MonitorEnumProc(IntPtr hMon, IntPtr hdc, ref RECT rc, IntPtr data);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int l, t, r, b; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription;
    }
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
    [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMon, out uint count);
    [DllImport("dxva2.dll")] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMon, uint count, [Out] PHYSICAL_MONITOR[] arr);
    [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitors(uint count, PHYSICAL_MONITOR[] arr);
    [DllImport("dxva2.dll")] static extern bool GetMonitorBrightness(IntPtr h, out uint min, out uint cur, out uint max);
    [DllImport("dxva2.dll")] static extern bool SetMonitorBrightness(IntPtr h, uint value);

    // ---- Gamma ramp (software fallback) ----
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateDC(string drv, string dev, string output, IntPtr init);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern bool SetDeviceGammaRamp(IntPtr hdc, ushort[] ramp);

    bool hasWmi, hasDdc;
    public bool Hardware { get { return hasWmi || hasDdc; } }
    public string Mode = "detecting...", Signal = "--", Output = "--";

    // Returns current hardware brightness (0-100), or -1 if only software dimming is possible.
    public int Detect()
    {
        int wmi = WmiGet();
        int ddc = DdcGet();
        hasWmi = wmi >= 0;
        hasDdc = ddc >= 0;
        if (hasWmi && hasDdc) Mode = "hardware: panel + monitor";
        else if (hasWmi) Mode = "hardware: laptop panel";
        else if (hasDdc) Mode = "hardware: monitor DDC/CI";
        else Mode = "software dim (gamma)";
        Signal = hasWmi && hasDdc ? "PANEL+DDC" : hasWmi ? "PANEL" : hasDdc ? "DDC/CI" : "GAMMA";
        Output = Hardware ? "BACKLIGHT" : "SOFTWARE";
        return hasWmi ? wmi : ddc;
    }

    public void Set(int level)
    {
        level = Math.Max(0, Math.Min(100, level));
        if (hasWmi) WmiSet(level);
        if (hasDdc) DdcSet(level);
        if (!Hardware) GammaSet(level);
    }

    public void Restore()
    {
        if (!Hardware) GammaSet(100);
    }

    // ----- WMI -----
    static int WmiGet()
    {
        try
        {
            using (var s = new ManagementObjectSearcher("root\\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness"))
                foreach (ManagementObject o in s.Get())
                    return Convert.ToInt32(o["CurrentBrightness"]);
        }
        catch { }
        return -1;
    }

    static void WmiSet(int level)
    {
        try
        {
            using (var s = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM WmiMonitorBrightnessMethods"))
                foreach (ManagementObject o in s.Get())
                    o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)level });
        }
        catch { }
    }

    // ----- DDC/CI -----
    static List<PHYSICAL_MONITOR[]> OpenMonitors()
    {
        var list = new List<PHYSICAL_MONITOR[]>();
        MonitorEnumProc proc = (IntPtr h, IntPtr dc, ref RECT rc, IntPtr d) =>
        {
            uint n;
            if (GetNumberOfPhysicalMonitorsFromHMONITOR(h, out n) && n > 0)
            {
                var arr = new PHYSICAL_MONITOR[n];
                if (GetPhysicalMonitorsFromHMONITOR(h, n, arr)) list.Add(arr);
            }
            return true;
        };
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, proc, IntPtr.Zero);
        GC.KeepAlive(proc);
        return list;
    }

    static void CloseMonitors(List<PHYSICAL_MONITOR[]> list)
    {
        foreach (var arr in list) DestroyPhysicalMonitors((uint)arr.Length, arr);
    }

    static int DdcGet()
    {
        var list = OpenMonitors();
        try
        {
            foreach (var arr in list)
                foreach (var m in arr)
                {
                    uint min, cur, max;
                    if (GetMonitorBrightness(m.hPhysicalMonitor, out min, out cur, out max) && max > min)
                        return (int)Math.Round((cur - min) * 100.0 / (max - min));
                }
        }
        finally { CloseMonitors(list); }
        return -1;
    }

    static void DdcSet(int level)
    {
        var list = OpenMonitors();
        try
        {
            foreach (var arr in list)
                foreach (var m in arr)
                {
                    uint min, cur, max;
                    if (GetMonitorBrightness(m.hPhysicalMonitor, out min, out cur, out max) && max > min)
                        SetMonitorBrightness(m.hPhysicalMonitor, (uint)(min + Math.Round((max - min) * level / 100.0)));
                    else
                        SetMonitorBrightness(m.hPhysicalMonitor, (uint)level);
                }
        }
        finally { CloseMonitors(list); }
    }

    // ----- Gamma -----
    static ushort[] Ramp(double factor)
    {
        var ramp = new ushort[768];
        for (int i = 0; i < 256; i++)
        {
            int v = (int)Math.Min(65535, i * 256 * factor);
            ramp[i] = ramp[i + 256] = ramp[i + 512] = (ushort)v;
        }
        return ramp;
    }

    static void GammaSet(int level)
    {
        // Windows refuses ramps that are "too dark", so start at the wanted level and back off until accepted.
        double want = 0.25 + 0.75 * level / 100.0;
        foreach (var screen in Screen.AllScreens)
        {
            IntPtr dc = CreateDC(screen.DeviceName, null, null, IntPtr.Zero);
            if (dc == IntPtr.Zero) continue;
            try
            {
                for (double f = want; ; f += 0.05)
                {
                    if (f >= 1.0) { SetDeviceGammaRamp(dc, Ramp(1.0)); break; }
                    if (SetDeviceGammaRamp(dc, Ramp(f))) break;
                }
            }
            finally { DeleteDC(dc); }
        }
    }
}


