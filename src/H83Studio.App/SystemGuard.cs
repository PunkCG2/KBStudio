using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace H83Studio.App;

/// <summary>
/// Held during bootloader operations (UI thread only): keeps the PC awake (power request + execution state),
/// asks Windows to hold shutdown/logoff, and makes sure only one KBStudio instance talks to the bootloader.
/// Reference-counted: nested holders share one set of system requests, released by the last one.
/// </summary>
public sealed class SystemGuard : IDisposable
{
    private static readonly Mutex BootloaderMutex = new(false, @"Local\H83Studio.Bootloader");
    private static int _depth;
    private static IntPtr _hwnd;
    private static IntPtr _powerRequest = IntPtr.Zero;
    private bool _disposed;
    private readonly bool _ownsMutex;

    private SystemGuard(bool ownsMutex) => _ownsMutex = ownsMutex;

    /// <summary>
    /// Takes the guard, or returns null when another instance is using the bootloader.
    /// <paramref name="withoutMutex"/> proceeds even if the lock is held (only after the user confirmed that no other
    /// KBStudio is running: any process could hold a named lock and would otherwise block recovery forever).
    /// </summary>
    public static SystemGuard? TryBegin(Window owner, string reason, bool withoutMutex = false)
    {
        bool owned;
        try { owned = BootloaderMutex.WaitOne(0); }
        catch (AbandonedMutexException) { owned = true; } // previous holder crashed; we own it now
        if (!owned && !withoutMutex) return null;

        try
        {
            if (_depth++ == 0) Acquire(owner, reason);
        }
        catch
        {
            _depth--;
            if (owned) BootloaderMutex.ReleaseMutex();
            throw;
        }
        return new SystemGuard(owned);
    }

    /// <summary>True when another KBStudio process is running (then the held lock is legitimate).</summary>
    public static bool OtherInstanceRunning()
    {
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        return System.Diagnostics.Process.GetProcessesByName(me.ProcessName).Any(p => { using (p) return p.Id != me.Id; });
    }

    private static void Acquire(Window owner, string reason)
    {
        {
            _hwnd = new WindowInteropHelper(owner).Handle;
            SetThreadExecutionState(EsContinuous | EsSystemRequired);
            if (_hwnd != IntPtr.Zero) ShutdownBlockReasonCreate(_hwnd, reason);
            var ctx = new REASON_CONTEXT { Version = 0, Flags = 1 /* POWER_REQUEST_CONTEXT_SIMPLE_STRING */, SimpleReasonString = reason };
            _powerRequest = PowerCreateRequest(ref ctx);
            if (_powerRequest != IntPtr.Zero && _powerRequest != new IntPtr(-1))
            {
                PowerSetRequest(_powerRequest, 1 /* PowerRequestSystemRequired */);
                PowerSetRequest(_powerRequest, 3 /* PowerRequestExecutionRequired */);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (--_depth == 0)
        {
            SetThreadExecutionState(EsContinuous);
            if (_hwnd != IntPtr.Zero) ShutdownBlockReasonDestroy(_hwnd);
            if (_powerRequest != IntPtr.Zero && _powerRequest != new IntPtr(-1))
            {
                PowerClearRequest(_powerRequest, 3);
                PowerClearRequest(_powerRequest, 1);
                CloseHandle(_powerRequest);
            }
            _powerRequest = IntPtr.Zero;
        }
        if (_ownsMutex) BootloaderMutex.ReleaseMutex();
    }

    private const uint EsContinuous = 0x80000000, EsSystemRequired = 0x00000001;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct REASON_CONTEXT
    {
        public uint Version;
        public uint Flags;
        [MarshalAs(UnmanagedType.LPWStr)] public string SimpleReasonString;
    }

    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint flags);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr PowerCreateRequest(ref REASON_CONTEXT ctx);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool PowerSetRequest(IntPtr h, int type);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool PowerClearRequest(IntPtr h, int type);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool ShutdownBlockReasonCreate(IntPtr hwnd, string reason);
    [DllImport("user32.dll")] private static extern bool ShutdownBlockReasonDestroy(IntPtr hwnd);
}
