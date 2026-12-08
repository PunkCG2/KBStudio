using System.Buffers.Binary;

namespace H83Studio.Core.Firmware;

/// <summary>
/// A bootloader error. <see cref="Status"/> holds the chip's status code when the chip answered with an error,
/// and is null for transport or format problems (short reply, wrong echo, wrong length).
/// </summary>
public class BootloaderException(string message, byte? status = null) : Exception(message)
{
    public byte? Status { get; } = status;
}

/// <summary>
/// Thrown when a write stopped after the flash was already changed. The keyboard will not boot until a
/// complete write succeeds; while it stays powered the bootloader keeps running, so the write can be retried.
/// </summary>
public sealed class FlashIncompleteException(string message, Exception inner) : BootloaderException(message)
{
    public Exception Inner { get; } = inner;
}

/// <summary>Chip information reported by the WB32 ROM bootloader.</summary>
public sealed record ChipInfo(byte BootloaderVersion, uint ChipId, uint FlashSize, uint SramSize)
{
    /// <summary>WB32FQ95 family check used by WestberryTech's own tool.</summary>
    public bool IsWb32Fq95 => (ChipId & 0x3FFF) == 0x2980;
    public string BootloaderVersionText => $"{BootloaderVersion >> 4}.{BootloaderVersion & 0x0F}";
}

public readonly record struct FlashProgress(string Stage, long Done, long Total);

/// <summary>One page to write: index from the start of flash and its 256 bytes.</summary>
public sealed record PageWrite(int Index, byte[] Data);

/// <summary>
/// WestberryTech WB32 ROM bootloader protocol ("WB32 自举程序中使用的 USB 协议" V1.0; port of wb32-dfu-updater, Apache-2.0).
/// Every reply is [command echo, status, data...]. Flash starts at 0x08000000 and is written in 256-byte pages.
/// Never touches read protection, option bytes or chip erase.
/// </summary>
public sealed class Wb32Bootloader(IDfuTransport transport) : IDisposable
{
    public const uint FlashBase = 0x0800_0000;
    public const int PageSize = 256;
    public const int Attempts = 3;
    private const int ReplySize = 1024;

    private const byte CmdGetInfo = 0x01, CmdErase = 0x5E, CmdWritePage = 0x6A, CmdRead = 0x72, CmdReset = 0x83;
    public const byte StatusSuccess = 0x00, StatusArgError = 0x01, StatusForbidden = 0x0D, StatusEraseFail = 0x11,
        StatusWriteFail = 0x12, StatusReadProtect = 0x1A, StatusInvalid = 0xFF;

    /// <summary>Raised before each retry with a short description (for the log).</summary>
    public event Action<string>? Retrying;

    /// <summary>Sends a command and checks the reply: same command echo, status OK, exact length when known.</summary>
    private byte[] Command(ReadOnlySpan<byte> cmd, int? exactLength)
    {
        transport.Write(cmd);
        if (cmd.Length % transport.MaxPacketSize0 == 0) transport.Write([]);
        var reply = transport.Read(ReplySize);
        if (reply.Length < 2) throw new BootloaderException(L.T($"Respuesta demasiado corta del bootloader (comando 0x{cmd[0]:X2}).", $"Bootloader reply too short (command 0x{cmd[0]:X2})."));
        if (reply[0] != cmd[0]) throw new BootloaderException(L.T($"Respuesta desincronizada: se esperaba 0x{cmd[0]:X2} y llegó 0x{reply[0]:X2}.", $"Reply out of sync: expected 0x{cmd[0]:X2} but got 0x{reply[0]:X2}."));
        if (reply[1] != StatusSuccess) throw new BootloaderException(StatusText(cmd[0], reply[1]), reply[1]);
        if (exactLength is int n && reply.Length != n)
            throw new BootloaderException(L.T($"Longitud de respuesta inesperada ({reply.Length} en vez de {n}, comando 0x{cmd[0]:X2}).", $"Unexpected reply length ({reply.Length} instead of {n}, command 0x{cmd[0]:X2})."));
        return reply;
    }

