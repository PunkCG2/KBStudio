using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace H83Studio.Core.Firmware;

/// <summary>Byte pipe to a bootloader: one OUT endpoint for commands, one IN endpoint for replies.</summary>
public interface IDfuTransport : IDisposable
{
    /// <summary>Control endpoint packet size; a command whose length is a multiple of it needs a zero-length packet.</summary>
    int MaxPacketSize0 { get; }
    void Write(ReadOnlySpan<byte> data);
    /// <summary>Reads one reply (up to <paramref name="maxLength"/> bytes).</summary>
    byte[] Read(int maxLength);
    /// <summary>Reads one reply, or returns null if none arrives within <paramref name="timeoutMs"/>.</summary>
    byte[]? ReadWithTimeout(int maxLength, int timeoutMs);
    /// <summary>Reads and discards every reply still queued (late answers to earlier commands) until the line is quiet.</summary>
    void Drain();
    /// <summary>Error recovery for a halted endpoint: abort pending transfers and reset both pipes (CLEAR_FEATURE).</summary>
    void ResetPipes();
}

/// <summary>Where the WB32 bootloader stands on this PC.</summary>
public enum BootloaderState
{
    /// <summary>No device 342D:DFA0 connected.</summary>
    NotPresent,
    /// <summary>Connected and bound to WinUSB: the app can talk to it.</summary>
    Ready,
    /// <summary>Connected but with another driver (none, or usbipd for WSL): driver setup is needed.</summary>
    NeedsDriver,
}

/// <summary>WinUSB transport for the WB32 ROM bootloader (USB 342D:DFA0, bulk endpoints 0x01 / 0x81).</summary>
public sealed class WinUsbDevice : IDfuTransport
{
    public const ushort VendorId = 0x342D;
    public const ushort ProductId = 0xDFA0;

    /// <summary>Device interface GUID set by WestberryTech's WinUSB INF (wb_device_in_dfu_mode.inf).</summary>
    public static readonly Guid InterfaceGuid = new("89B0FDF0-3D22-4408-8393-32147BA508CE");

    private const byte PipeOut = 0x01, PipeIn = 0x81;

    private readonly SafeFileHandle _file;
    private readonly IntPtr _winusb;

    public int MaxPacketSize0 { get; }

    private readonly uint _timeoutMs;

    private WinUsbDevice(SafeFileHandle file, IntPtr winusb, int maxPacket0, int timeoutMs)
    {
        _file = file;
        _winusb = winusb;
        MaxPacketSize0 = maxPacket0;
        _timeoutMs = (uint)timeoutMs;
    }

    /// <summary>Requires bulk endpoints 0x01 (OUT) and 0x81 (IN) on interface 0, like the vendor tool expects.</summary>
    private static void CheckPipes(IntPtr h)
    {
        bool outOk = false, inOk = false;
        for (byte i = 0; i < 4; i++)
        {
            if (!Native.WinUsb_QueryPipe(h, 0, i, out var pipe)) break;
            if (pipe.PipeType == 2 /* bulk */ && pipe.PipeId == PipeOut) outOk = true;
            if (pipe.PipeType == 2 && pipe.PipeId == PipeIn) inOk = true;
        }
        if (!outOk || !inOk) throw new IOException(L.T("El bootloader no tiene los extremos USB esperados (0x01 / 0x81).", "The bootloader does not have the expected USB endpoints (0x01 / 0x81)."));
    }

    private static string? GetString(IntPtr h, byte index)
    {
        if (index == 0) return null;
        var buf = new byte[255];
        if (!Native.WinUsb_GetDescriptor(h, 0x03 /* string */, index, 0x0409, buf, (uint)buf.Length, out var n) || n < 2) return null;
        int length = (int)Math.Min(n, buf[0]) - 2;
        return length <= 0 ? "" : System.Text.Encoding.Unicode.GetString(buf, 2, length);
    }

    /// <summary>Reports whether the bootloader is connected and usable.</summary>
    public static (BootloaderState State, string? Driver, int Count) Probe()
    {
        var (count, service) = FindDevNodes();
        if (count == 0) return (BootloaderState.NotPresent, null, 0);
        bool winusb = string.Equals(service, "WinUSB", StringComparison.OrdinalIgnoreCase) && FindInterfacePaths().Count > 0;
        return (winusb ? BootloaderState.Ready : BootloaderState.NeedsDriver, service, count);
    }

