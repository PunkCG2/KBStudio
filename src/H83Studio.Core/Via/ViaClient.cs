using H83Studio.Core.Hid;

namespace H83Studio.Core.Via;

/// <summary>VIA protocol v12 commands (QMK raw HID).</summary>
public enum ViaCommand : byte
{
    GetProtocolVersion = 0x01,
    GetKeyboardValue = 0x02,
    SetKeyboardValue = 0x03,
    DynamicKeymapGetKeycode = 0x04,
    DynamicKeymapSetKeycode = 0x05,
    CustomSetValue = 0x07,
    CustomGetValue = 0x08,
    CustomSave = 0x09,
    MacroGetCount = 0x0C,
    MacroGetBufferSize = 0x0D,
    MacroGetBuffer = 0x0E,
    MacroSetBuffer = 0x0F,
    GetLayerCount = 0x11,
    DynamicKeymapGetBuffer = 0x12,
    DynamicKeymapSetBuffer = 0x13,
    DynamicKeymapGetEncoder = 0x14,
    DynamicKeymapSetEncoder = 0x15,
    // 0x0A is EEPROM reset (wipes the configuration) and must never be sent by mistake; 0x0B restarts into the bootloader.
    BootloaderJump = 0x0B,
    Unhandled = 0xFF,
}

public enum KeyboardValueId : byte
{
    Uptime = 0x01,
    LayoutOptions = 0x02,
    SwitchMatrixState = 0x03,
    FirmwareVersion = 0x04,
}

/// <summary>Custom value channels used by VIA lighting menus.</summary>
public static class ViaChannel
{
    public const byte RgbMatrix = 3;
    public const byte Brightness = 1;
    public const byte Effect = 2;
    public const byte EffectSpeed = 3;
    public const byte Color = 4;
}

public sealed class ViaException(string message) : Exception(message);

/// <summary>High level VIA client over a raw HID transport.</summary>
public sealed class ViaClient(RawHidDevice device) : IDisposable
{
    private const int ChunkSize = 28; // 32 - 4 header bytes

    public RawHidDevice Device { get; } = device;

    private byte[] Send(params byte[] payload)
    {
        var reply = Device.Transact(payload);
        if (reply[0] == (byte)ViaCommand.Unhandled)
            throw new ViaException($"Firmware does not handle command 0x{payload[0]:X2}.");
        return reply;
    }

    public int GetProtocolVersion()
    {
        var r = Send((byte)ViaCommand.GetProtocolVersion);
        return (r[1] << 8) | r[2];
    }

    public int GetLayerCount() => Send((byte)ViaCommand.GetLayerCount)[1];

    public uint GetUptimeMs()
    {
        var r = Send((byte)ViaCommand.GetKeyboardValue, (byte)KeyboardValueId.Uptime);
        return (uint)((r[2] << 24) | (r[3] << 16) | (r[4] << 8) | r[5]);
    }

    /// <summary>Returns pressed state per [row, col]. Supports up to 16 columns (2 bytes per row).</summary>
    /// <summary>
    /// Reads the live switch matrix. Protocol 12+ takes a starting-row argument and echoes it,
    /// so data begins at byte 3; older protocols have no argument and data begins at byte 2.
    /// Each row is big-endian: the last byte of a row holds columns 0-7 (same as VIA).
    /// </summary>
    public bool[,] GetSwitchMatrixState(int rows, int cols, int protocolVersion)
    {
        if (cols > 32) throw new NotSupportedException("Only up to 32 columns supported.");
        int bytesPerRow = (cols + 7) / 8;
        int rowsPerQuery = ChunkSize / bytesPerRow;
        var flat = new List<byte>(rows * bytesPerRow);
        for (int row = 0; row < rows; row += rowsPerQuery)
        {
            int count = Math.Min(rows * bytesPerRow - flat.Count, rowsPerQuery * bytesPerRow);
            byte[] r;
            int start;
            if (protocolVersion >= 12)
            {
                r = Send((byte)ViaCommand.GetKeyboardValue, (byte)KeyboardValueId.SwitchMatrixState, (byte)row);
                start = 3;
            }
            else
            {
                if (row > 0) break; // old protocol: single query only
                r = Send((byte)ViaCommand.GetKeyboardValue, (byte)KeyboardValueId.SwitchMatrixState);
                start = 2;
                count = Math.Min(count, r.Length - start);
            }
            flat.AddRange(r.AsSpan(start, count).ToArray());
        }

        var state = new bool[rows, cols];
        for (int row = 0; row < rows && (row + 1) * bytesPerRow <= flat.Count; row++)
        {
            uint bits = 0;
            for (int b = 0; b < bytesPerRow; b++) bits = (bits << 8) | flat[row * bytesPerRow + b];
            for (int col = 0; col < cols; col++) state[row, col] = ((bits >> col) & 1) != 0;
        }
        return state;
    }

    public ushort GetKeycode(int layer, int row, int col)
    {
        var r = Send((byte)ViaCommand.DynamicKeymapGetKeycode, (byte)layer, (byte)row, (byte)col);
        return (ushort)((r[4] << 8) | r[5]);
    }

    public void SetKeycode(int layer, int row, int col, ushort keycode) =>
        Send((byte)ViaCommand.DynamicKeymapSetKeycode, (byte)layer, (byte)row, (byte)col,
            (byte)(keycode >> 8), (byte)(keycode & 0xFF));