    private static string StatusText(byte cmd, byte status) => status switch
    {
        StatusReadProtect => L.T("El chip tiene protección de lectura.", "The chip has read protection."),
        StatusForbidden => L.T("El bootloader no permite acceder a esa zona de memoria.", "The bootloader does not allow access to that memory area."),
        StatusArgError => L.T($"El bootloader rechazó los parámetros (comando 0x{cmd:X2}).", $"The bootloader rejected the parameters (command 0x{cmd:X2})."),
        StatusEraseFail => L.T("Falló el borrado de una página de la memoria.", "Erasing a memory page failed."),
        StatusWriteFail => L.T("Falló la escritura de una página de la memoria.", "Writing a memory page failed."),
        StatusInvalid => L.T($"Comando no válido para el bootloader (0x{cmd:X2}).", $"Invalid command for the bootloader (0x{cmd:X2})."),
        _ => L.T($"Error 0x{status:X2} del bootloader (comando 0x{cmd:X2}).", $"Bootloader error 0x{status:X2} (command 0x{cmd:X2})."),
    };

    /// <summary>Errors that repeating cannot fix.</summary>
    private static bool IsPermanent(Exception ex) =>
        ex is BootloaderException { Status: StatusReadProtect or StatusForbidden or StatusInvalid or StatusArgError };

    /// <summary>
    /// Brings host and chip back in step: drains every queued reply, sends one GET_INFO and reads until its own reply
    /// arrives, then drains again. Endpoint resets (CLEAR_FEATURE) are used only if a plain drain did not work.
    /// Throws if the chip cannot be brought back in step.
    /// </summary>
    public void Synchronize()
    {
        for (int round = 0; round < 3; round++)
        {
            try
            {
                if (round > 0) transport.ResetPipes();
                transport.Drain();
                transport.Write([CmdGetInfo, 0x00]);
                var r = transport.ReadWithTimeout(ReplySize, 1500);
                for (int extra = 0; r is not null && !(r.Length >= 2 && r[0] == CmdGetInfo) && extra < 8; extra++)
                    r = transport.ReadWithTimeout(ReplySize, 300); // late replies to earlier commands
                if (r is not null && r.Length >= 2 && r[0] == CmdGetInfo && r[1] == StatusSuccess)
                {
                    transport.Drain(); // in case the matched reply was itself a late one
                    return;
                }
            }
            catch (IOException) { }
        }
        throw new BootloaderException(L.T("No se pudo volver a sincronizar con el bootloader.", "Could not resynchronize with the bootloader."));
    }

