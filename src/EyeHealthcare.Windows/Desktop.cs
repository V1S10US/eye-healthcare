using Microsoft.Win32;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace EyeHealthcare.Windows;

public sealed class Desktop : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Bounds { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct Info { public int Size; public Bounds Monitor, Work; public int Flags; }
    [StructLayout(LayoutKind.Sequential)]
    struct Input { public uint Size, Time; }
    delegate bool MonitorCallback(nint monitor, nint dc, nint rect, nint data);
    [DllImport("user32", SetLastError = true)] static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorCallback callback, nint data);
    [DllImport("user32", EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfo(nint monitor, ref Info info);
    [DllImport("user32", SetLastError = true)] static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32")] static extern bool GetLastInputInfo(ref Input input);
    [DllImport("kernel32")] static extern void QueryUnbiasedInterruptTimePrecise(out ulong time);
    [DllImport("wtsapi32", SetLastError = true)] static extern bool WTSRegisterSessionNotification(nint hwnd, int flags);
    [DllImport("wtsapi32")] static extern bool WTSUnRegisterSessionNotification(nint hwnd);
    [DllImport("user32")] public static extern nint GetForegroundWindow();
    [DllImport("user32")] public static extern bool SetForegroundWindow(nint hwnd);

    [DllImport("kernel32")] static extern ulong GetTickCount64();
    public static long Total => (long)GetTickCount64();
    [DllImport("user32")] static extern bool GetWindowRect(nint hwnd, out Bounds rect);
    public static bool Covers(nint hwnd, Bounds expected) =>
        GetWindowRect(hwnd, out var rect) && rect.Equals(expected);

    public static long Awake { get { QueryUnbiasedInterruptTimePrecise(out var value); return (long)(value / 10000); } }
    public static long Idle
    {
        get
        {
            Input input = new() { Size = 8 };
            return GetLastInputInfo(ref input) ? unchecked((uint)Total - input.Time) : 0;
        }
    }

    public static List<Bounds> Screens()
    {
        List<Bounds> result = [];
        if (!EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            Info info = new() { Size = Marshal.SizeOf<Info>() };
            if (!GetMonitorInfo(monitor, ref info)) return false;
            if ((info.Flags & 1) != 0) result.Insert(0, info.Monitor);
            else result.Add(info.Monitor);
            return true;
        }, 0) || result.Count == 0) throw new Win32Exception();
        return result;
    }

    public static void Position(nint window, Bounds b)
    {
        if (!SetWindowPos(window, -1, b.Left, b.Top, b.Right - b.Left, b.Bottom - b.Top, 0x10))
            throw new Win32Exception();
    }

    public static void Startup(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if (enabled) key.SetValue("EyeHealthcare", $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue("EyeHealthcare", false);
    }

    readonly HwndSource window = new(new HwndSourceParameters("EyeHealthcareEvents") { WindowStyle = 0, Width = 0, Height = 0 });
    public event Action<bool, bool>? SystemChanged;
    public event Action? DisplaysChanged;
    public Desktop()
    {
        window.AddHook(Hook);
        if (!WTSRegisterSessionNotification(window.Handle, 0)) throw new Win32Exception();
    }

    nint Hook(nint hwnd, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == 0x2B1 && (int)w is 7 or 8)
            window.Dispatcher.InvokeAsync(() => SystemChanged?.Invoke(false, w == 7));
        if (msg == 0x218 && (int)w is 4 or 6 or 7 or 18)
            window.Dispatcher.InvokeAsync(() => SystemChanged?.Invoke(true, w == 4));
        if (msg is 0x7E or 0x2E0)
            window.Dispatcher.InvokeAsync(() => DisplaysChanged?.Invoke());
        return 0;
    }
    public void Dispose()
    {
        WTSUnRegisterSessionNotification(window.Handle);
        window.RemoveHook(Hook);
        window.Dispose();
    }
}
