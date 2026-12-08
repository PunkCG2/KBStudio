using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace H83Studio.Core.Hid;

/// <summary>Fixed-size report exchange (whole report including the report id byte). Mockable for tests.</summary>
public interface IReportChannel : IDisposable
{
    void Write(byte[] report);
    byte[] Read();
}

/// <summary>Overlapped HID handle that writes and reads whole reports of a fixed size, with timeouts.</summary>
public sealed class HidReportChannel : IReportChannel
{
    private readonly FileStream _stream;
    private readonly int _size;
    private readonly int _timeoutMs;

    private HidReportChannel(FileStream stream, int size, int timeoutMs)
    {
        _stream = stream;
        _size = size;
        _timeoutMs = timeoutMs;
    }

    public static HidReportChannel Open(string path, int reportSize, int timeoutMs = 1000)
    {
        var h = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000 /* OVERLAPPED */, IntPtr.Zero);
        if (h.IsInvalid) throw new IOException(L.T($"No se pudo abrir el dispositivo HID (error Win32 {Marshal.GetLastWin32Error()}).", $"Could not open the HID device (Win32 error {Marshal.GetLastWin32Error()})."));
        return new HidReportChannel(new FileStream(h, FileAccess.ReadWrite, 1, isAsync: true), reportSize, timeoutMs);
    }

    public void Write(byte[] report)
    {
        if (report.Length != _size) throw new ArgumentException(L.T($"El informe debe medir {_size} bytes.", $"The report must be {_size} bytes long."));
        if (!_stream.WriteAsync(report, 0, report.Length).Wait(_timeoutMs)) throw new TimeoutException(L.T("Escritura HID sin respuesta.", "HID write got no response."));
    }

    public byte[] Read()
    {
        var buf = new byte[_size];
        if (!_stream.ReadAsync(buf, 0, buf.Length).Wait(_timeoutMs)) throw new TimeoutException(L.T("Lectura HID sin respuesta.", "HID read got no response."));
        return buf;
    }

    public void Dispose() => _stream.Dispose();

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
}