    /// <summary>Opens the bootloader. Throws IOException when it is absent or has no WinUSB driver.</summary>
    public static WinUsbDevice Open(int timeoutMs = 5000)
    {
        // Every WestberryTech chip in bootloader mode is 342D:DFA0: refuse to guess which one is the keyboard.
        if (FindDevNodes().Count > 1) throw new IOException(L.T("Hay más de un dispositivo WB32 en modo de carga. Deja conectado solo el teclado.", "More than one WB32 device is in bootloader mode. Leave only the keyboard connected."));
        var paths = FindInterfacePaths();
        if (paths.Count == 0) throw new IOException(L.T("El teclado no está en modo de carga, o falta el driver WinUSB.", "The keyboard is not in bootloader mode, or the WinUSB driver is missing."));
        if (paths.Count > 1) throw new IOException(L.T("Hay más de un dispositivo WB32 en modo de carga. Deja conectado solo el teclado.", "More than one WB32 device is in bootloader mode. Leave only the keyboard connected."));
        var path = paths[0];
        var file = Native.CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000080 /* OVERLAPPED | NORMAL */, IntPtr.Zero);
        if (file.IsInvalid) throw new IOException(L.T($"No se pudo abrir el bootloader (error Win32 {Marshal.GetLastWin32Error()}).", $"Could not open the bootloader (Win32 error {Marshal.GetLastWin32Error()})."));
        if (!Native.WinUsb_Initialize(file, out var h))
        {
            int err = Marshal.GetLastWin32Error();
            file.Dispose();
            throw new IOException(L.T($"WinUsb_Initialize falló (error Win32 {err}).", $"WinUsb_Initialize failed (Win32 error {err})."));
        }
        try
        {
            uint t = (uint)timeoutMs;
            // Without a timeout a stuck transfer would block forever; refuse to continue if it cannot be set.
            if (!Native.WinUsb_SetPipePolicy(h, PipeOut, 0x03 /* PIPE_TRANSFER_TIMEOUT */, 4, ref t) ||
                !Native.WinUsb_SetPipePolicy(h, PipeIn, 0x03, 4, ref t))
                throw new IOException(L.T($"No se pudo fijar el tiempo de espera USB (error Win32 {Marshal.GetLastWin32Error()}).", $"Could not set the USB timeout (Win32 error {Marshal.GetLastWin32Error()})."));

            var desc = new byte[18];
            if (!Native.WinUsb_GetDescriptor(h, 0x01 /* device */, 0, 0, desc, (uint)desc.Length, out var n) || n < 18 || desc[7] == 0)
                throw new IOException(L.T("No se pudo leer el descriptor USB del bootloader.", "Could not read the bootloader USB descriptor."));
            ushort vid = (ushort)(desc[8] | desc[9] << 8), pid = (ushort)(desc[10] | desc[11] << 8);
            if (vid != VendorId || pid != ProductId) throw new IOException(L.T($"Dispositivo inesperado {vid:X4}:{pid:X4}.", $"Unexpected device {vid:X4}:{pid:X4}."));

            // The vendor tool also checks these strings: only WestberryTech's ROM bootloader answers this way.
            var manufacturer = GetString(h, desc[14]) ?? "";
            var product = GetString(h, desc[15]) ?? "";
            if (!manufacturer.Contains("Westberry", StringComparison.OrdinalIgnoreCase) || !product.Contains("DFU", StringComparison.OrdinalIgnoreCase))
                throw new IOException(L.T($"El dispositivo 342D:DFA0 no se identifica como bootloader WB32 («{manufacturer}» / «{product}»).", $"Device 342D:DFA0 does not identify itself as a WB32 bootloader (\"{manufacturer}\" / \"{product}\")."));
            CheckPipes(h);

            var dev = new WinUsbDevice(file, h, desc[7], timeoutMs);
            dev.Drain(); // discard anything left from a previous session; endpoint resets are kept for error recovery
            return dev;
        }
        catch
        {
            Native.WinUsb_Free(h);
            file.Dispose();
            throw;
        }
    }

    public void Write(ReadOnlySpan<byte> data)
    {
        var buf = data.ToArray();
        if (!Native.WinUsb_WritePipe(_winusb, PipeOut, buf, (uint)buf.Length, out var written, IntPtr.Zero) || written != buf.Length)
            throw new IOException(L.T($"Error al escribir al bootloader (error Win32 {Marshal.GetLastWin32Error()}).", $"Error writing to the bootloader (Win32 error {Marshal.GetLastWin32Error()})."));
    }

    public byte[]? ReadWithTimeout(int maxLength, int timeoutMs)
    {
        uint t = (uint)timeoutMs;
        Native.WinUsb_SetPipePolicy(_winusb, PipeIn, 0x03, 4, ref t);
        try
        {
            var buf = new byte[maxLength];
            if (Native.WinUsb_ReadPipe(_winusb, PipeIn, buf, (uint)buf.Length, out var read, IntPtr.Zero))
                return buf.AsSpan(0, (int)read).ToArray();
            int err = Marshal.GetLastWin32Error();
            if (err == 121 /* ERROR_SEM_TIMEOUT */) return null;
            throw new IOException(L.T($"Error al leer del bootloader (error Win32 {err}).", $"Error reading from the bootloader (Win32 error {err})."));
        }
        finally
        {
            uint normal = _timeoutMs;
            Native.WinUsb_SetPipePolicy(_winusb, PipeIn, 0x03, 4, ref normal);
        }
    }

    public void Drain()
    {
        for (int i = 0; i < 16 && ReadWithTimeout(1024, 150) is not null; i++) { }
    }

    public byte[] Read(int maxLength)
    {
        var buf = new byte[maxLength];
        if (!Native.WinUsb_ReadPipe(_winusb, PipeIn, buf, (uint)buf.Length, out var read, IntPtr.Zero))
            throw new IOException(L.T($"Error al leer del bootloader (error Win32 {Marshal.GetLastWin32Error()}).", $"Error reading from the bootloader (Win32 error {Marshal.GetLastWin32Error()})."));
        return buf.AsSpan(0, (int)read).ToArray();
    }

    public void ResetPipes()
    {
        Native.WinUsb_AbortPipe(_winusb, PipeOut);
        Native.WinUsb_AbortPipe(_winusb, PipeIn);
        Native.WinUsb_ResetPipe(_winusb, PipeOut);
        Native.WinUsb_ResetPipe(_winusb, PipeIn);
    }

    public void Dispose()
    {
        Native.WinUsb_Free(_winusb);
        _file.Dispose();
    }

    private static List<string> FindInterfacePaths()
    {
        var paths = new List<string>();
        var guid = InterfaceGuid;
        var set = Native.SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, 0x12 /* PRESENT | DEVICEINTERFACE */);
        if (set == new IntPtr(-1)) return paths;
        try
        {
            for (int i = 0; ; i++)
            {
                var data = new Native.SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<Native.SP_DEVICE_INTERFACE_DATA>() };
                if (!Native.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data)) break;
                Native.SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out int required, IntPtr.Zero);
                if (required < 8) continue;
                var buf = Marshal.AllocHGlobal(required);
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (Native.SetupDiGetDeviceInterfaceDetail(set, ref data, buf, required, out _, IntPtr.Zero) &&
                        Marshal.PtrToStringUni(buf + 4) is { } p)
                        paths.Add(p);
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { Native.SetupDiDestroyDeviceInfoList(set); }
        return paths;
    }

    /// <summary>Counts USB device nodes with the bootloader's hardware id and returns the first one's driver service.</summary>
    private static (int Count, string? Service) FindDevNodes()
    {
        int count = 0;
        string? service = null;
        var set = Native.SetupDiGetClassDevs(IntPtr.Zero, "USB", IntPtr.Zero, 0x06 /* PRESENT | ALLCLASSES */);
        if (set == new IntPtr(-1)) return (0, null);
        try
        {
            var target = $"USB\\VID_{VendorId:X4}&PID_{ProductId:X4}";
            for (int i = 0; ; i++)
            {
                var info = new Native.SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<Native.SP_DEVINFO_DATA>() };
                if (!Native.SetupDiEnumDeviceInfo(set, i, ref info)) break;
                var ids = GetProperty(set, ref info, 1 /* SPDRP_HARDWAREID */);
                if (ids is null || !ids.Split('\0').Any(id => id.StartsWith(target, StringComparison.OrdinalIgnoreCase))) continue;
                // Composite parents and their interfaces share the id prefix; count only whole devices (no "&MI_").
                if (ids.Split('\0').Where(id => id.Length > 0).All(id => id.Contains("&MI_", StringComparison.OrdinalIgnoreCase))) continue;
                count++;
                service ??= GetProperty(set, ref info, 4 /* SPDRP_SERVICE */)?.TrimEnd('\0');
            }
            return (count, service);
        }
        finally { Native.SetupDiDestroyDeviceInfoList(set); }
    }

    private static string? GetProperty(IntPtr set, ref Native.SP_DEVINFO_DATA info, int prop)
    {
        var buf = new byte[2048];
        if (!Native.SetupDiGetDeviceRegistryProperty(set, ref info, prop, out _, buf, buf.Length, out int size)) return null;
        return System.Text.Encoding.Unicode.GetString(buf, 0, Math.Max(0, size - 2));
    }

    private static class Native
    {
        [DllImport("setupapi.dll", SetLastError = true)] public static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, int f);
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern IntPtr SetupDiGetClassDevs(IntPtr g, string e, IntPtr w, int f);
        [DllImport("setupapi.dll", SetLastError = true)] public static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref SP_DEVICE_INTERFACE_DATA data);
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, int size, out int req, IntPtr info);
        [DllImport("setupapi.dll", SetLastError = true)] public static extern bool SetupDiEnumDeviceInfo(IntPtr s, int i, ref SP_DEVINFO_DATA d);
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern bool SetupDiGetDeviceRegistryProperty(IntPtr s, ref SP_DEVINFO_DATA d, int p, out int type, byte[] buf, int size, out int req);
        [DllImport("setupapi.dll")] public static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);

        [DllImport("winusb.dll", SetLastError = true)] public static extern bool WinUsb_Initialize(SafeFileHandle h, out IntPtr i);
        [DllImport("winusb.dll", SetLastError = true)] public static extern bool WinUsb_Free(IntPtr i);
        [DllImport("winusb.dll", SetLastError = true)] public static extern bool WinUsb_WritePipe(IntPtr i, byte pipe, byte[] buf, uint len, out uint done, IntPtr ov);
        [DllImport("winusb.dll", SetLastError = true)] public static extern bool WinUsb_ReadPipe(IntPtr i, byte pipe, byte[] buf, uint len, out uint done, IntPtr ov);
        [DllImport("winusb.dll", SetLastError = true)] public static extern bool WinUsb_SetPipePolicy(IntPtr i, byte pipe, uint type, uint len, ref uint value);
        [DllImport("winusb.dll", SetLastError = true)] public static extern bool WinUsb_FlushPipe(IntPtr i, byte pipe);
        [DllImport("winusb.dll", SetLastError = true)] public static extern bool WinUsb_QueryPipe(IntPtr i, byte alt, byte index, out WINUSB_PIPE_INFORMATION info);

        [StructLayout(LayoutKind.Sequential)]
        public struct WINUSB_PIPE_INFORMATION { public int PipeType; public byte PipeId; public ushort MaximumPacketSize; public byte Interval; }
        [DllImport("winusb.dll", SetLastError = true)] public static extern bool WinUsb_ResetPipe(IntPtr i, byte pipe);
        [DllImport("winusb.dll", SetLastError = true)] public static extern bool WinUsb_AbortPipe(IntPtr i, byte pipe);
        [DllImport("winusb.dll", SetLastError = true)] public static extern bool WinUsb_GetDescriptor(IntPtr i, byte type, byte index, ushort lang, byte[] buf, uint len, out uint done);

        [StructLayout(LayoutKind.Sequential)]
        public struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid g; public int Flags; public IntPtr Reserved; }

        [StructLayout(LayoutKind.Sequential)]
        public struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public int DevInst; public IntPtr Reserved; }
    }
}
