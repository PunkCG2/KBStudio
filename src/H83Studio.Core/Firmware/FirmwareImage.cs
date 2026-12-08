using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace H83Studio.Core.Firmware;

public enum Compatibility { Compatible, Warning, Incompatible }

public sealed record FirmwareCheck(bool Ok, bool Critical, string Text);

/// <summary>Result of checking a firmware image against the keyboard.</summary>
public sealed record FirmwareAnalysis(
    int Size,
    string Sha256,
    uint InitialStack,
    uint ResetHandler,
    ushort? UsbVendorId,
    ushort? UsbProductId,
    string? Manufacturer,
    string? Product,
    bool HasRawHid,
    IReadOnlyList<FirmwareCheck> Checks)
{
    public Compatibility Verdict =>
        Checks.Any(c => !c.Ok && c.Critical) ? Compatibility.Incompatible
        : Checks.Any(c => !c.Ok) ? Compatibility.Warning
        : Compatibility.Compatible;

    public string VerdictText => Verdict switch
    {
        Compatibility.Compatible => L.T("Compatible", "Compatible"),
        Compatibility.Warning => L.T("Compatible con advertencias", "Compatible with warnings"),
        _ => L.T("No compatible", "Not compatible"),
    };
}

/// <summary>
/// A firmware image for the H83 Pro (Inland V83P, WB32FQ95: 256 KB flash at 0x08000000).
/// Loads .bin (raw, starting at 0x08000000) or Intel .hex files and checks they fit and target this keyboard.
/// </summary>
public static class FirmwareImage
{
    public const uint FlashBase = 0x0800_0000;
    public const int FlashSize = 256 * 1024;
    public const uint SramBase = 0x2000_0000;
    /// <summary>Generous upper bound for the stack check; the exact SRAM size comes from the chip.</summary>
    public const uint SramSize = 128 * 1024;
    public const ushort KeyboardVid = 0xFFFE, KeyboardPid = 0x001B;

    /// <summary>Reads a .bin or .hex file into a flat image starting at the flash base.</summary>
    public static byte[] Load(string path)
    {
        if (Path.GetExtension(path).Equals(".hex", StringComparison.OrdinalIgnoreCase))
            return ParseIntelHex(File.ReadAllLines(path));
        var data = File.ReadAllBytes(path);
        if (data.Length == 0) throw new InvalidDataException(L.T("El archivo está vacío.", "The file is empty."));
        return data;
    }