    /// <summary>Runs an idempotent step up to <see cref="Attempts"/> times, resynchronising between tries.</summary>
    private T WithRetry<T>(string what, Func<T> step)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { return step(); }
            catch (Exception ex) when (ex is IOException or BootloaderException && !IsPermanent(ex) && attempt < Attempts)
            {
                Retrying?.Invoke(L.T($"{what}: {ex.Message} Reintento {attempt + 1} de {Attempts}…", $"{what}: {ex.Message} Retry {attempt + 1} of {Attempts}…"));
                Thread.Sleep(200 * attempt);
                Synchronize();
            }
        }
    }

    public ChipInfo GetInfo() => WithRetry(L.T("Información del chip", "Chip information"), () =>
    {
        var r = Command([CmdGetInfo, 0x00], exactLength: null);
        if (r.Length < 3 || r[2] < 13 || r.Length < 3 + r[2]) throw new BootloaderException(L.T("Información del chip incompleta.", "Incomplete chip information."));
        var d = r.AsSpan(3);
        return new ChipInfo(d[0], BinaryPrimitives.ReadUInt32LittleEndian(d[1..]),
            BinaryPrimitives.ReadUInt32LittleEndian(d[5..]), BinaryPrimitives.ReadUInt32LittleEndian(d[9..]));
    });

    private byte[] ReadPage(uint address) => WithRetry(L.T($"Lectura 0x{address:X8}", $"Read 0x{address:X8}"), () =>
    {
        CheckRange(address);
        Span<byte> cmd = stackalloc byte[10];
        cmd[0] = CmdRead;
        BinaryPrimitives.WriteUInt32LittleEndian(cmd[4..], address);
        BinaryPrimitives.WriteUInt16LittleEndian(cmd[8..], PageSize);
        // Always whole pages: a reply of 2 + 256 bytes is never a multiple of the packet size, so no zero-length packet is needed.
        return Command(cmd, exactLength: 2 + PageSize).AsSpan(2, PageSize).ToArray();
    });

    /// <summary>Reads whole pages starting at a page-aligned absolute address.</summary>
    public byte[] Read(uint address, int count, IProgress<FlashProgress>? progress = null, CancellationToken ct = default)
    {
        if ((address - FlashBase) % PageSize != 0) throw new ArgumentException(L.T("La dirección debe estar alineada a página.", "The address must be page-aligned."));
        var result = new byte[count];
        for (int done = 0; done < count; done += PageSize)
        {
            ct.ThrowIfCancellationRequested();
            var page = ReadPage(address + (uint)done);
            page.AsSpan(0, Math.Min(PageSize, count - done)).CopyTo(result.AsSpan(done));
            progress?.Report(new FlashProgress(L.T("Leyendo", "Reading"), Math.Min(done + PageSize, count), count));
        }
        return result;
    }

    /// <summary>Refuses any page address outside main flash (0x08000000 + 256 KB), whatever the caller computed.</summary>
    private static void CheckRange(uint address)
    {
        if (address < FlashBase || address + PageSize > FlashBase + FirmwareImage.FlashSize || (address - FlashBase) % PageSize != 0)
            throw new ArgumentOutOfRangeException(nameof(address), L.T($"Dirección 0x{address:X8} fuera de la memoria del firmware.", $"Address 0x{address:X8} is outside the firmware memory."));
    }

    private void ErasePage(uint address)
    {
        CheckRange(address);
        Span<byte> cmd = stackalloc byte[12];
        cmd[0] = CmdErase; // method 0x00 = page erase; 0xF0 (chip erase) is never used
        BinaryPrimitives.WriteUInt32LittleEndian(cmd[4..], address);
        BinaryPrimitives.WriteUInt32LittleEndian(cmd[8..], 1);
        Command(cmd, exactLength: 2);
    }

    private void ProgramPage(uint address, ReadOnlySpan<byte> page)
    {
        CheckRange(address);
        if (page.Length != PageSize) throw new ArgumentException(L.T("Se escriben siempre páginas completas.", "Only whole pages are written."));
        var cmd = new byte[12 + page.Length];
        cmd[0] = CmdWritePage;
        BinaryPrimitives.WriteUInt32LittleEndian(cmd.AsSpan(4), address);
        BinaryPrimitives.WriteUInt32LittleEndian(cmd.AsSpan(8), (uint)page.Length);
        page.CopyTo(cmd.AsSpan(12));
        Command(cmd, exactLength: 2);
    }

    /// <summary>Erases, programs and reads back one page, retrying the whole sequence on failure.</summary>
    private void WritePage(int index, byte[] data) => WithRetry(L.T($"Página 0x{FlashBase + index * PageSize:X8}", $"Page 0x{FlashBase + index * PageSize:X8}"), () =>
    {
        uint addr = FlashBase + (uint)(index * PageSize);
        ErasePage(addr);
        ProgramPage(addr, data);
        var check = ReadPage(addr);
        if (!check.AsSpan().SequenceEqual(data)) throw new BootloaderException(L.T($"La verificación falló en la dirección 0x{addr:X8}.", $"Verification failed at address 0x{addr:X8}."));
        return true;
    });

    public static bool IsBlank(ReadOnlySpan<byte> page) => !page.ContainsAnyExcept((byte)0x00) || !page.ContainsAnyExcept((byte)0xFF);

    private static readonly byte[] TestPattern = Enumerable.Range(0, PageSize).Select(i => (byte)(0xA5 ^ i)).ToArray();

    /// <summary>The self-test pattern (left behind if a self-test was interrupted): treated as free space.</summary>
    public static bool IsTestPattern(ReadOnlySpan<byte> page) => page.SequenceEqual(TestPattern);

    /// <summary>
    /// End of the real content, in bytes rounded up to whole pages: the last page that is neither blank nor the
    /// self-test pattern. Pages after it are free space.
    /// </summary>
    public static int CodeEnd(byte[] data)
    {
        for (int p = (data.Length + PageSize - 1) / PageSize - 1; p >= 0; p--)
        {
            var page = TargetPage(data, p);
            if (!IsBlank(page) && !IsTestPattern(page)) return (p + 1) * PageSize;
        }
        return 0;
    }

    /// <summary>
    /// Pages that must change so the first pages of flash equal <paramref name="image"/> (last page padded with 0x00).
    /// Pages after the image are left as they are. Pages already identical, and empty pages after the image's
    /// content that are already empty, are skipped.
    /// </summary>
    public static List<PageWrite> PlanWrite(byte[] current, byte[] image)
    {
        if (image.Length == 0) throw new ArgumentException(L.T("Imagen vacía.", "Empty image."));
        if (image.Length > current.Length) throw new BootloaderException(L.T($"La imagen ({image.Length} bytes) no cabe en la memoria ({current.Length} bytes).", $"The image ({image.Length} bytes) does not fit in the memory ({current.Length} bytes)."));
        var plan = new List<PageWrite>();
        int codePages = CodeEnd(image) / PageSize;
        for (int p = 0; p < (image.Length + PageSize - 1) / PageSize; p++)
        {
            var target = TargetPage(image, p);
            var now = current.AsSpan(p * PageSize, PageSize);
            if (now.SequenceEqual(target)) continue;
            // After the image's content, an empty page is empty whether it reads 0x00 or 0xFF (or holds a
            // leftover self-test pattern): rewriting it would only change the erase fill.
            if (p >= codePages && IsBlank(target) && (IsBlank(now) || IsTestPattern(now))) continue;
            plan.Add(new PageWrite(p, target));
        }
        return plan;
    }

    /// <summary>Page <paramref name="index"/> of an image as it will be written (zero-padded).</summary>
    public static byte[] TargetPage(byte[] image, int index)
    {
        var page = new byte[PageSize];
        int offset = index * PageSize;
        if (offset < image.Length) image.AsSpan(offset, Math.Min(PageSize, image.Length - offset)).CopyTo(page);
        return page;
    }

    /// <summary>The flash content expected after applying a plan to <paramref name="current"/>.</summary>
    public static byte[] Expected(byte[] current, IEnumerable<PageWrite> plan)
    {
        var expected = (byte[])current.Clone();
        foreach (var w in plan) w.Data.CopyTo(expected, w.Index * PageSize);
        return expected;
    }

    /// <summary>True when the flash already holds <paramref name="image"/> (nothing to write).</summary>
    public static bool Holds(byte[] flash, byte[] image) => PlanWrite(flash, image).Count == 0;

    /// <summary>
    /// True when <paramref name="flash"/> can be the result of an interrupted write from <paramref name="before"/>
    /// towards <paramref name="target"/>: every page equals the page before the write, the target page, or is blank
    /// (erased), except at most one torn page (the one being written when the write stopped). A different device's
    /// firmware does not pass, so recovery cannot overwrite the wrong keyboard.
    /// </summary>
    public static bool IsPartialWriteBetween(byte[] flash, byte[] before, byte[] target)
    {
        if (flash.Length != before.Length) return false;
        int targetPages = (target.Length + PageSize - 1) / PageSize;
        int torn = 0;
        for (int p = 0; p < flash.Length / PageSize; p++)
        {
            var now = flash.AsSpan(p * PageSize, PageSize);
            var old = before.AsSpan(p * PageSize, PageSize);
            if (now.SequenceEqual(old) || IsBlank(now) || IsTestPattern(now)) continue;
            if (p < targetPages && now.SequenceEqual(TargetPage(target, p))) continue;
            // Writes are sequential: at most the one page being erased/programmed when power was cut can be torn.
            if (++torn > 1) return false;
        }
        return true;
    }

    /// <summary>
    /// Proves erase, program and read-back work on this chip before anything that matters is touched. Uses the highest
    /// free page at or above <paramref name="keepBelow"/> (blank, or a pattern left by an interrupted earlier test):
    /// erases it, writes a pattern, checks it, erases it again and puts back its original empty fill.
    /// Updates that page in <paramref name="current"/> to what the flash now holds and returns the value an erased
    /// page reads as (0x00 or 0xFF). Throws if no free page exists or the chip misbehaves; firmware pages are never touched.
    /// </summary>
    public byte SelfTest(byte[] current, int keepBelow)
    {
        int pages = current.Length / PageSize;
        int first = (keepBelow + PageSize - 1) / PageSize;
        int index = -1;
        for (int p = pages - 1; p >= first; p--)
        {
            var page = current.AsSpan(p * PageSize, PageSize);
            if (IsBlank(page) || IsTestPattern(page)) { index = p; break; }
        }
        if (index < 0) throw new BootloaderException(L.T("No hay una página libre para la prueba previa; no se cambió nada.", "There is no free page for the pre-test; nothing was changed."));

        uint addr = FlashBase + (uint)(index * PageSize);
        var original = current.AsSpan(index * PageSize, PageSize).ToArray();
        if (IsTestPattern(original)) original = new byte[PageSize]; // leftover of an interrupted test: restore as empty

        WithRetry(L.T("Prueba previa (borrado)", "Pre-test (erase)"), () => { ErasePage(addr); return true; });
        var afterErase = ReadPage(addr);
        if (!IsBlank(afterErase))
            throw new BootloaderException(L.T($"La prueba previa falló: el borrado no dejó en blanco la página 0x{addr:X8}. El firmware no se tocó.", $"The pre-test failed: erasing did not blank page 0x{addr:X8}. The firmware was not touched."));
        byte erased = afterErase[0];

        WithRetry(L.T("Prueba previa (escritura)", "Pre-test (write)"), () => { ErasePage(addr); ProgramPage(addr, TestPattern); return true; });
        if (!ReadPage(addr).AsSpan().SequenceEqual(TestPattern))
            throw new BootloaderException(L.T($"La prueba previa falló: el chip no guardó los datos en 0x{addr:X8}. El firmware no se tocó.", $"The pre-test failed: the chip did not store the data at 0x{addr:X8}. The firmware was not touched."));

        WithRetry(L.T("Prueba previa (limpieza)", "Pre-test (cleanup)"), () => { ErasePage(addr); return true; });
        var final = ReadPage(addr);
        if (!IsBlank(final))
            throw new BootloaderException(L.T($"La prueba previa no pudo dejar en blanco la página 0x{addr:X8}. El firmware no se tocó.", $"The pre-test could not blank page 0x{addr:X8}. The firmware was not touched."));
        if (!final.AsSpan().SequenceEqual(original))
        {
            // The page was empty with the other fill (e.g. 0x00 while erase gives 0xFF): put that fill back.
            try
            {
                WithRetry(L.T("Prueba previa (relleno original)", "Pre-test (restoring original)"), () => { ProgramPage(addr, original); return true; });
                final = ReadPage(addr);
            }
            catch (BootloaderException) { final = ReadPage(addr); }
        }
        final.CopyTo(current, index * PageSize);
        return erased;
    }

    /// <summary>
    /// Applies a write plan. Page 0 (vector table) is always erased first and programmed last — even when its content
    /// does not change — so an interrupted write never leaves a valid vector table pointing at half-written code.
    /// Each page is erased, programmed and read back, with retries. Ends with a full read-back of the flash.
    /// Throws <see cref="FlashIncompleteException"/> if it fails after the flash was modified.
    /// </summary>
    public void ApplyPlan(byte[] current, IReadOnlyList<PageWrite> plan, IProgress<FlashProgress>? progress = null)
    {
        if (plan.Count == 0) return;
        // Validate the whole plan before touching anything.
        int pages = current.Length / PageSize;
        if (current.Length != FirmwareImage.FlashSize) throw new ArgumentException(L.T("La copia de la memoria no tiene el tamaño del chip.", "The memory copy is not the size of the chip."));
        foreach (var w in plan)
            if (w.Index < 0 || w.Index >= pages || w.Data.Length != PageSize) throw new ArgumentException(L.T($"Página no válida en el plan ({w.Index}).", $"Invalid page in the plan ({w.Index})."));
        if (plan.Select(w => w.Index).Distinct().Count() != plan.Count) throw new ArgumentException(L.T("Páginas repetidas en el plan.", "Repeated pages in the plan."));
        var page0 = plan.FirstOrDefault(w => w.Index == 0) ?? new PageWrite(0, current.AsSpan(0, PageSize).ToArray());
        var ordered = plan.Where(w => w.Index != 0).OrderBy(w => w.Index).ToList();
        ordered.Add(page0);
        var expected = Expected(current, ordered);

        bool modified = false;
        try
        {
            modified = true; // a failed erase may still have cleared part of the page
            WithRetry(L.T("Borrado de la página 0", "Erasing page 0"), () => { ErasePage(FlashBase); return true; });
            for (int i = 0; i < ordered.Count; i++)
            {
                WritePage(ordered[i].Index, ordered[i].Data);
                progress?.Report(new FlashProgress(L.T("Escribiendo y verificando", "Writing and verifying"), i + 1, ordered.Count));
            }
            var final = Read(FlashBase, current.Length, progress);
            if (!final.AsSpan().SequenceEqual(expected))
            {
                int bad = Enumerable.Range(0, final.Length).First(i => final[i] != expected[i]);
                throw new BootloaderException(L.T($"La comprobación final no coincide en 0x{FlashBase + bad:X8}.", $"The final check does not match at 0x{FlashBase + bad:X8}."));
            }
        }
        catch (Exception ex) when (modified && ex is IOException or BootloaderException && ex is not FlashIncompleteException)
        {
            throw new FlashIncompleteException(
                L.T("La escritura quedó incompleta: " + ex.Message +
                " NO desconectes el teclado. Mientras siga conectado puedes reintentar o restaurar la copia anterior.",
                "The write was left incomplete: " + ex.Message +
                " Do NOT unplug the keyboard. While it stays connected you can retry or restore the previous copy."), ex);
        }
    }

    /// <summary>
    /// Restarts the chip into its firmware. The chip may restart before or while answering; a lost or malformed reply
    /// counts as accepted. Only an explicit error status from the chip throws.
    /// </summary>
    public void Reset(uint delayMs = 1000)
    {
        Span<byte> cmd = stackalloc byte[8];
        cmd[0] = CmdReset;
        BinaryPrimitives.WriteUInt32LittleEndian(cmd[4..], delayMs);
        try { Command(cmd, exactLength: 2); }
        catch (IOException) { }
        catch (BootloaderException ex) when (ex.Status is null) { }
    }

    public void Dispose() => transport.Dispose();
}