    /// <summary>Reads the whole dynamic keymap as [layer, row, col].</summary>
    public ushort[,,] ReadKeymap(int layers, int rows, int cols)
    {
        var bytes = ReadBuffer(ViaCommand.DynamicKeymapGetBuffer, layers * rows * cols * 2);
        var map = new ushort[layers, rows, cols];
        int i = 0;
        for (int l = 0; l < layers; l++)
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++, i += 2)
                    map[l, r, c] = (ushort)((bytes[i] << 8) | bytes[i + 1]);
        return map;
    }

    public void WriteKeymap(ushort[,,] map)
    {
        int layers = map.GetLength(0), rows = map.GetLength(1), cols = map.GetLength(2);
        var bytes = new byte[layers * rows * cols * 2];
        int i = 0;
        for (int l = 0; l < layers; l++)
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++, i += 2)
                {
                    bytes[i] = (byte)(map[l, r, c] >> 8);
                    bytes[i + 1] = (byte)(map[l, r, c] & 0xFF);
                }
        WriteBuffer(ViaCommand.DynamicKeymapSetBuffer, bytes);
    }

    public ushort GetEncoder(int layer, int encoder, bool clockwise)
    {
        var r = Send((byte)ViaCommand.DynamicKeymapGetEncoder, (byte)layer, (byte)encoder, (byte)(clockwise ? 1 : 0));
        return (ushort)((r[4] << 8) | r[5]);
    }

    public void SetEncoder(int layer, int encoder, bool clockwise, ushort keycode) =>
        Send((byte)ViaCommand.DynamicKeymapSetEncoder, (byte)layer, (byte)encoder, (byte)(clockwise ? 1 : 0),
            (byte)(keycode >> 8), (byte)(keycode & 0xFF));

    public byte[] GetCustomValue(byte channel, byte valueId, int length)
    {
        var r = Send((byte)ViaCommand.CustomGetValue, channel, valueId);
        return r.AsSpan(3, length).ToArray();
    }

    public void SetCustomValue(byte channel, byte valueId, params byte[] data)
    {
        var payload = new byte[3 + data.Length];
        payload[0] = (byte)ViaCommand.CustomSetValue;
        payload[1] = channel;
        payload[2] = valueId;
        data.CopyTo(payload, 3);
        Send(payload);
    }

    public void SaveCustom(byte channel) => Send((byte)ViaCommand.CustomSave, channel);

    /// <summary>Raw custom-channel request: returns the reply data (after command, channel, value id), or null if unhandled.</summary>
    public byte[]? TryCustom(ViaCommand command, byte channel, byte valueId, params byte[] data)
    {
        var payload = new byte[3 + data.Length];
        payload[0] = (byte)command; payload[1] = channel; payload[2] = valueId;
        data.CopyTo(payload, 3);
        var reply = Device.Transact(payload);
        return reply[0] == (byte)ViaCommand.Unhandled ? null : reply.AsSpan(3).ToArray();
    }

    /// <summary>
    /// VIA "bootloader jump" (0x0B). The keyboard restarts into its bootloader and drops off USB,
    /// so no reply is expected. Returns false when the firmware answers that it does not support it.
    /// </summary>
    public bool JumpToBootloader()
    {
        try
        {
            var r = Device.Transact([(byte)ViaCommand.BootloaderJump], 800);
            return r[0] != 0xFF;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or AggregateException) { return true; }
    }

    public int GetMacroCount() => Send((byte)ViaCommand.MacroGetCount)[1];

    public int GetMacroBufferSize()
    {
        var r = Send((byte)ViaCommand.MacroGetBufferSize);
        return (r[1] << 8) | r[2];
    }

    public byte[] ReadMacroBuffer() => ReadBuffer(ViaCommand.MacroGetBuffer, GetMacroBufferSize());

    /// <summary>Reads only the first <paramref name="size"/> bytes (the usable macro area, e.g. without per-key data).</summary>
    public byte[] ReadMacroBuffer(int size) => ReadBuffer(ViaCommand.MacroGetBuffer, size);

    /// <summary>
    /// Writes the macro buffer, zero-padded up to <paramref name="usableSize"/> (default: the whole buffer).
    /// Bytes after usableSize are left untouched (the factory add-on keeps per-key colours there).
    /// </summary>
    public void WriteMacroBuffer(byte[] data, int? usableSize = null)
    {
        int size = Math.Min(usableSize ?? int.MaxValue, GetMacroBufferSize());
        if (data.Length > size)
            throw new ViaException($"Macros need {data.Length} bytes but the keyboard only has {size}.");
        // Pad with zeros so stale bytes after the last macro are cleared.
        var padded = new byte[size];
        data.CopyTo(padded, 0);
        WriteBuffer(ViaCommand.MacroSetBuffer, padded);
    }

    private byte[] ReadBuffer(ViaCommand cmd, int total)
    {
        var result = new byte[total];
        for (int offset = 0; offset < total; offset += ChunkSize)
        {
            int size = Math.Min(ChunkSize, total - offset);
            var r = Send((byte)cmd, (byte)(offset >> 8), (byte)(offset & 0xFF), (byte)size);
            if (r[1] != (byte)(offset >> 8) || r[2] != (byte)(offset & 0xFF) || r[3] != size)
                throw new ViaException(L.T($"Respuesta inesperada al leer el búfer (offset {offset}).", $"Unexpected reply while reading the buffer (offset {offset})."));
            Array.Copy(r, 4, result, offset, size);
        }
        return result;
    }

    private void WriteBuffer(ViaCommand cmd, byte[] data)
    {
        for (int offset = 0; offset < data.Length; offset += ChunkSize)
        {
            int size = Math.Min(ChunkSize, data.Length - offset);
            var payload = new byte[4 + size];
            payload[0] = (byte)cmd;
            payload[1] = (byte)(offset >> 8);
            payload[2] = (byte)(offset & 0xFF);
            payload[3] = (byte)size;
            Array.Copy(data, offset, payload, 4, size);
            Send(payload);
        }
    }

    public void Dispose() => Device.Dispose();
}
