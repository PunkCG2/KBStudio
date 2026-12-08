using System.Diagnostics;
using System.Runtime.InteropServices;

namespace H83Studio.App;

/// <summary>The other KBStudio windows running on this PC (same process name).</summary>
public static class OtherInstance
{
    /// <summary>
    /// Brings another KBStudio window to the front (restored if minimised). Best effort: Windows may only flash its
    /// taskbar button when this window is not in the foreground. Returns false when no other window was found.
    /// </summary>
    public static bool BringToFront()
    {
        try
        {
            using var me = Process.GetCurrentProcess();
            foreach (var p in Process.GetProcessesByName(me.ProcessName))
            {
                using (p)
                {
                    if (p.Id == me.Id) continue;
                    var hwnd = p.MainWindowHandle;
                    if (hwnd == IntPtr.Zero) continue;
                    if (IsIconic(hwnd)) ShowWindow(hwnd, SwRestore);
                    SetForegroundWindow(hwnd);
                    return true;
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return false;
    }

    private const int SwRestore = 9;

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
}
