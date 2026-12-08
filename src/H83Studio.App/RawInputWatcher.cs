using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace H83Studio.App;

/// <summary>
/// Listens with Windows Raw Input to what one USB keyboard sends (its keys and its Consumer/media keys) while the
/// window is in front. Used by the AK992 key tester, as that keyboard has no command to read its pressed keys.
/// Raw Input only adds a copy of the input: typing elsewhere works as usual.
/// </summary>
public sealed class RawInputWatcher : IDisposable
{
    private const int WmInput = 0x00FF;
    private const uint RidInput = 0x10000003, RidiDeviceName = 0x20000007;
    private const uint RimTypeKeyboard = 1, RimTypeHid = 2;
    private const uint RidevRemove = 0x00000001;
    private const ushort RiKeyBreak = 0x01, RiKeyE0 = 0x02, RiKeyE1 = 0x04;

    private readonly HwndSource _source;
    private readonly string _deviceId;
    private readonly Dictionary<IntPtr, bool> _matches = [];
    private bool _registered;

    /// <summary>A key: (scan code, E0 prefix, pressed).</summary>
    public event Action<ushort, bool, bool>? Key;
    /// <summary>A Consumer report: the usage now held (0 = released).</summary>
    public event Action<ushort>? Consumer;

    /// <param name="deviceId">Text the device path must contain, e.g. "VID_320F&amp;PID_50C2".</param>
    public RawInputWatcher(HwndSource source, string deviceId)
    {
        _source = source;
        _deviceId = deviceId;
        _source.AddHook(Hook);
    }

    public bool Enabled
    {
        get => _registered;
        set
        {
            if (value == _registered) return;
            var hwnd = value ? _source.Handle : IntPtr.Zero;
            // Flags 0: delivered only while the window is in front. (Print Screen cannot be tested when Windows 11
            // hands it to the Snipping Tool, which takes the focus; listening in the background did not help.)
            uint flags = value ? 0 : RidevRemove;
            var devices = new[]
            {
                new RawInputDevice { UsagePage = 0x01, Usage = 0x06, Flags = flags, Target = hwnd }, // keyboard
                new RawInputDevice { UsagePage = 0x0C, Usage = 0x01, Flags = flags, Target = hwnd }, // consumer control
            };
            if (!RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<RawInputDevice>()))
                throw new InvalidOperationException($"RegisterRawInputDevices: Win32 {Marshal.GetLastWin32Error()}");
            _registered = value;
        }
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmInput || !_registered) return IntPtr.Zero;
        uint size = 0, header = (uint)(8 + 2 * IntPtr.Size);
        GetRawInputData(lParam, RidInput, IntPtr.Zero, ref size, header);
        if (size == 0 || size > 4096) return IntPtr.Zero;
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetRawInputData(lParam, RidInput, buffer, ref size, header) != size) return IntPtr.Zero;
            uint type = (uint)Marshal.ReadInt32(buffer, 0);
            var device = Marshal.ReadIntPtr(buffer, 8);
            if (!IsTarget(device)) return IntPtr.Zero;
            int data = (int)header;
            if (type == RimTypeKeyboard)
            {
                ushort make = (ushort)Marshal.ReadInt16(buffer, data);
                ushort flags = (ushort)Marshal.ReadInt16(buffer, data + 2);
                if ((flags & RiKeyE1) == 0) // Pause (E1 prefix) is not on the keyboards this serves
                    Key?.Invoke(make, (flags & RiKeyE0) != 0, (flags & RiKeyBreak) == 0);
            }
            else if (type == RimTypeHid)
            {
                int reportSize = Marshal.ReadInt32(buffer, data), count = Marshal.ReadInt32(buffer, data + 4);
                if (count < 1 || reportSize < 3) return IntPtr.Zero;
                // Consumer report: report ID, then the 16-bit usage held (0 = none).
                int report = data + 8 + (count - 1) * reportSize;
                Consumer?.Invoke((ushort)(Marshal.ReadByte(buffer, report + 1) | Marshal.ReadByte(buffer, report + 2) << 8));
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
        return IntPtr.Zero;
    }

    private bool IsTarget(IntPtr device)
    {
        if (_matches.TryGetValue(device, out var known)) return known;
        uint chars = 0;
        GetRawInputDeviceInfo(device, RidiDeviceName, null, ref chars);
        var name = new char[chars + 1];
        bool match = chars > 0 && GetRawInputDeviceInfo(device, RidiDeviceName, name, ref chars) > 0 &&
                     new string(name).Contains(_deviceId, StringComparison.OrdinalIgnoreCase);
        _matches[device] = match;
        return match;
    }

    public void Dispose()
    {
        try { Enabled = false; } catch (InvalidOperationException) { }
        _source.RemoveHook(Hook);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage;
        public ushort Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(RawInputDevice[] devices, uint count, uint size);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr rawInput, uint command, IntPtr data, ref uint size, uint headerSize);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, char[]? data, ref uint size);
}
