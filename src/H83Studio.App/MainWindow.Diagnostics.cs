using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using H83Studio.Core;
using H83Studio.Core.Ajazz;
using H83Studio.Core.Diagnostics;
using H83Studio.Core.Hid;
using Microsoft.Win32;

namespace H83Studio.App;

public partial class MainWindow
{
    // ───────────────────────── Diagnostics: report, HID trace, detailed log ─────────────────────────

    private TraceWindow? _traceWindow;

    /// <summary>Last AK992 info block (command 0x03), kept on disk so a report can include it with the keyboard unplugged.</summary>
    private static string Ak992InfoCachePath => AppFiles.In("ak992-info.txt");

    /// <summary>Gear menu entries (below language and theme).</summary>
    private void AddDiagnosticsItems(ContextMenu menu)
    {
        menu.Items.Add(new Separator());

        var save = new MenuItem { Header = L.T("Guardar diagnóstico…", "Save diagnostics…") };
        save.Click += (_, _) => SaveDiagnostics();
        menu.Items.Add(save);

        var copy = new MenuItem { Header = L.T("Copiar diagnóstico", "Copy diagnostics") };
        copy.Click += (_, _) => CopyDiagnostics();
        menu.Items.Add(copy);

        var trace = new MenuItem { Header = L.T("Traza HID", "HID trace") };
        trace.Click += (_, _) => ShowTrace();
        menu.Items.Add(trace);

        var detailed = new MenuItem
        {
            Header = L.T("Registro detallado", "Detailed log"), IsCheckable = true, IsChecked = AppSettings.Current.DetailedLog,
            ToolTip = L.T("Añade al registro y a la traza los bytes de cada comando, que pueden incluir el texto de las macros y las teclas pulsadas. Desactívalo al terminar.",
                          "Adds the bytes of each command to the log and the trace; they can include macro text and the keys pressed. Turn it off when done."),
        };
        detailed.Click += (_, _) => SetDetailedLog(detailed.IsChecked);
        menu.Items.Add(detailed);
    }

    private void SetDetailedLog(bool on)
    {
        AppSettings.Current.DetailedLog = on;
        HidTrace.Detailed = on;
        HidTrace.Event("app", TraceKind.Info, on ? L.T("Registro detallado activado", "Detailed log on") : L.T("Registro detallado desactivado", "Detailed log off"));
        if (AppSettings.Save() is { } error) Message(L.T($"No se pudo guardar la preferencia: {error}", $"Could not save the preference: {error}"));
        _traceWindow?.UpdateDetailedNote();
    }

    private void ShowTrace()
    {
        if (_traceWindow is null)
        {
            _traceWindow = new TraceWindow { Owner = this };
            _traceWindow.Closed += (_, _) => _traceWindow = null;
            _traceWindow.Show();
        }
        else
        {
            if (_traceWindow.WindowState == WindowState.Minimized) _traceWindow.WindowState = WindowState.Normal;
            _traceWindow.Activate();
        }
    }

    private void SaveDiagnostics()
    {
        var dialog = new SaveFileDialog
        {
            Title = L.T("Guardar diagnóstico", "Save diagnostics"),
            Filter = L.T("Texto (*.txt)|*.txt", "Text (*.txt)|*.txt"),
            FileName = $"KBStudio-{L.T("diagnostico", "diagnostics")}-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, BuildDiagnostics());
            Message(L.T($"Diagnóstico guardado en {dialog.FileName}.", $"Diagnostics saved to {dialog.FileName}."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message(L.T($"No se pudo guardar el diagnóstico: {ex.Message}", $"Could not save the diagnostics: {ex.Message}"));
        }
    }

    private void CopyDiagnostics()
    {
        try
        {
            Clipboard.SetText(BuildDiagnostics());
            Message(L.T("Diagnóstico copiado al portapapeles.", "Diagnostics copied to the clipboard."));
        }
        catch (ExternalException ex) { Message(L.T($"No se pudo usar el portapapeles: {ex.Message}", $"Could not use the clipboard: {ex.Message}")); }
    }

    /// <summary>Everything a bug report needs, from memory and disk only (no command is sent to a keyboard).</summary>
    private string BuildDiagnostics()
    {
        App.DiagnosticsLog.Flush(); // pending polling counts first, so the log tail is current
        var report = new DiagnosticsReport(DateTime.Now);

        report.Section(L.T("Aplicación", "Application"),
        [
            $"KBStudio {App.Version}",
            L.T($"Sistema: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})", $"System: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})"),
            $".NET: {RuntimeInformation.FrameworkDescription}",
            L.T($"Idioma: {(L.English ? "en" : "es")} · registro detallado: {(HidTrace.Detailed ? "sí" : "no")}", $"Language: {(L.English ? "en" : "es")} · detailed log: {(HidTrace.Detailed ? "yes" : "no")}"),
            L.T($"Otras ventanas de KBStudio abiertas: {(SystemGuard.OtherInstanceRunning() ? "sí" : "no")}", $"Other KBStudio windows open: {(SystemGuard.OtherInstanceRunning() ? "yes" : "no")}"),
            L.T($"Datos: {AppFiles.Root}", $"Data: {AppFiles.Root}"),
        ]);

        var state = _session is not null ? L.T("conectado", "connected")
            : FirmwareView.NeedsAttention ? L.T("modo de carga / escritura pendiente", "bootloader mode / write pending")
            : _ak is not null ? L.T("AK992 conectado", "AK992 connected")
            : _busyShown is { } busy ? L.T($"{busy.Name} abierto en otra ventana", $"{busy.Name} open in another window")
            : L.T("sin teclado", "no keyboard");
        report.Section(L.T("Teclado", "Keyboard"), [L.T($"Estado: {state}", $"State: {state}")]);

        if (_session is { } s)
            report.Section("H83 Pro", DiagnosticsReport.H83Lines(SupportedKeyboard.H83Pro, s.ProtocolVersion, s.LayerCount, s.PerKey));

        var (akRaw, akSource) = Ak992InfoForReport();
        report.Section("AJAZZ AK992", DiagnosticsReport.Ak992Lines(akRaw, akSource));

        report.Section("settings.json", ReadText(AppFiles.In("settings.json")) is { } settings ? TextTail.LastLines(settings, 100) : []);
        report.Section(L.T("error.log (últimas 60 líneas)", "error.log (last 60 lines)"), TextTail.ReadLastLines(App.ErrorLogPath, 60));
        report.Section(L.T("Registro (últimas 200 líneas)", "Log (last 200 lines)"), App.DiagnosticsLog.Log.Tail(200));
        return report.ToString();
    }

    private (byte[]? Raw, string Source) Ak992InfoForReport()
    {
        if (_ak?.Info is { } info) return (info.Raw, L.T("sesión actual", "current session"));
        try
        {
            if (File.Exists(Ak992InfoCachePath))
            {
                var lines = File.ReadAllLines(Ak992InfoCachePath);
                if (lines.Length >= 2) return (Convert.FromHexString(lines[1].Trim()), L.T($"guardado el {lines[0]}", $"saved on {lines[0]}"));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException) { }
        return (null, "");
    }

    /// <summary>Keeps the AK992 info block for later reports (a failure only costs that copy).</summary>
    private static void RememberAk992Info(Ak992Info info)
    {
        try
        {
            Directory.CreateDirectory(AppFiles.Root);
            File.WriteAllText(Ak992InfoCachePath, $"{DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}\n{Convert.ToHexString(info.Raw)}\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string? ReadText(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
}