    /// <summary>Intel HEX to a flat image based at 0x08000000. Gaps are filled with 0xFF.</summary>
    public static byte[] ParseIntelHex(IEnumerable<string> lines)
    {
        var chunks = new List<(long Addr, byte[] Data)>();
        long upper = 0;
        int lineNo = 0;
        foreach (var raw in lines)
        {
            lineNo++;
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line[0] != ':' || line.Length < 11 || (line.Length - 1) % 2 != 0) throw new InvalidDataException(L.T($"Línea {lineNo}: formato HEX no válido.", $"Line {lineNo}: invalid HEX format."));
            var bytes = Convert.FromHexString(line.AsSpan(1));
            int len = bytes[0];
            if (bytes.Length != len + 5) throw new InvalidDataException(L.T($"Línea {lineNo}: longitud incorrecta.", $"Line {lineNo}: wrong length."));
            byte sum = 0;
            foreach (var b in bytes) sum += b;
            if (sum != 0) throw new InvalidDataException(L.T($"Línea {lineNo}: checksum incorrecto.", $"Line {lineNo}: wrong checksum."));
            ushort offset = (ushort)(bytes[1] << 8 | bytes[2]);
            switch (bytes[3])
            {
                case 0x00: chunks.Add((upper + offset, bytes.AsSpan(4, len).ToArray())); break;
                case 0x01: goto done;
                case 0x02 when len == 2: upper = (long)(bytes[4] << 8 | bytes[5]) << 4; break;
                case 0x04 when len == 2: upper = (long)(bytes[4] << 8 | bytes[5]) << 16; break;
                case 0x02 or 0x04: throw new InvalidDataException(L.T($"Línea {lineNo}: registro de dirección con longitud incorrecta.", $"Line {lineNo}: address record with wrong length."));
                case 0x03 or 0x05: break; // start address records
                default: throw new InvalidDataException(L.T($"Línea {lineNo}: tipo de registro 0x{bytes[3]:X2} no soportado.", $"Line {lineNo}: record type 0x{bytes[3]:X2} not supported."));
            }
        }
    done:
        if (chunks.Count == 0) throw new InvalidDataException(L.T("El archivo HEX no tiene datos.", "The HEX file has no data."));
        long min = chunks.Min(c => c.Addr), max = chunks.Max(c => c.Addr + c.Data.Length);
        if (min < FlashBase || max > FlashBase + FlashSize)
            throw new InvalidDataException(L.T($"Los datos (0x{min:X8}-0x{max - 1:X8}) caen fuera de la memoria del teclado (0x{FlashBase:X8}-0x{FlashBase + FlashSize - 1:X8}).", $"The data (0x{min:X8}-0x{max - 1:X8}) falls outside the keyboard memory (0x{FlashBase:X8}-0x{FlashBase + FlashSize - 1:X8})."));
        var image = new byte[max - FlashBase];
        var written = new bool[image.Length];
        Array.Fill(image, (byte)0xFF);
        foreach (var (addr, data) in chunks)
        {
            int at = (int)(addr - FlashBase);
            for (int i = 0; i < data.Length; i++)
            {
                if (written[at + i]) throw new InvalidDataException(L.T($"El archivo HEX define dos veces la dirección 0x{addr + i:X8}.", $"The HEX file defines address 0x{addr + i:X8} twice."));
                written[at + i] = true;
                image[at + i] = data[i];
            }
        }
        return image;
    }

    /// <summary>Length without trailing erased bytes (0x00 or 0xFF), i.e. the part worth writing.</summary>
    public static int UsedLength(byte[] image)
    {
        int end = image.Length;
        while (end > 0 && image[end - 1] is 0x00 or 0xFF) end--;
        return end;
    }

    /// <summary>SHA256 of images known to be good for this keyboard (the factory firmware read from it).</summary>
    public static readonly IReadOnlyDictionary<string, string> KnownGood = new Dictionary<string, string>
    {
        ["1cce12b4b144fa6a7b64859301af0d8aa0cd2bb815ded7899d0ce9fcabaebda6"] = L.T("firmware de fábrica del H83 Pro (Inland V83P)", "factory firmware of the H83 Pro (Inland V83P)"),
    };

    /// <summary>Cortex-M vector slots that hold handler addresses (1 = reset). 7-10 and 13 are reserved.</summary>
    private static readonly int[] HandlerSlots = [1, 2, 3, 4, 5, 6, 11, 12, 14, 15];

    /// <summary>
    /// Checks an image. Critical (blocks writing): size, stack, reset and exception vectors, and the keyboard's
    /// USB identity (FFFE:001B, "V83P"). Warning only: missing configuration interface (raw HID).
    /// <paramref name="sramSize"/> narrows the stack check to the chip's real RAM when known.
    /// </summary>
    /// <summary>SHA-256 as lowercase hex (the form stored in firmware metadata and the flash journal).</summary>
    public static string Sha256Hex(ReadOnlySpan<byte> data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    public static FirmwareAnalysis Analyze(byte[] image, uint? sramSize = null)
    {
        var checks = new List<FirmwareCheck>();
        string sha = Sha256Hex(image);
        int used = UsedLength(image);
        uint ram = sramSize ?? SramSize;

        uint Vector(int i) => image.Length >= (i + 1) * 4 ? BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(i * 4)) : 0;
        uint sp = Vector(0), reset = Vector(1);

        if (KnownGood.TryGetValue(sha, out var known))
            checks.Add(new(true, false, L.T($"Verificado: es el {known}.", $"Verified: it is the {known}.")));

        checks.Add(new(image.Length <= FlashSize && used > 64, true,
            image.Length > FlashSize ? L.T($"Demasiado grande: {image.Length:N0} bytes, la memoria tiene {FlashSize:N0}.", $"Too large: {image.Length:N0} bytes, the memory holds {FlashSize:N0}.")
            : used <= 64 ? L.T("La imagen está prácticamente vacía.", "The image is practically empty.")
            : L.T($"Cabe en la memoria: {used:N0} bytes de {FlashSize:N0}.", $"Fits in memory: {used:N0} of {FlashSize:N0} bytes.")));

        bool spOk = sp > SramBase && sp <= SramBase + ram && sp % 4 == 0;
        checks.Add(new(spOk, true, spOk ? L.T($"Pila inicial válida (0x{sp:X8}).", $"Valid initial stack (0x{sp:X8}).")
            : L.T($"Pila inicial fuera de la RAM del chip (0x{sp:X8}): no es un firmware para este chip o no empieza en 0x08000000.", $"Initial stack outside the chip RAM (0x{sp:X8}): not firmware for this chip, or it does not start at 0x08000000.")));

        bool InCode(uint v) => (v & 1) == 1 && v >= FlashBase && v < FlashBase + (uint)used;
        bool resetOk = InCode(reset) && !Blank(image, (int)((reset & ~1u) - FlashBase), 8);
        checks.Add(new(resetOk, true, resetOk ? L.T($"Punto de arranque válido (0x{reset:X8}).", $"Valid entry point (0x{reset:X8}).")
            : L.T($"Punto de arranque no válido (0x{reset:X8}).", $"Invalid entry point (0x{reset:X8}).")));

        var badVectors = HandlerSlots.Skip(1).Where(i => Vector(i) != 0 && !InCode(Vector(i))).ToList();
        checks.Add(new(badVectors.Count == 0, true, badVectors.Count == 0
            ? L.T("Tabla de interrupciones coherente.", "Consistent interrupt table.")
            : L.T($"Tabla de interrupciones no válida (entradas {string.Join(", ", badVectors)}): no es un firmware para este chip.", $"Invalid interrupt table (entries {string.Join(", ", badVectors)}): not firmware for this chip.")));

        var (vid, pid) = FindUsbIds(image);
        bool idsOk = vid == KeyboardVid && pid == KeyboardPid;
        checks.Add(new(idsOk, true, vid is null
            ? L.T("No se encontró el identificador USB del teclado (FFFE:001B): no se puede confirmar que sea para este teclado.", "The keyboard USB ID (FFFE:001B) was not found: cannot confirm it is for this keyboard.")
            : idsOk ? L.T($"Identificador USB del teclado ({vid:X4}:{pid:X4}).", $"Keyboard USB ID ({vid:X4}:{pid:X4}).")
                    : L.T($"Identificador USB de otro dispositivo ({vid:X4}:{pid:X4}): no es para este teclado.", $"USB ID of another device ({vid:X4}:{pid:X4}): not for this keyboard.")));

        var manufacturer = FindUsbString(image, "Inland");
        var product = FindUsbString(image, "V83P");
        checks.Add(new(product is not null, true, product is not null
            ? L.T($"Nombre USB: {manufacturer ?? "?"} {product}.", $"USB name: {manufacturer ?? "?"} {product}.")
            : L.T("No contiene el nombre «V83P»: no es para este teclado.", "It does not contain the name \"V83P\": not for this keyboard.")));

        bool rawHid = ContainsRawHidUsagePage(image);
        checks.Add(new(rawHid, false, rawHid
            ? L.T("Incluye la interfaz de configuración (raw HID 0xFF60): KBStudio podrá configurarlo.", "Includes the configuration interface (raw HID 0xFF60): KBStudio will be able to configure it.")
            : L.T("No se encontró la interfaz de configuración (raw HID 0xFF60): KBStudio no podrá configurarlo ni entrar en modo de carga desde la app.", "The configuration interface (raw HID 0xFF60) was not found: KBStudio will not be able to configure it or enter bootloader mode from the app.")));

        return new FirmwareAnalysis(image.Length, sha, sp, reset, vid, pid, manufacturer, product, rawHid, checks);
    }

    /// <summary>True when an image identifies itself as this keyboard's firmware.</summary>
    public static bool IsThisKeyboard(FirmwareAnalysis a) => a.UsbVendorId == KeyboardVid && a.UsbProductId == KeyboardPid && a.Product is not null;

    private static bool Blank(byte[] d, int offset, int length)
    {
        if (offset < 0 || offset + length > d.Length) return true;
        var s = d.AsSpan(offset, length);
        return !s.ContainsAnyExcept((byte)0x00) || !s.ContainsAnyExcept((byte)0xFF);
    }

    /// <summary>Looks for a USB device descriptor (bLength 18, type 1) and returns its VID/PID.</summary>
    private static (ushort? Vid, ushort? Pid) FindUsbIds(byte[] d)
    {
        (ushort?, ushort?) fallback = (null, null);
        for (int i = 0; i + 18 <= d.Length; i++)
        {
            if (d[i] != 0x12 || d[i + 1] != 0x01) continue;
            ushort bcdUsb = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(i + 2));
            if (bcdUsb is not (0x0110 or 0x0200 or 0x0210)) continue;
            if (d[i + 7] is not (8 or 16 or 32 or 64)) continue; // bMaxPacketSize0
            var ids = (BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(i + 8)), BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(i + 10)));
            if (ids.Item1 == KeyboardVid && ids.Item2 == KeyboardPid) return ids;
            if (fallback.Item1 is null) fallback = ids;
        }
        // QMK may build the descriptor at run time; fall back to the raw VID/PID pair.
        if (fallback.Item1 is null)
            for (int i = 0; i + 4 <= d.Length; i += 2)
                if (BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(i)) == KeyboardVid && BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(i + 2)) == KeyboardPid)
                    return (KeyboardVid, KeyboardPid);
        return fallback;
    }

    /// <summary>Finds a UTF-16LE string that starts with <paramref name="prefix"/> and returns it whole.</summary>
    private static string? FindUsbString(byte[] d, string prefix)
    {
        var needle = Encoding.Unicode.GetBytes(prefix);
        int i = d.AsSpan().IndexOf(needle);
        if (i < 0) return null;
        var sb = new StringBuilder();
        for (int p = i; p + 1 < d.Length && sb.Length < 64; p += 2)
        {
            char c = (char)(d[p] | d[p + 1] << 8);
            if (c < 0x20 || c > 0x7E) break;
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>HID report descriptor item "Usage Page (0xFF60)" = 06 60 FF.</summary>
    private static bool ContainsRawHidUsagePage(byte[] d) => d.AsSpan().IndexOf((ReadOnlySpan<byte>)[0x06, 0x60, 0xFF]) >= 0;

    public static string FormatSize(long bytes) =>
        bytes >= 1024 ? (bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB" : bytes + " B";
}
