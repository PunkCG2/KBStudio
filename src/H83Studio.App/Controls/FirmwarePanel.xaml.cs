using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using H83Studio.Core;
using H83Studio.Core.Diagnostics;
using H83Studio.Core.Firmware;
using H83Studio.Core.Hid;
using Microsoft.Win32;

namespace H83Studio.App.Controls;

/// <summary>
/// Firmware tab: shows whether the keyboard is in normal or bootloader mode, installs the bootloader driver,
/// reads the current firmware, imports and checks files, and writes firmware with verification.
///
/// Safety rules:
/// - Only trusted, compatible images (USB FFFE:001B + "V83P", valid vectors) are written. Restoring the journal's
///   hash-verified backup is the one exception to the compatibility verdict.
/// - The target device must be this keyboard: its current firmware identifies as FFFE:001B / V83P, or the flash is
///   a partial write between the journal's backup and target. Anything else needs the user to type "H83".
/// - Before any change: chip check, flash read twice and compared, durable backup re-read from disk, a self-test
///   on a blank page outside the firmware, and a durable journal (with hashes) written.
/// - While a journal exists the app never offers to leave bootloader mode; it offers retry / restore / check.
///   The journal is removed only after a read-back shows the flash holds the target or the backup.
/// - "Exit bootloader" first reads the flash and refuses to boot anything that is not a valid firmware for this keyboard.
/// - PC kept awake, shutdown held, one instance at a time, all errors caught.
/// </summary>
public partial class FirmwarePanel : UserControl
{
    /// <summary>The connected VIA session (normal mode), if any.</summary>
    public Func<KeyboardSession?> GetSession { get; set; } = () => null;

    /// <summary>Saves a configuration backup with the given name; false when it could not.</summary>
    public Func<string, bool> CreateConfigBackup { get; set; } = _ => false;

    /// <summary>Shows a message in the main status bar.</summary>
    public Action<string> Message { get; set; } = _ => { };

    /// <summary>Raised after the app asked the keyboard to restart into the bootloader (the VIA session is gone).</summary>
    public event Action? LeavingNormalMode;

    public bool IsBusy { get; private set; }

    /// <summary>True while the H83 is in bootloader mode (with or without driver) or a firmware write is unfinished:
    /// the main window must keep this panel reachable even though no keyboard answers in normal mode.</summary>
    public bool NeedsAttention => IsBusy || _state != BootloaderState.NotPresent || _pendingWrite;
    private bool _pendingWrite;

    private enum WriteMode { Normal, RetryTarget, RestoreBackup, Recovery }

    private BootloaderState _state = BootloaderState.NotPresent;
    private int _deviceCount;
    private ChipInfo? _chip;
    private bool _chipRequested;
    private Task _chipTask = Task.CompletedTask;
    /// <summary>Held while a write is unfinished and the keyboard waits in bootloader mode: no sleep or shutdown cuts its power.</summary>
    private SystemGuard? _pendingGuard;

    public FirmwarePanel()
    {
        InitializeComponent();
        Loaded += (_, _) => { RefreshList(); Refresh(); };
    }

    private Window Owner => Window.GetWindow(this) ?? Application.Current.MainWindow;

    // ───────────────────────── State ─────────────────────────

    /// <summary>Re-checks the device mode. Called by the main window's connection timer. Never throws.</summary>
    public void Refresh()
    {
        if (IsBusy) return;
        try { RefreshCore(); }
        catch (Exception ex) { App.Log(ex); }
    }

