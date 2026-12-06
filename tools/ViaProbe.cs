// Minimal read-only VIA raw HID client for Windows (no external deps).
// Opens the interface with usage page 0xFF60 / usage 0x61 for a given VID/PID.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

public class ViaHid : IDisposable
{
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, out HIDP_CAPS c);
    [DllImport("setupapi.dll", SetLastError = true)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, int f);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref SP_DEVICE_INTERFACE_DATA data);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, int size, out int req, IntPtr info);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);

    [StructLayout(LayoutKind.Sequential)] struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID; public ushort ProductID; public ushort VersionNumber; }
    [StructLayout(LayoutKind.Sequential)] public struct HIDP_CAPS {
        public ushort Usage; public ushort UsagePage; public ushort InputReportByteLength; public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort a, b, c, d, e, f, g, h, i, j; }
    [StructLayout(LayoutKind.Sequential)] struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid g; public int Flags; public IntPtr Reserved; }

    FileStream fs;
    public int OutLen, InLen;
    public string Path;

    public static ViaHid Open(ushort vid, ushort pid)
    {
        Guid g; HidD_GetHidGuid(out g);
        IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
        try {
            for (int i = 0; ; i++) {
                var d = new SP_DEVICE_INTERFACE_DATA(); d.cbSize = Marshal.SizeOf(d);
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d)) break;
                int req; SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out req, IntPtr.Zero);
                IntPtr buf = Marshal.AllocHGlobal(req);
                Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                string path = null;
                if (SetupDiGetDeviceInterfaceDetail(set, ref d, buf, req, out req, IntPtr.Zero))
                    path = Marshal.PtrToStringAuto(new IntPtr(buf.ToInt64() + 4));
                Marshal.FreeHGlobal(buf);
                if (path == null) continue;
                var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (h.IsInvalid) continue;
                var at = new HIDD_ATTRIBUTES(); at.Size = Marshal.SizeOf(at);
                HidD_GetAttributes(h, ref at);
                if (at.VendorID != vid || at.ProductID != pid) { h.Dispose(); continue; }
                IntPtr pp; HidD_GetPreparsedData(h, out pp); HIDP_CAPS caps; HidP_GetCaps(pp, out caps); HidD_FreePreparsedData(pp);
                if (caps.UsagePage != 0xFF60 || caps.Usage != 0x61) { h.Dispose(); continue; }
                h.Dispose();
                var hrw = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
                if (hrw.IsInvalid) throw new Exception("cannot open RW: " + Marshal.GetLastWin32Error());
                var v = new ViaHid();
                v.fs = new FileStream(hrw, FileAccess.ReadWrite, 1, true);
                v.OutLen = caps.OutputReportByteLength; v.InLen = caps.InputReportByteLength; v.Path = path;
                return v;
            }
        } finally { SetupDiDestroyDeviceInfoList(set); }
        throw new Exception("VIA raw HID interface not found");
    }

    // Sends 32-byte command (report id 0 prepended), returns 32-byte response.
    public byte[] Cmd(params byte[] payload)
    {
        var o = new byte[OutLen];
        Array.Copy(payload, 0, o, 1, Math.Min(payload.Length, OutLen - 1));
        if (!fs.WriteAsync(o, 0, o.Length).Wait(1000)) throw new TimeoutException("write timeout 0x" + payload[0].ToString("X2"));
        var r = new byte[InLen];
        var t = fs.ReadAsync(r, 0, r.Length);
        if (!t.Wait(1000)) throw new TimeoutException("no response to cmd 0x" + payload[0].ToString("X2"));
        var res = new byte[InLen - 1];
        Array.Copy(r, 1, res, 0, res.Length);
        return res;
    }

    public void Dispose() { if (fs != null) fs.Dispose(); }
}
