using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using H83Studio.Core.Diagnostics;

namespace H83Studio.Core.Hid;

/// <summary>
/// Windows raw HID transport for the VIA interface (usage page 0xFF60, usage 0x61).
/// Uses overlapped I/O so reads can time out instead of blocking forever.
/// </summary>
public sealed class RawHidDevice : IDisposable
{
    public const ushort ViaUsagePage = 0xFF60;
    public const ushort ViaUsage = 0x61;
    public const int PayloadSize = 32;

    private readonly FileStream _stream;
    private readonly int _outLen;
    private readonly int _inLen;
    private readonly Lock _lock = new();

    public string Path { get; }

    private RawHidDevice(FileStream stream, int outLen, int inLen, string path)
    {
        _stream = stream;
        _outLen = outLen;
        _inLen = inLen;
        Path = path;
    }

    /// <summary>Returns the device path of the matching VIA interface, or null when absent.</summary>
    public static string? Find(ushort vendorId, ushort productId) => Find(vendorId, productId, ViaUsagePage, ViaUsage);

    /// <summary>Returns the path of the HID collection with these IDs and usage page/usage, or null when absent.</summary>
    public static string? Find(ushort vendorId, ushort productId, ushort usagePage, ushort usage)
    {
        foreach (var path in EnumerateHidPaths())
        {
            using var h = Native.CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h.IsInvalid) continue;
            var attr = new Native.HIDD_ATTRIBUTES { Size = Marshal.SizeOf<Native.HIDD_ATTRIBUTES>() };
            if (!Native.HidD_GetAttributes(h, ref attr)) continue;
            if (attr.VendorID != vendorId || attr.ProductID != productId) continue;
            if (!TryGetCaps(h, out var caps)) continue;
            if (caps.UsagePage == usagePage && caps.Usage == usage) return path;
        }
        return null;
    }

    public static RawHidDevice Open(string path)
    {
        var h = Native.CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000 /* OVERLAPPED */, IntPtr.Zero);
        if (h.IsInvalid)
            throw new IOException($"Cannot open HID device (Win32 error {Marshal.GetLastWin32Error()}).");
        if (!TryGetCaps(h, out var caps))
        {
            h.Dispose();
            throw new IOException("Cannot read HID capabilities.");
        }
        if (caps.OutputReportByteLength < PayloadSize + 1 || caps.InputReportByteLength < PayloadSize + 1)
        {
            h.Dispose();
            throw new IOException(L.T($"La interfaz HID tiene informes de {caps.InputReportByteLength} bytes; VIA necesita {PayloadSize + 1}.", $"The HID interface has {caps.InputReportByteLength}-byte reports; VIA needs {PayloadSize + 1}."));
        }
        var fs = new FileStream(h, FileAccess.ReadWrite, 1, isAsync: true);
        return new RawHidDevice(fs, caps.OutputReportByteLength, caps.InputReportByteLength, path);
    }

    /// <summary>Name shown for this device in the diagnostics log and the HID trace.</summary>
    public string TraceName { get; set; } = "VIA";

    /// <summary>Sends a 32-byte command and returns the 32-byte reply. Every VIA command goes through here, so this is where it is traced.</summary>
    public byte[] Transact(ReadOnlySpan<byte> payload, int timeoutMs = 1000)
    {
        if (payload.Length > PayloadSize) throw new ArgumentException("Payload larger than 32 bytes.");
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        int skipped = 0;
        try
        {
            var reply = TransactCore(payload, timeoutMs, ref skipped);
            HidTrace.Via(TraceName, payload, reply, skipped, start, null);
            return reply;
        }
        catch (Exception ex)
        {
            HidTrace.Via(TraceName, payload, null, skipped, start, ex);
            throw;
        }
    }

    private byte[] TransactCore(ReadOnlySpan<byte> payload, int timeoutMs, ref int skipped)
    {
        var output = new byte[_outLen]; // byte 0 = report id 0
        payload.CopyTo(output.AsSpan(1));
        lock (_lock)
        {
            if (!_stream.WriteAsync(output, 0, output.Length).Wait(timeoutMs))
                throw new TimeoutException($"HID write timed out (cmd 0x{payload[0]:X2}).");
            // Windows hands every input report to every open handle: if another tool (VIA web, a second app) talks to
            // the keyboard at the same time, its replies arrive here too. VIA echoes the command byte (or answers 0xFF
            // "unhandled"), so skip reports that are not the answer to this command.
            for (int attempt = 0; attempt < 8; attempt++)
            {
                var input = new byte[_inLen];
                if (!_stream.ReadAsync(input, 0, input.Length).Wait(timeoutMs))
                    throw new TimeoutException($"HID read timed out (cmd 0x{payload[0]:X2}).");
                if (input[1] == payload[0] || input[1] == 0xFF)
                    return input.AsSpan(1, PayloadSize).ToArray();
                skipped++;
            }
            throw new IOException(L.T($"El teclado devolvió respuestas que no corresponden al comando 0x{payload[0]:X2} (¿otra aplicación lo está usando?).", $"The keyboard returned replies that do not match command 0x{payload[0]:X2} (is another application using it?)."));
        }
    }

    public void Dispose() => _stream.Dispose();

    private static bool TryGetCaps(SafeFileHandle h, out Native.HIDP_CAPS caps)
    {
        caps = default;
        if (!Native.HidD_GetPreparsedData(h, out var pp)) return false;
        try { return Native.HidP_GetCaps(pp, out caps) == 0x00110000; /* HIDP_STATUS_SUCCESS */ }
        finally { Native.HidD_FreePreparsedData(pp); }
    }

    private static IEnumerable<string> EnumerateHidPaths()
    {
        Native.HidD_GetHidGuid(out var guid);
        var set = Native.SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, 0x12 /* PRESENT | DEVICEINTERFACE */);
        var paths = new List<string>();
        try
        {
            for (int i = 0; ; i++)
            {
                var data = new Native.SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<Native.SP_DEVICE_INTERFACE_DATA>() };
                if (!Native.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data)) break;
                Native.SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out int required, IntPtr.Zero);
                var buf = Marshal.AllocHGlobal(required);
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (Native.SetupDiGetDeviceInterfaceDetail(set, ref data, buf, required, out _, IntPtr.Zero))
                    {
                        var p = Marshal.PtrToStringUni(buf + 4);
                        if (p is not null) paths.Add(p);
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { Native.SetupDiDestroyDeviceInfoList(set); }
        return paths;
    }

    private static class Native
    {
        [DllImport("hid.dll")] public static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid.dll")] public static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
        [DllImport("hid.dll")] public static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
        [DllImport("hid.dll")] public static extern bool HidD_FreePreparsedData(IntPtr p);
        [DllImport("hid.dll")] public static extern int HidP_GetCaps(IntPtr p, out HIDP_CAPS c);
        [DllImport("setupapi.dll", SetLastError = true)] public static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, int f);
        [DllImport("setupapi.dll", SetLastError = true)] public static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref SP_DEVICE_INTERFACE_DATA data);
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, int size, out int req, IntPtr info);
        [DllImport("setupapi.dll")] public static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);

        [StructLayout(LayoutKind.Sequential)]
        public struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID; public ushort ProductID; public ushort VersionNumber; }

        [StructLayout(LayoutKind.Sequential)]
        public struct HIDP_CAPS
        {
            public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
                NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices,
                NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid g; public int Flags; public IntPtr Reserved; }
    }
}