    private void RefreshCore()
    {
        var (state, driver, count) = WinUsbDevice.Probe();
        if (state != BootloaderState.Ready) { _chip = null; _chipRequested = false; }
        _state = state;
        _deviceCount = count;
        bool normal = GetSession() is not null;
        var journal = FlashJournal.Load();
        _pendingWrite = journal is not null;
        bool ready = state == BootloaderState.Ready && count == 1;

        if (count > 1)
            SetMode("#FFE53935", L.T("Varios dispositivos en modo de carga", "Several devices in bootloader mode"),
                L.T("Hay más de un dispositivo WB32 en modo de carga. Deja conectado solo el teclado para evitar escribir en el equivocado.", "More than one WB32 device is in bootloader mode. Leave only the keyboard connected to avoid writing to the wrong one."));
        else if (state == BootloaderState.Ready)
        {
            SetMode("#FFFFA000", L.T("Modo de carga (bootloader)", "Bootloader mode"), journal is not null
                ? L.T("El teclado no escribe en este modo. Hay una escritura sin terminar: no lo desconectes.", "The keyboard does not type in this mode. A write is unfinished: do not unplug it.")
                : L.T("El teclado no escribe en este modo. Puedes leer o escribir su firmware. Para volver a usarlo, pulsa «Salir del modo de carga».", "The keyboard does not type in this mode. You can read or write its firmware. To use it again, click \"Exit bootloader mode\"."));
            if (!_chipRequested) RequestChipInfo();
        }
        else if (state == BootloaderState.NeedsDriver)
            SetMode("#FFE53935", L.T("Modo de carga sin driver", "Bootloader mode without driver"),
                L.T("Windows ve el bootloader pero no con el driver WinUSB", "Windows sees the bootloader, but not with the WinUSB driver") + (driver is null ? "." : L.T($" (ahora usa «{driver}»; si es usbipd, está compartido con WSL).", $" (it now uses \"{driver}\"; if it is usbipd, it is shared with WSL).")) +
                L.T(" Pulsa «Instalar driver del modo de carga». Si prefieres no instalarlo, desconecta y vuelve a conectar el teclado para volver al modo normal.", " Click \"Install bootloader mode driver\". If you prefer not to install it, unplug and replug the keyboard to return to normal mode."));
        else if (normal)
            SetMode("#FF43A047", L.T("Modo normal", "Normal mode"), journal is not null
                ? L.T("El teclado arrancó, pero quedó registrada una escritura sin terminar. Si todo funciona, entra en modo de carga y pulsa «Comprobar la memoria» para descartar el aviso.", "The keyboard started, but an unfinished write was recorded. If everything works, enter bootloader mode and click \"Check the memory\" to dismiss the warning.")
                : L.T("El teclado funciona con su firmware. Para leer o escribir el firmware, entra en modo de carga.", "The keyboard is running its firmware. To read or write the firmware, enter bootloader mode."));
        else
            SetMode("Gray", L.T("Teclado no encontrado", "Keyboard not found"), journal is not null
                ? L.T("Hay una escritura sin terminar. Si el teclado no arranca, ponlo en modo de carga con el contacto BOOT de la placa y conéctalo.", "A write is unfinished. If the keyboard does not start, put it in bootloader mode with the BOOT pad on the board and plug it in.")
                : L.T("Conecta el teclado por USB.", "Connect the keyboard by USB."));

        IncompletePanel.Visibility = journal is not null ? Visibility.Visible : Visibility.Collapsed;
        if (journal is not null)
        {
            IncompleteText.Text = journal.IsCorrupt
                ? L.T("El registro de la escritura está dañado: no se sabe qué se escribía. Puedes escribir cualquier firmware compatible de la lista (por ejemplo el de fábrica); la app te pedirá confirmación.", "The write journal is damaged: it is not known what was being written. You can write any compatible firmware from the list (for example the factory one); the app will ask for confirmation.")
                : L.T($"Se estaba escribiendo «{journal.TargetName}» ({journal.StartedAt:dd/MM HH:mm})", $"Writing \"{journal.TargetName}\" ({journal.StartedAt:dd/MM HH:mm})") +
                  (journal.LastAttempt == "backup" ? L.T("; el último intento fue restaurar la copia anterior", "; the last attempt was restoring the previous copy") : "") + ".\n" +
                  (journal.Error is null ? "" : L.T($"Motivo: {journal.Error}\n", $"Reason: {journal.Error}\n")) +
                  L.T($"Copia anterior: «{journal.BackupName}». Con el teclado conectado en modo de carga puedes reintentar, restaurar o comprobar.", $"Previous copy: \"{journal.BackupName}\". With the keyboard connected in bootloader mode you can retry, restore or check.");
            RetryButton.IsEnabled = ready && !journal.IsCorrupt;
            RestoreButton.IsEnabled = ready && !journal.IsCorrupt && !journal.BackupIsPartial;
            RestoreButton.ToolTip = journal.BackupIsPartial
                ? L.T("No hay copia segura de antes: el contenido guardado podía estar ya incompleto. Escribe un firmware de la lista (por ejemplo el de fábrica).", "There is no safe earlier copy: the saved content may already have been incomplete. Write a firmware from the list (for example the factory one).")
                : null;
            CheckJournalButton.IsEnabled = ready;
        }

        if (journal is not null && state == BootloaderState.Ready) _pendingGuard ??= SystemGuard.TryBegin(Owner, L.T("KBStudio: escritura de firmware sin terminar", "KBStudio: unfinished firmware write"));
        else { _pendingGuard?.Dispose(); _pendingGuard = null; }

        ChipText.Visibility = _chip is null ? Visibility.Collapsed : Visibility.Visible;
        if (_chip is { } c)
            ChipText.Text = L.T($"Chip 0x{c.ChipId:X8} {(c.IsWb32Fq95 ? "(WB32FQ95)" : "(desconocido)")}\nMemoria {c.FlashSize / 1024} KB · RAM {c.SramSize / 1024} KB · bootloader {c.BootloaderVersionText}", $"Chip 0x{c.ChipId:X8} {(c.IsWb32Fq95 ? "(WB32FQ95)" : "(unknown)")}\nMemory {c.FlashSize / 1024} KB · RAM {c.SramSize / 1024} KB · bootloader {c.BootloaderVersionText}");

        EnterBootloaderButton.Visibility = normal && state == BootloaderState.NotPresent ? Visibility.Visible : Visibility.Collapsed;
        InstallDriverButton.Visibility = state == BootloaderState.NeedsDriver ? Visibility.Visible : Visibility.Collapsed;
        ReadFirmwareButton.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        // Leaving bootloader mode while a write is unfinished would boot a possibly half-written firmware.
        ExitBootloaderButton.Visibility = ready && journal is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetMode(string color, string title, string text)
    {
        ModeDot.Fill = (Brush)new BrushConverter().ConvertFromString(color)!;
        ModeTitle.Text = title;
        ModeText.Text = text;
    }

    /// <summary>Reads chip info once per bootloader arrival, off the UI thread.</summary>
    private void RequestChipInfo()
    {
        _chipRequested = true;
        _chipTask = ReadChipInfo();
    }

    private async Task ReadChipInfo()
    {
        try
        {
            using var guard = SystemGuard.TryBegin(Owner, L.T("Leyendo el teclado", "Reading the keyboard"));
            if (guard is null) return;
            _chip = await Task.Run(() =>
            {
                using var bl = new Wb32Bootloader(WinUsbDevice.Open());
                return bl.GetInfo();
            });
        }
        catch (Exception ex) { Log(L.T($"No se pudo leer la información del chip: {ex.Message}", $"Could not read the chip information: {ex.Message}")); }
        if (!IsBusy) Refresh();
    }

    private string? _highlightSha; // entry to select on the next list refresh (just read or imported)

    private void RefreshList()
    {
        try
        {
            var items = FirmwareStore.List();
            FirmwareList.ItemsSource = items;
            if (_highlightSha is { } sha && items.FirstOrDefault(i => i.Analysis.Sha256 == sha) is { } hit)
            {
                FirmwareList.SelectedItem = hit;
                FirmwareList.ScrollIntoView(hit);
                _highlightSha = null;
            }
            EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>Appends to the on-screen log from any thread. Never throws (it runs inside retry loops).</summary>
    private void Log(string line)
    {
        HidTrace.Event("H83", TraceKind.Flash, line); // the firmware panel's own log goes to the diagnostics log too
        try
        {
            Dispatcher.Invoke(() =>
            {
                LogBox.AppendText($"{DateTime.Now:HH:mm:ss}  {line}\n");
                LogBox.ScrollToEnd();
            });
        }
        catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>Asks a yes/no question from any thread.</summary>
    private bool Confirm(string text, string title, MessageBoxImage icon = MessageBoxImage.Warning) =>
        Dispatcher.Invoke(() => MessageBox.Show(Owner, text, title, MessageBoxButton.OKCancel, icon) == MessageBoxResult.OK);

    /// <summary>Strong confirmation from any thread: the user must type H83.</summary>
    private bool ConfirmTyped(string text) =>
        Dispatcher.Invoke(() => string.Equals(
            Dialogs.Prompt(Owner, L.T("Confirmación necesaria", "Confirmation required"), text + L.T("\n\nEscribe H83 para continuar:", "\n\nType H83 to continue:"), "")?.Trim(), "H83",
            StringComparison.OrdinalIgnoreCase));

    /// <summary>The trusted stored firmware (or known-good image) that the flash holds completely, if any.</summary>
    private static string? StoredImageIn(byte[] flash)
    {
        foreach (var e in FirmwareStore.List().Where(e => e.Trusted))
        {
            try
            {
                var bytes = File.ReadAllBytes(e.BinPath);
                if (bytes.Length <= flash.Length && Wb32Bootloader.Holds(flash, bytes)) return e.Name;
            }
            catch (IOException) { }
        }
        return null;
    }

    // ───────────────────────── Long operations ─────────────────────────

    /// <summary>
    /// Runs a bootloader operation: one at a time, PC kept awake, shutdown held, every error caught and shown.
    /// </summary>
    private async Task RunBusy(string what, Func<IProgress<FlashProgress>, Task> work)
    {
        if (IsBusy) return;
        IsBusy = true; // claim first so the timer cannot start a chip read meanwhile
        try
        {
            try { await _chipTask; } catch { /* already logged */ }
            _chipTask = Task.CompletedTask;
            var guard = SystemGuard.TryBegin(Owner, $"KBStudio: {what}");
            if (guard is null)
            {
                if (SystemGuard.OtherInstanceRunning())
                {
                    MessageBox.Show(Owner, L.T("Otra ventana de KBStudio está usando el modo de carga. Ciérrala o espera a que termine.", "Another KBStudio window is using bootloader mode. Close it or wait for it to finish."),
                        what, MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                // No other KBStudio is running, yet the lock is taken: some other program holds it. Do not let that
                // block a recovery, but only with an explicit, typed confirmation.
                if (!ConfirmTyped(L.T("El bloqueo del modo de carga lo tiene otro programa, aunque no hay otra ventana de KBStudio abierta. ", "Another program holds the bootloader mode lock, although no other KBStudio window is open. ") +
                        L.T("Continúa solo si ninguna otra herramienta está escribiendo el teclado (por ejemplo desde WSL).", "Continue only if no other tool is writing to the keyboard (for example from WSL).")))
                    return;
                guard = SystemGuard.TryBegin(Owner, $"KBStudio: {what}", withoutMutex: true);
            }
            using var held = guard;
            SetButtonsEnabled(false);
            Progress.Value = 0;
            ProgressText.Text = what;
            var progress = new Progress<FlashProgress>(p =>
            {
                Progress.Value = p.Total > 0 ? (double)p.Done / p.Total : 0;
                ProgressText.Text = p.Stage == L.T("Leyendo", "Reading")
                    ? L.T($"{p.Stage}: {FirmwareImage.FormatSize(p.Done)} de {FirmwareImage.FormatSize(p.Total)}", $"{p.Stage}: {FirmwareImage.FormatSize(p.Done)} of {FirmwareImage.FormatSize(p.Total)}")
                    : L.T($"{p.Stage}: página {p.Done} de {p.Total}", $"{p.Stage}: page {p.Done} of {p.Total}");
            });
            HidTrace.Event("H83", TraceKind.Flash, L.T($"Inicio: {what}", $"Start: {what}"));
            try
            {
                await work(progress);
                HidTrace.Event("H83", TraceKind.Flash, L.T($"Fin: {what}", $"End: {what}"));
            }
            catch (Exception ex)
            {
                HidTrace.Event("H83", TraceKind.Flash, L.T($"Fin con error: {what}", $"Ended with an error: {what}"));
                App.Log(ex);
                Log($"ERROR: {ex.Message}");
                ProgressText.Text = $"Error: {ex.Message}";
                MessageBox.Show(Owner, ex.Message, what, MessageBoxButton.OK,
                    ex is FlashIncompleteException ? MessageBoxImage.Stop : MessageBoxImage.Error);
            }
        }
        finally
        {
            IsBusy = false;
            SetButtonsEnabled(true);
            RefreshList();
            Refresh();
        }
    }

    private void SetButtonsEnabled(bool enabled)
    {
        EnterBootloaderButton.IsEnabled = InstallDriverButton.IsEnabled = ReadFirmwareButton.IsEnabled =
            ExitBootloaderButton.IsEnabled = RetryButton.IsEnabled = RestoreButton.IsEnabled = CheckJournalButton.IsEnabled = enabled;
        FirmwareList.IsEnabled = enabled;
    }

    private Wb32Bootloader OpenBootloader()
    {
        var bl = new Wb32Bootloader(WinUsbDevice.Open());
        bl.Retrying += Log;
        return bl;
    }

    /// <summary>Reads the whole flash twice and returns it only when both reads match.</summary>
    private static byte[] ReadVerified(Wb32Bootloader bl, ChipInfo chip, IProgress<FlashProgress> progress, Action<string> log)
    {
        log(L.T($"Leyendo {chip.FlashSize / 1024} KB (lectura 1 de 2)…", $"Reading {chip.FlashSize / 1024} KB (read 1 of 2)…"));
        var a = bl.Read(Wb32Bootloader.FlashBase, (int)chip.FlashSize, progress);
        log(L.T("Leyendo de nuevo para comprobar (lectura 2 de 2)…", "Reading again to verify (read 2 of 2)…"));
        var b = bl.Read(Wb32Bootloader.FlashBase, (int)chip.FlashSize, progress);
        if (!a.AsSpan().SequenceEqual(b)) throw new BootloaderException(L.T("Las dos lecturas no coinciden; la conexión no es fiable. No se cambió nada.", "The two reads do not match; the connection is not reliable. Nothing was changed."));
        return a;
    }

    private static ChipInfo CheckChip(Wb32Bootloader bl, Action<string> log)
    {
        var chip = bl.GetInfo();
        log(L.T($"Chip 0x{chip.ChipId:X8}, {chip.FlashSize / 1024} KB de memoria, {chip.SramSize / 1024} KB de RAM, bootloader {chip.BootloaderVersionText}.", $"Chip 0x{chip.ChipId:X8}, {chip.FlashSize / 1024} KB of memory, {chip.SramSize / 1024} KB of RAM, bootloader {chip.BootloaderVersionText}."));
        if (!chip.IsWb32Fq95) throw new BootloaderException(L.T($"Chip desconocido (0x{chip.ChipId:X8}); no es el del H83 Pro. No se hizo nada.", $"Unknown chip (0x{chip.ChipId:X8}); it is not the one in the H83 Pro. Nothing was done."));
        if (chip.FlashSize != FirmwareImage.FlashSize) throw new BootloaderException(L.T($"Memoria de {chip.FlashSize} bytes; se esperaban {FirmwareImage.FlashSize}. No se hizo nada.", $"Memory of {chip.FlashSize} bytes; {FirmwareImage.FlashSize} expected. Nothing was done."));
        return chip;
    }

    /// <summary>After a reset, checks that the keyboard really left bootloader mode.</summary>
    private async Task ConfirmLeftBootloader()
    {
        // The ROM may disappear and re-enumerate a moment later if the firmware does not start, so wait for the
        // keyboard's own interface (FFFE:001B, raw HID 0xFF60) to appear instead of just the bootloader to vanish.
        for (int i = 0; i < 40; i++)
        {
            await Task.Delay(250);
            if (RawHidDevice.Find(FirmwareImage.KeyboardVid, FirmwareImage.KeyboardPid) is not null)
            {
                Log(L.T("El teclado arrancó con su firmware y responde.", "The keyboard started with its firmware and responds."));
                return;
            }
        }
        Log(WinUsbDevice.Probe().State != BootloaderState.NotPresent
            ? L.T("El teclado sigue en modo de carga: el firmware no arrancó o el reinicio no se aplicó. No lo desconectes; revisa la memoria.", "The keyboard is still in bootloader mode: the firmware did not start or the restart was not applied. Do not unplug it; check the memory.")
            : L.T("El teclado no apareció en modo normal. Desconéctalo y vuelve a conectarlo; si no responde, ponlo en modo de carga.", "The keyboard did not appear in normal mode. Unplug and replug it; if it does not respond, put it in bootloader mode."));
    }

    // ───────────────────────── Actions ─────────────────────────

    private async void EnterBootloader_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var session = GetSession();
            if (session is null) return;
            var answer = MessageBox.Show(Owner,
                L.T("El teclado se reiniciará en modo de carga y dejará de escribir hasta que salgas de ese modo.\n\n", "The keyboard will restart in bootloader mode and stop typing until you leave that mode.\n\n") +
                L.T("Antes se guardará un respaldo de tu configuración. ¿Continuar?", "A backup of your configuration will be saved first. Continue?"),
                L.T("Entrar en modo de carga", "Enter bootloader mode"), MessageBoxButton.OKCancel, MessageBoxImage.Information);
            if (answer != MessageBoxResult.OK) return;

            if (!CreateConfigBackup(L.T("Automático: antes del modo de carga", "Automatic: before bootloader mode")))
            {
                Message(L.T("No se pudo guardar el respaldo; no se entró en modo de carga.", "Could not save the backup; bootloader mode was not entered."));
                return;
            }
            Log(L.T("Respaldo de configuración guardado. Pidiendo al teclado que entre en modo de carga…", "Configuration backup saved. Asking the keyboard to enter bootloader mode…"));
            bool accepted = session.JumpToBootloader();
            LeavingNormalMode?.Invoke();

            await RunBusy(L.T("Esperando el modo de carga", "Waiting for bootloader mode"), async _ =>
            {
                for (int i = 0; i < 20; i++)
                {
                    await Task.Delay(250);
                    var (state, _, _) = WinUsbDevice.Probe();
                    if (state == BootloaderState.Ready) { Log(L.T("El teclado está en modo de carga.", "The keyboard is in bootloader mode.")); return; }
                    if (state == BootloaderState.NeedsDriver)
                    {
                        Log(L.T("El teclado está en modo de carga, pero falta el driver. Instálalo, o desconecta y vuelve a conectar el teclado para volver al modo normal.", "The keyboard is in bootloader mode, but the driver is missing. Install it, or unplug and replug the keyboard to return to normal mode."));
                        return;
                    }
                }
                Log(accepted
                    ? L.T("El teclado no apareció en modo de carga. Pulsa Fn + B (QK_BOOT).", "The keyboard did not appear in bootloader mode. Press Fn + B (QK_BOOT).")
                    : L.T("El firmware no permite entrar desde la app. Pulsa Fn + B (QK_BOOT).", "The firmware does not allow entering from the app. Press Fn + B (QK_BOOT)."));
                ProgressText.Text = L.T("Pulsa Fn + B en el teclado para entrar en modo de carga.", "Press Fn + B on the keyboard to enter bootloader mode.");
            });
        }
        catch (Exception ex) { App.Log(ex); Log($"ERROR: {ex.Message}"); }
    }

    private async void InstallDriver_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var source = CheckDriverPackage();
            if (source is null) return;
            var answer = MessageBox.Show(Owner,
                L.T("Se instalará el driver WinUSB oficial de WestberryTech para el modo de carga (firmado por Microsoft). ", "The official WestberryTech WinUSB driver for bootloader mode (signed by Microsoft) will be installed. ") +
                L.T("Windows pedirá permisos de administrador.\n\n", "Windows will ask for administrator permission.\n\n") +
                L.T("Si el modo de carga estaba compartido con WSL (usbipd), se dejará de compartir. ", "If bootloader mode was shared with WSL (usbipd), it will stop being shared. ") +
                L.T("No lo hagas mientras otra herramienta esté escribiendo el teclado desde WSL.\n\n¿Continuar?", "Do not do this while another tool is writing to the keyboard from WSL.\n\nContinue?"),
                L.T("Instalar driver", "Install driver"), MessageBoxButton.OKCancel, MessageBoxImage.Information);
            if (answer != MessageBoxResult.OK) return;

            // Paths go into single-quoted PowerShell strings (quote doubled) and the script is passed base64-encoded,
            // so no path character can break out of the command. Executables are called by full path.
            // The elevated script itself copies the package into a fresh folder that only Administrators and SYSTEM
            // can write, and checks every file against the hashes embedded here before installing: nothing a normal
            // process can change between the check and pnputil (no time-of-check/time-of-use gap).
            static string Quote(string s) => "'" + s.Replace("'", "''") + "'";
            var usbipd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "usbipd-win", "usbipd.exe");
            var pnputil = Path.Combine(Environment.SystemDirectory, "pnputil.exe");
            var icacls = Path.Combine(Environment.SystemDirectory, "icacls.exe");
            var powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            var staging = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp", "H83Studio-driver-" + Guid.NewGuid().ToString("N"));
            var files = string.Join("; ", DriverFiles.Select(f => $"{Quote(f.File)} = {Quote(f.Sha256)}"));
            var script = string.Join("\n",
                "$ErrorActionPreference = 'Stop'",
                $"$src = {Quote(source)}; $dst = {Quote(staging)}; $code = 1",
                $"$files = @{{ {files} }}",
                "New-Item -ItemType Directory -Path $dst | Out-Null",
                "try {",
                $"  & {Quote(icacls)} $dst /inheritance:r /grant:r '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' | Out-Null",
                "  $ok = $true",
                "  foreach ($k in $files.Keys) {",
                "    $to = Join-Path $dst $k",
                "    New-Item -ItemType Directory -Force -Path (Split-Path $to) | Out-Null",
                "    Copy-Item -LiteralPath (Join-Path $src $k) -Destination $to",
                "    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $to).Hash.ToLowerInvariant() -ne $files[$k]) { $ok = $false; break }",
                "  }",
                "  if ($ok) {",
                // usbipd writes to stderr when nothing is shared; with ErrorActionPreference=Stop that would abort the install.
                $"    if (Test-Path -LiteralPath {Quote(usbipd)}) {{ try {{ & {Quote(usbipd)} unbind --hardware-id 342d:dfa0 2>$null }} catch {{ }} }}",
                $"    & {Quote(pnputil)} /add-driver (Join-Path $dst 'wb_device_in_dfu_mode.inf') /install",
                "    $code = $LASTEXITCODE",
                "  } else { $code = 90 }",
                "} finally { Remove-Item -LiteralPath $dst -Recurse -Force -ErrorAction SilentlyContinue }",
                "exit $code");
            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));

            await RunBusy(L.T("Instalar driver", "Install driver"), async _ =>
            {
                try
                {
                    using var p = Process.Start(new ProcessStartInfo(powershell, $"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {encoded}")
                    {
                        UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Environment.SystemDirectory,
                    });
                    if (p is null) return;
                    await p.WaitForExitAsync();
                    Log(p.ExitCode switch
                    {
                        0 => L.T("Driver instalado.", "Driver installed."),
                        3010 => L.T("Driver instalado; Windows pide reiniciar el PC para terminar.", "Driver installed; Windows asks to restart the PC to finish."),
                        259 => L.T("El driver ya estaba instalado o no había dispositivo que actualizar.", "The driver was already installed or there was no device to update."),
                        90 => L.T("Un archivo del driver no coincide con el original; no se instaló nada.", "A driver file does not match the original; nothing was installed."),
                        _ => L.T($"El instalador terminó con código {p.ExitCode}; el driver puede no haberse instalado.", $"The installer finished with code {p.ExitCode}; the driver may not have been installed."),
                    });
                    await Task.Delay(1500);
                }
                catch (System.ComponentModel.Win32Exception) { Log(L.T("Instalación cancelada (no se dieron permisos de administrador).", "Installation cancelled (administrator permission was not granted).")); }
            });
        }
        catch (Exception ex) { App.Log(ex); Log($"ERROR: {ex.Message}"); }
    }

    /// <summary>SHA256 of the unmodified WestberryTech driver package (wb32-dfu-updater, driver v1.0.0.0).</summary>
    private static readonly (string File, string Sha256)[] DriverFiles =
    [
        ("wb_device_in_dfu_mode.inf", "f672dd9e1dff2a706d8ee6b3b90453629353cd382f5b6f936bc6baa168952206"),
        ("wb_device_in_dfu_mode_x64.cat", "1f90dba4c4b18308c6ba736c720992399c2590fb2f98105709a8b5bfd47e75af"),
        ("wb_device_in_dfu_mode_x86.cat", "f590f7454c5d299ae2e5399941abe072e852f121982e4f4eb66ea3e4d57d406b"),
        (@"amd64\WdfCoInstaller01009.dll", "18487b4ff94edccc98ed59d9fca662d4a1331c5f1e14df8db3093256dd9f1c3e"),
        (@"amd64\winusbcoinstaller2.dll", "981a17effddbc20377512ddaec9f22c2b7067e17a3e2a8ccf82bb7bb7b2420b6"),
        (@"x86\WdfCoInstaller01009.dll", "7a6bf1f950684381205c717a51af2d9c81b203cb1f3db0006a4602e2df675c77"),
        (@"x86\winusbcoinstaller2.dll", "ebe3b7708dd974ee87efed3113028d266af87ca8dbae77c47c6f7612824d3d6c"),
    ];

    /// <summary>
    /// Early, friendly check of the bundled driver package (missing or modified files). The binding check is done
    /// again by the elevated installer on its own protected copy. Returns the package folder, or null.
    /// </summary>
    private string? CheckDriverPackage()
    {
        var source = Path.Combine(AppContext.BaseDirectory, "Drivers", "wb32");
        foreach (var (file, sha) in DriverFiles)
        {
            var from = Path.Combine(source, file);
            if (!File.Exists(from)) { Log(L.T($"Falta el archivo del driver: {from}", $"Driver file missing: {from}")); return null; }
            var actual = FirmwareImage.Sha256Hex(File.ReadAllBytes(from));
            if (actual != sha) { Log(L.T($"El archivo del driver {file} fue modificado; no se instala.", $"Driver file {file} was modified; not installing.")); return null; }
        }
        return source;
    }

    private async void ReadFirmware_Click(object sender, RoutedEventArgs e) =>
        await RunBusy(L.T("Leer firmware", "Read firmware"), async progress =>
        {
            var (entry, isNew) = await Task.Run(() =>
            {
                using var bl = OpenBootloader();
                var chip = CheckChip(bl, Log);
                var image = ReadVerified(bl, chip, progress, Log);
                var name = FlashJournal.Load() is not null
                    ? L.T($"Leído con escritura sin terminar {DateTime.Now:dd/MM/yyyy HH:mm} (puede estar incompleto)", $"Read with an unfinished write {DateTime.Now:dd/MM/yyyy HH:mm} (may be incomplete)")
                    : L.T($"Leído del teclado {DateTime.Now:dd/MM/yyyy HH:mm}", $"Read from the keyboard {DateTime.Now:dd/MM/yyyy HH:mm}");
                var sha = FirmwareImage.Analyze(image).Sha256;
                bool known = FirmwareStore.List().Any(x => x.Analysis.Sha256 == sha);
                return (FirmwareStore.Save(image, name, "device"), !known);
            });
            _highlightSha = entry.Analysis.Sha256;
            if (isNew)
            {
                Log(L.T($"Copia guardada: «{entry.Name}» · {entry.Verdict} · SHA256 {entry.Analysis.Sha256[..16]}…", $"Copy saved: \"{entry.Name}\" · {entry.Verdict} · SHA256 {entry.Analysis.Sha256[..16]}…"));
                ProgressText.Text = L.T("Firmware leído y guardado.", "Firmware read and saved.");
            }
            else
            {
                Log(L.T($"Leído correctamente. Es idéntico a «{entry.Name}», que ya está en la lista (SHA256 {entry.Analysis.Sha256[..16]}…), ", $"Read successfully. It is identical to \"{entry.Name}\", which is already in the list (SHA256 {entry.Analysis.Sha256[..16]}…), ") +
                    L.T("así que no se guarda otra copia igual. Queda seleccionado en la lista.", "so no identical copy is saved. It is selected in the list."));
                ProgressText.Text = L.T($"Firmware leído: es el mismo que «{entry.Name}» (ya guardado).", $"Firmware read: it is the same as \"{entry.Name}\" (already saved).");
            }
        });

    private async void ExitBootloader_Click(object sender, RoutedEventArgs e)
    {
        if (FlashJournal.Load() is not null) return; // never boot a possibly incomplete firmware from here
        await RunBusy(L.T("Salir del modo de carga", "Exit bootloader mode"), async progress =>
        {
            await Task.Run(() =>
            {
                using var bl = OpenBootloader();
                var chip = CheckChip(bl, Log);
                // Never boot something that is not a valid firmware for this keyboard: it would only come back with the BOOT pad.
                var flash = ReadVerified(bl, chip, progress, Log);
                var a = FirmwareImage.Analyze(flash, chip.SramSize);
                if (a.Verdict == Compatibility.Incompatible || !FirmwareImage.IsThisKeyboard(a))
                    throw new BootloaderException(
                        L.T("La memoria no contiene un firmware válido para este teclado; reiniciarlo ahora lo dejaría sin arrancar. ", "The memory does not contain valid firmware for this keyboard; restarting it now would leave it unable to start. ") +
                        L.T("Escribe un firmware compatible de la lista (por ejemplo el de fábrica) antes de salir del modo de carga.", "Write a compatible firmware from the list (for example the factory one) before leaving bootloader mode."));
                // Valid vectors and names are not enough (a write by another tool could be half done): require a
                // complete known image, or an explicit confirmation.
                var known = StoredImageIn(flash);
                if (known is null && !ConfirmTyped(
                        L.T("La memoria parece un firmware de este teclado, pero no coincide con ninguno guardado, así que no se puede ", "The memory looks like firmware for this keyboard, but it does not match any saved one, so it cannot be ") +
                        L.T("comprobar que esté completo. Si no arranca habrá que usar el contacto BOOT.", "verified as complete. If it does not start, the BOOT pad will have to be used.")))
                    throw new OperationCanceledException(L.T("Cancelado. El teclado sigue en modo de carga.", "Cancelled. The keyboard is still in bootloader mode."));
                Log(known is null ? L.T("Firmware no verificado; reiniciando por decisión del usuario…", "Unverified firmware; restarting at the user request…") : L.T($"La memoria contiene completo «{known}». Reiniciando el teclado…", $"The memory holds the complete \"{known}\". Restarting the keyboard…"));
                bl.Reset();
            });
            await ConfirmLeftBootloader();
        });
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = L.T("Firmware (*.bin;*.hex)|*.bin;*.hex|Todos los archivos|*.*", "Firmware (*.bin;*.hex)|*.bin;*.hex|All files|*.*") };
        if (dlg.ShowDialog(Owner) != true) return;
        try
        {
            var image = FirmwareImage.Load(dlg.FileName);
            var analysis = FirmwareImage.Analyze(image, _chip?.SramSize);
            if (!ShowAnalysis(Path.GetFileName(dlg.FileName), analysis, image, askToKeep: true)) return;
            bool known = FirmwareStore.List().Any(x => x.Analysis.Sha256 == analysis.Sha256);
            var entry = FirmwareStore.Save(image, Path.GetFileNameWithoutExtension(dlg.FileName), "import", dlg.FileName);
            _highlightSha = entry.Analysis.Sha256;
            Log(known ? L.T($"Ese archivo es idéntico a «{entry.Name}», que ya está en la lista; no se añade otra copia.", $"That file is identical to \"{entry.Name}\", which is already in the list; no other copy is added.")
                      : L.T($"Importado «{entry.Name}»: {entry.Verdict}.", $"Imported \"{entry.Name}\": {entry.Verdict}."));
            RefreshList();
        }
        catch (Exception ex)
        {
            MessageBox.Show(Owner, ex.Message, L.T("Importar firmware", "Import firmware"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Details_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if ((sender as FrameworkElement)?.Tag is FirmwareEntry entry)
                ShowAnalysis(entry.Name, entry.Analysis, File.ReadAllBytes(entry.BinPath), askToKeep: false);
        }
        catch (Exception ex) { MessageBox.Show(Owner, ex.Message, L.T("Detalles", "Details"), MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void Flash_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if ((sender as FrameworkElement)?.Tag is not FirmwareEntry entry) return;
            if (_state != BootloaderState.Ready || _deviceCount != 1)
            {
                MessageBox.Show(Owner, L.T("Primero pon el teclado en modo de carga (botón «Entrar en modo de carga» o Fn + B), sin ningún otro dispositivo WB32 en ese modo.", "First put the keyboard in bootloader mode (the \"Enter bootloader mode\" button or Fn + B), with no other WB32 device in that mode."),
                    L.T("Escribir firmware", "Write firmware"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // Re-check the exact bytes that will be written (the file may have changed since the list was built).
            var image = File.ReadAllBytes(entry.BinPath);
            var analysis = FirmwareImage.Analyze(image, _chip?.SramSize);
            if (!entry.Trusted || analysis.Sha256 != entry.Meta.Sha256)
            {
                MessageBox.Show(Owner, L.T("El archivo de este firmware cambió o no tiene sus datos de verificación. Vuelve a importarlo.", "The file of this firmware changed or has no verification data. Import it again."),
                    L.T("Escribir firmware", "Write firmware"), MessageBoxButton.OK, MessageBoxImage.Error);
                RefreshList();
                return;
            }
            if (analysis.Verdict == Compatibility.Incompatible)
            {
                MessageBox.Show(Owner, L.T("Este firmware no es compatible con el teclado; no se puede escribir.\nPulsa «Detalles» para ver por qué.", "This firmware is not compatible with the keyboard; it cannot be written.\nClick \"Details\" to see why."),
                    L.T("Escribir firmware", "Write firmware"), MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var journal = FlashJournal.Load();
            bool knownGood = FirmwareImage.KnownGood.ContainsKey(analysis.Sha256);
            var lastBackup = BackupStore.List().FirstOrDefault();
            var warnings = analysis.Checks.Where(c => !c.Ok).Select(c => "• " + c.Text).ToList();
            var text =
                (journal is not null ? L.T("Hay una escritura sin terminar; esto se hará como recuperación.\n\n", "There is an unfinished write; this will be done as a recovery.\n\n") : "") +
                L.T($"Se escribirá «{entry.Name}» en el teclado.\n\n", $"\"{entry.Name}\" will be written to the keyboard.\n\n") +
                (warnings.Count > 0 ? L.T("Advertencias:\n", "Warnings:\n") + string.Join("\n", warnings) + "\n\n" : "") +
                L.T("Antes se leerá y guardará el firmware actual y se hará una prueba de escritura en una zona libre.\n", "First the current firmware will be read and saved, and a write test will be done in a free area.\n") +
                (lastBackup is null
                    ? L.T("No hay respaldo de tu configuración (capas, macros, luces): si el nuevo firmware la reinicia, se perderá.\n", "There is no backup of your configuration (layers, macros, lighting): if the new firmware resets it, it will be lost.\n")
                    : L.T($"Último respaldo de configuración: {lastBackup.When} («{lastBackup.Name}»).\n", $"Latest configuration backup: {lastBackup.When} (\"{lastBackup.Name}\").\n")) +
                L.T("\nDurante la escritura no desconectes el teclado, no cierres la tapa del portátil ni suspendas o apagues el PC. ", "\nDuring the write do not unplug the keyboard, close the laptop lid, or suspend or shut down the PC. ") +
                L.T("Si se corta, el teclado no arrancará: con él conectado podrás reintentar desde aquí; si se desconecta, ", "If it is interrupted, the keyboard will not start: while it stays connected you can retry from here; if it is unplugged, ") +
                L.T("habrá que abrirlo y usar el contacto BOOT de la placa.\n\n¿Continuar?", "you will have to open it and use the BOOT pad on the board.\n\nContinue?");
            if (MessageBox.Show(Owner, text, L.T("Escribir firmware", "Write firmware"), MessageBoxButton.OKCancel,
                    warnings.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Question) != MessageBoxResult.OK) return;

            if (!knownGood && !Confirm(
                    L.T("Este firmware no es el de fábrica verificado. Si tiene un fallo y no arranca, Fn + B y la app no servirán: ", "This firmware is not the verified factory one. If it has a fault and does not start, Fn + B and the app will not help: ") +
                    L.T("solo se podrá recuperar abriendo el teclado y usando el contacto BOOT de la placa.\n\n", "it can only be recovered by opening the keyboard and using the BOOT pad on the board.\n\n") +
                    L.T("¿Sabes dónde está ese contacto y aceptas el riesgo?", "Do you know where that pad is, and do you accept the risk?"), L.T("Firmware no verificado", "Unverified firmware"))) return;
            if (!analysis.HasRawHid && !ConfirmTyped(
                    L.T("Este firmware no tiene la interfaz de configuración: KBStudio no podrá configurarlo ni volver a ponerlo en modo de carga. ", "This firmware does not have the configuration interface: KBStudio will not be able to configure it or put it back in bootloader mode. ") +
                    L.T("Para volver a escribir firmware necesitarás Fn + B (si el firmware lo tiene) o el contacto BOOT.", "To write firmware again you will need Fn + B (if the firmware has it) or the BOOT pad.")))
                return;

            await RunBusy(L.T("Escribir firmware", "Write firmware"), progress =>
                WriteFirmware(image, entry.BinPath, entry.Name, journal is not null ? WriteMode.Recovery : WriteMode.Normal, progress));
        }
        catch (Exception ex) { App.Log(ex); MessageBox.Show(Owner, ex.Message, L.T("Escribir firmware", "Write firmware"), MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void Retry_Click(object sender, RoutedEventArgs e) => await Recover(WriteMode.RetryTarget);

    private async void Restore_Click(object sender, RoutedEventArgs e) => await Recover(WriteMode.RestoreBackup);

    private async Task Recover(WriteMode mode)
    {
        try
        {
            var journal = FlashJournal.Load();
            if (journal is null || journal.IsCorrupt) return;
            bool restore = mode == WriteMode.RestoreBackup;
            var image = restore
                ? FlashJournal.ReadVerified(journal.BackupBin, journal.BackupSha256, journal.BackupLength)
                : FlashJournal.ReadVerified(journal.TargetBin, journal.TargetSha256, journal.TargetLength);
            var name = restore ? journal.BackupName : journal.TargetName;
            if (image is null)
            {
                MessageBox.Show(Owner,
                    L.T($"El archivo de «{name}» falta o no coincide con el registro (huella SHA256 distinta). ", $"The file of \"{name}\" is missing or does not match the journal (different SHA256 fingerprint). ") +
                    L.T("Puedes escribir otro firmware compatible de la lista, por ejemplo el de fábrica.", "You can write another compatible firmware from the list, for example the factory one."),
                    L.T("Recuperar", "Recover"), MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            var analysis = FirmwareImage.Analyze(image, _chip?.SramSize);
            // The backup is exactly what the keyboard had: restore it even if the analysis dislikes it, after a warning.
            if (analysis.Verdict == Compatibility.Incompatible && (!restore || !ConfirmTyped(
                    L.T($"«{name}» no pasa todas las comprobaciones de compatibilidad, pero es la copia exacta (verificada por huella) ", $"\"{name}\" does not pass all the compatibility checks, but it is the exact copy (verified by fingerprint) ") +
                    L.T("de lo que tenía el teclado antes. ¿Restaurarla igualmente?", "of what the keyboard had before. Restore it anyway?"))))
            {
                if (!restore) MessageBox.Show(Owner, L.T($"«{name}» no es compatible; no se escribirá.", $"\"{name}\" is not compatible; it will not be written."), L.T("Reintentar", "Retry"), MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            await RunBusy(restore ? L.T("Restaurar copia anterior", "Restore previous copy") : L.T("Reintentar escritura", "Retry write"), progress =>
                WriteFirmware(image, restore ? journal.BackupBin : journal.TargetBin, name, mode, progress));
        }
        catch (Exception ex) { App.Log(ex); MessageBox.Show(Owner, ex.Message, L.T("Recuperar", "Recover"), MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void CheckJournal_Click(object sender, RoutedEventArgs e) =>
        await RunBusy(L.T("Comprobar la memoria", "Check the memory"), async progress =>
        {
            var result = await Task.Run(() =>
            {
                using var bl = OpenBootloader();
                var chip = CheckChip(bl, Log);
                var flash = ReadVerified(bl, chip, progress, Log);
                var journal = FlashJournal.Load();
                if (journal is null) return L.T("No hay aviso pendiente.", "There is no pending warning.");
                if (!journal.IsCorrupt)
                {
                    var target = FlashJournal.ReadVerified(journal.TargetBin, journal.TargetSha256, journal.TargetLength);
                    var backup = FlashJournal.ReadVerified(journal.BackupBin, journal.BackupSha256, journal.BackupLength);
                    if (target is not null && Wb32Bootloader.Holds(flash, target))
                        return FlashJournal.Clear() ? L.T($"La memoria contiene completo «{journal.TargetName}». Aviso descartado.", $"The memory holds the complete \"{journal.TargetName}\". Warning dismissed.") : L.T("No se pudo borrar el aviso.", "Could not delete the warning.");
                    if (backup is not null && !journal.BackupIsPartial && Wb32Bootloader.Holds(flash, backup))
                        return FlashJournal.Clear() ? L.T($"La memoria contiene completa «{journal.BackupName}». Aviso descartado.", $"The memory holds the complete \"{journal.BackupName}\". Warning dismissed.") : L.T("No se pudo borrar el aviso.", "Could not delete the warning.");
                }
                // Journal damaged, its files missing, or no match: accept only a complete stored (trusted) firmware.
                var known = StoredImageIn(flash);
                var a = FirmwareImage.Analyze(flash, chip.SramSize);
                if (known is not null && a.Verdict != Compatibility.Incompatible && FirmwareImage.IsThisKeyboard(a))
                {
                    if (Confirm(L.T($"La memoria contiene completo «{known}», un firmware válido para este teclado. ¿Descartar el aviso?", $"The memory holds the complete \"{known}\", a valid firmware for this keyboard. Dismiss the warning?"),
                            L.T("Comprobar la memoria", "Check the memory"), MessageBoxImage.Question))
                        return FlashJournal.Clear() ? L.T("Aviso descartado.", "Warning dismissed.") : L.T("No se pudo borrar el aviso.", "Could not delete the warning.");
                    return L.T("El aviso se mantiene.", "The warning stays.");
                }
                return L.T("La memoria no contiene completo ningún firmware conocido: la escritura sigue incompleta. ", "The memory does not hold any known firmware completely: the write is still incomplete. ") +
                       (journal.IsCorrupt || journal.BackupIsPartial ? L.T("Escribe uno compatible de la lista (por ejemplo el de fábrica).", "Write a compatible one from the list (for example the factory one).") : L.T("Reintenta o restaura.", "Retry or restore."));
            });
            Log(result);
            ProgressText.Text = result;
        });

    /// <summary>
    /// Full write sequence: check chip and image, read current flash twice, check the device is this keyboard,
    /// save a durable backup, self-test on a free page, write the journal, apply the plan (page 0 erased first and
    /// programmed last), verify everything, clear the journal, reset and confirm the keyboard left bootloader mode.
    /// </summary>
    private async Task WriteFirmware(byte[] image, string imagePath, string imageName, WriteMode mode, IProgress<FlashProgress> progress)
    {
        bool written = await Task.Run(() =>
        {
            using var bl = OpenBootloader();
            var chip = CheckChip(bl, Log);
            var target = FirmwareImage.Analyze(image, chip.SramSize);
            if (mode != WriteMode.RestoreBackup && target.Verdict == Compatibility.Incompatible)
                throw new BootloaderException(L.T("La imagen no pasa la comprobación con la RAM real del chip. No se cambió nada.", "The image does not pass the check against the real RAM of the chip. Nothing was changed."));

            var current = ReadVerified(bl, chip, progress, Log);
            var currentAnalysis = FirmwareImage.Analyze(current, chip.SramSize);
            bool blank = FirmwareImage.UsedLength(current) == 0;
            bool looksLikeThisKeyboard = FirmwareImage.IsThisKeyboard(currentAnalysis);
            var journal = FlashJournal.Load();
            byte[]? journalBackup = null, journalTarget = null;
            if (journal is { IsCorrupt: false })
            {
                journalBackup = FlashJournal.ReadVerified(journal.BackupBin, journal.BackupSha256, journal.BackupLength);
                journalTarget = FlashJournal.ReadVerified(journal.TargetBin, journal.TargetSha256, journal.TargetLength);
            }

            // ── What is on the device now? ──
            bool completeJournalImage =
                (journalTarget is not null && Wb32Bootloader.Holds(current, journalTarget)) ||
                (journalBackup is not null && journal is { BackupIsPartial: false } && Wb32Bootloader.Holds(current, journalBackup));
            bool partialOfJournal = journalBackup is not null &&
                (Wb32Bootloader.IsPartialWriteBetween(current, journalBackup, journalTarget ?? journalBackup) ||
                 Wb32Bootloader.IsPartialWriteBetween(current, journalBackup, image));
            bool knownComplete = completeJournalImage || StoredImageIn(current) is not null;

            // ── Identity: is the connected device this keyboard? ──
            if (blank)
            {
                if (!Confirm(L.T("La memoria del dispositivo está vacía, así que no se puede comprobar que sea este teclado. ¿Escribir igualmente?", "The device memory is empty, so it cannot be verified that this is the keyboard. Write anyway?"),
                        L.T("Memoria vacía", "Empty memory"))) throw new OperationCanceledException(L.T("Cancelado. No se cambió nada.", "Cancelled. Nothing was changed."));
            }
            else if (!looksLikeThisKeyboard && !partialOfJournal)
            {
                if (!ConfirmTyped(L.T("La memoria del dispositivo no identifica a este teclado (FFFE:001B / V83P) ni coincide con una escritura registrada. ", "The device memory does not identify this keyboard (FFFE:001B / V83P) nor match a recorded write. ") +
                        L.T("Si es tu H83 con una escritura a medias, puedes continuar. Si es otro dispositivo, cancela.", "If it is your H83 with a half-done write, you can continue. If it is another device, cancel.")))
                    throw new OperationCanceledException(L.T("Cancelado. No se cambió nada.", "Cancelled. Nothing was changed."));
            }

            // ── Backup and journal ──
            // A fresh, trustworthy backup when the flash holds a complete firmware we can vouch for (or, with no journal,
            // one that identifies as this keyboard). Otherwise keep the journal's original backup if it is intact,
            // and store what is there now only as a "possibly incomplete" copy.
            bool freshTrusted = knownComplete || (journal is null && looksLikeThisKeyboard);
            if (freshTrusted || journal is null || journal.IsCorrupt || journalBackup is null)
            {
                var backup = FirmwareStore.Save(current, freshTrusted
                    ? L.T($"Antes de escribir «{imageName}» ({DateTime.Now:dd/MM/yyyy HH:mm})", $"Before writing \"{imageName}\" ({DateTime.Now:dd/MM/yyyy HH:mm})")
                    : L.T($"Contenido antes de escribir «{imageName}» ({DateTime.Now:dd/MM/yyyy HH:mm}, puede estar incompleto)", $"Content before writing \"{imageName}\" ({DateTime.Now:dd/MM/yyyy HH:mm}, may be incomplete)"), "device");
                Log(L.T($"Contenido actual guardado como «{backup.Name}».", $"Current content saved as \"{backup.Name}\"."));
                var previousTarget = journal is { IsCorrupt: false } ? journal : null;
                journal = new FlashJournal
                {
                    BackupBin = backup.BinPath, BackupName = backup.Name, BackupSha256 = backup.Analysis.Sha256, BackupLength = current.Length,
                    BackupIsPartial = !freshTrusted, StartedAt = DateTime.Now,
                };
                if (mode == WriteMode.RestoreBackup && previousTarget is not null)
                {
                    journal.TargetBin = previousTarget.TargetBin; journal.TargetName = previousTarget.TargetName;
                    journal.TargetSha256 = previousTarget.TargetSha256; journal.TargetLength = previousTarget.TargetLength;
                }
            }
            else
            {
                // Keep the journal's original backup for Restore, but still keep a copy of exactly what is there now.
                var now = FirmwareStore.Save(current, L.T($"Contenido antes de reintentar ({DateTime.Now:dd/MM/yyyy HH:mm}, puede estar incompleto)", $"Content before retrying ({DateTime.Now:dd/MM/yyyy HH:mm}, may be incomplete)"), "device");
                Log(L.T($"Contenido actual guardado como «{now.Name}».", $"Current content saved as \"{now.Name}\"."));
            }
            if (mode != WriteMode.RestoreBackup || journal.TargetBin.Length == 0)
            {
                // Keep the user's intended firmware as the target; a restore attempt does not replace it.
                journal.TargetBin = imagePath;
                journal.TargetName = imageName;
                journal.TargetSha256 = FirmwareImage.Sha256Hex(image);
                journal.TargetLength = image.Length;
            }
            journal.LastAttempt = mode == WriteMode.RestoreBackup ? "backup" : "target";
            journal.Error = null;

            // ── Communication check and self-test before anything that matters ──
            bl.Synchronize();
            int keepBelow = Math.Max(Wb32Bootloader.CodeEnd(image), Wb32Bootloader.CodeEnd(current));
            try
            {
                byte erased = bl.SelfTest(current, keepBelow);
                Log(L.T($"Prueba previa correcta (borrar, escribir y leer funcionan; una página borrada se lee como 0x{erased:X2}).", $"Pre-test passed (erase, write and read work; an erased page reads as 0x{erased:X2})."));
            }
            catch (BootloaderException ex) when (mode != WriteMode.Normal && ex.Status is null && ex.Message.StartsWith(L.T("No hay una página libre", "There is no free page")))
            {
                Log(L.T("Sin página libre para la prueba previa; en recuperación se continúa sin ella.", "No free page for the pre-test; in recovery it continues without it."));
            }

            // The plan is computed after the self-test, against what the flash holds now.
            var plan = Wb32Bootloader.PlanWrite(current, image);
            if (plan.Count == 0)
            {
                Log(L.T("El teclado ya tiene exactamente este firmware; no hace falta escribir.", "The keyboard already has exactly this firmware; no write is needed."));
                if (!journal.BackupIsPartial || mode != WriteMode.RestoreBackup) FlashJournal.Clear();
                return false;
            }

            journal.Save();
            Log(L.T($"Escribiendo {plan.Count} páginas (de {chip.FlashSize / Wb32Bootloader.PageSize}) con verificación; la página 0 se borra primero y se escribe al final.", $"Writing {plan.Count} pages (of {chip.FlashSize / Wb32Bootloader.PageSize}) with verification; page 0 is erased first and written last."));
            try
            {
                bl.ApplyPlan(current, plan, progress);
            }
            catch (FlashIncompleteException ex)
            {
                journal.Error = ex.Inner.Message;
                try { journal.Save(); } catch (Exception saveEx) { App.Log(saveEx); }
                throw;
            }
            if (!FlashJournal.Clear()) Log(L.T("No se pudo borrar el registro de escritura; el aviso se podrá descartar con «Comprobar la memoria».", "Could not delete the write journal; the warning can be dismissed with \"Check the memory\"."));
            Log(L.T("Escritura verificada (página a página y lectura completa). Reiniciando el teclado…", "Write verified (page by page and full read-back). Restarting the keyboard…"));
            bl.Reset();
            return true;
        });
        if (written)
        {
            ProgressText.Text = L.T("Firmware escrito y verificado. El teclado se está reiniciando.", "Firmware written and verified. The keyboard is restarting.");
            Message(L.T($"Firmware «{imageName}» escrito en el teclado.", $"Firmware \"{imageName}\" written to the keyboard."));
            await ConfirmLeftBootloader();
        }
        else ProgressText.Text = L.T("Sin cambios.", "No changes.");
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if ((sender as FrameworkElement)?.Tag is not FirmwareEntry entry) return;
            var name = Dialogs.Prompt(Owner, L.T("Renombrar firmware", "Rename firmware"), L.T("Nuevo nombre:", "New name:"), entry.Name);
            if (string.IsNullOrWhiteSpace(name)) return;
            FirmwareStore.Rename(entry, name.Trim());
            RefreshList();
        }
        catch (Exception ex) { MessageBox.Show(Owner, ex.Message, L.T("Renombrar", "Rename"), MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if ((sender as FrameworkElement)?.Tag is not FirmwareEntry entry) return;
            var safe = AppFiles.SafeFileName(entry.Name);
            var dlg = new SaveFileDialog { Filter = "Firmware (*.bin)|*.bin", FileName = $"{safe}.bin" };
            if (dlg.ShowDialog(Owner) != true) return;
            File.Copy(entry.BinPath, dlg.FileName, overwrite: true);
            File.WriteAllText(dlg.FileName + ".sha256", $"{entry.Analysis.Sha256}  {Path.GetFileName(dlg.FileName)}\n");
            Log(L.T($"Copia exportada a {dlg.FileName}", $"Copy exported to {dlg.FileName}"));
        }
        catch (Exception ex) { MessageBox.Show(Owner, ex.Message, L.T("Exportar", "Export"), MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if ((sender as FrameworkElement)?.Tag is not FirmwareEntry entry) return;
            if (FlashJournal.Load() is { } j && (j.IsCorrupt || j.BackupBin == entry.BinPath || j.TargetBin == entry.BinPath))
            {
                MessageBox.Show(Owner, L.T("Hay una escritura sin terminar y este firmware puede hacer falta para recuperarla; no se puede eliminar ahora.", "There is an unfinished write and this firmware may be needed to recover it; it cannot be deleted now."),
                    L.T("Eliminar firmware", "Delete firmware"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var extra = entry.FromDevice && FirmwareStore.List().Count(x => x.FromDevice) == 1
                ? L.T("\n\nEs la única copia leída del teclado: sin ella no podrás volver a este firmware.", "\n\nIt is the only copy read from the keyboard: without it you will not be able to return to this firmware.") : "";
            if (MessageBox.Show(Owner, L.T($"¿Eliminar «{entry.Name}»? Se enviará a la papelera de reciclaje.{extra}", $"Delete \"{entry.Name}\"? It will be sent to the Recycle Bin.{extra}"),
                    L.T("Eliminar firmware", "Delete firmware"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            FirmwareStore.Delete(entry);
            RefreshList();
        }
        catch (Exception ex) { MessageBox.Show(Owner, ex.Message, L.T("Eliminar", "Delete"), MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(FirmwareStore.Folder);
        Process.Start("explorer.exe", FirmwareStore.Folder);
    }

    /// <summary>Shows the compatibility report. With askToKeep, returns whether the user wants to add the file.</summary>
    private bool ShowAnalysis(string title, FirmwareAnalysis a, byte[] image, bool askToKeep)
    {
        var lines = a.Checks.Select(c => (c.Ok ? "✔  " : c.Critical ? "✖  " : "⚠  ") + c.Text);
        var text =
            L.T($"Resultado: {a.VerdictText}\n\n", $"Result: {a.VerdictText}\n\n") + string.Join("\n", lines) +
            L.T($"\n\nTamaño del archivo: {FirmwareImage.FormatSize(a.Size)} · código: {FirmwareImage.FormatSize(FirmwareImage.UsedLength(image))}", $"\n\nFile size: {FirmwareImage.FormatSize(a.Size)} · code: {FirmwareImage.FormatSize(FirmwareImage.UsedLength(image))}") +
            $"\nSHA256: {a.Sha256}";
        var icon = a.Verdict == Compatibility.Compatible ? MessageBoxImage.Information : MessageBoxImage.Warning;
        if (!askToKeep)
        {
            MessageBox.Show(Owner, text, title, MessageBoxButton.OK, icon);
            return false;
        }
        return MessageBox.Show(Owner, text + L.T("\n\n¿Añadirlo a la lista de firmwares?", "\n\nAdd it to the firmware list?"), title, MessageBoxButton.YesNo, icon) == MessageBoxResult.Yes;
    }
}
