using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using H83Studio.Core;
using H83Studio.Core.Lighting;
using H83Studio.Core.Hid;
using H83Studio.Core.Keycodes;
using H83Studio.Core.Layout;
using H83Studio.Core.Via;
using Microsoft.Win32;

namespace H83Studio.App;

public partial class MainWindow
{
    // ───────────────────────── Backup ─────────────────────────

    private void RefreshBackups()
    {
        IReadOnlyList<BackupInfo> items;
        try { items = BackupStore.List(); }
        catch (Exception ex) { App.Log(ex); items = []; } // the window must open whatever is in the folder
        BackupList.ItemsSource = items;
        NoBackupsText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CreateBackup_Click(object sender, RoutedEventArgs e) => CreateBackupFromUi();

    private void BackupNameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) CreateBackupFromUi();
    }

    private void CreateBackupFromUi()
    {
        if (_session is null) return;
        var name = BackupNameBox.Text.Trim();
        var b = NewBackup();
        b.Name = name.Length > 0 ? name : L.T($"Respaldo {DateTime.Now:dd/MM/yyyy HH:mm}", $"Backup {DateTime.Now:dd/MM/yyyy HH:mm}");
        BackupStore.Save(b);
        BackupNameBox.Text = "";
        RefreshBackups();
        Message(L.T($"Respaldo «{b.Name}» creado.", $"Backup “{b.Name}” created."));
    }

    /// <summary>Keyboard backup plus the macro names kept on this PC.</summary>
    private KeyboardBackup NewBackup()
    {
        var b = _session!.CreateBackup();
        b.MacroNames = NameStore.Macros.All.ToDictionary(kv => kv.Key, kv => kv.Value);
        return b;
    }

    private void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || (sender as FrameworkElement)?.Tag is not BackupInfo info) return;
        var backup = BackupStore.TryRead(info.Path);
        if (backup is null) { Message(L.T("No se pudo leer el respaldo.", "Could not read the backup.")); return; }
        ApplyBackup(backup, info.Name);
    }

    private void ApplyBackup(KeyboardBackup backup, string name)
    {
        if (backup.Imported == true)
        {
            // A file from someone else can bind macros that type commands: show what it contains first.
            var lines = backup.Sensitive(_def.Cols);
            var detail = lines.Count == 0 ? L.T("No tiene macros ni teclas especiales.", "It has no macros or special keys.")
                : string.Join("\n", lines.Take(25)) + (lines.Count > 25 ? L.T($"\n… y {lines.Count - 25} más.", $"\n… and {lines.Count - 25} more.") : "");
            if (MessageBox.Show(this,
                    L.T($"«{name}» es un respaldo importado. Revisa lo que hará el teclado antes de aplicarlo:\n\n{detail}\n\n", $"“{name}” is an imported backup. Review what the keyboard will do before applying it:\n\n{detail}\n\n") +
                    L.T("Las macros escriben texto y pulsan teclas por ti: aplica solo respaldos de confianza. ¿Seguir?", "Macros type text and press keys for you: only apply backups you trust. Continue?"),
                    L.T("Respaldo importado", "Imported backup"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
        }
        // A VIA file has no lighting: say so instead of promising it.
        var what = backup.Lighting is null && backup.PerKeyColors is null
            ? L.T($"Se reemplazarán las capas, la perilla y las macros del teclado con «{name}». La iluminación no cambia (el respaldo no la incluye).\n\n", $"The layers, knob and macros of the keyboard will be replaced with “{name}”. The lighting does not change (the backup does not include it).\n\n")
            : L.T($"Se reemplazarán las capas, la perilla, las macros y la iluminación del teclado con «{name}».\n\n", $"The layers, knob, macros and lighting of the keyboard will be replaced with “{name}”.\n\n");
        var answer = MessageBox.Show(this, what +
            L.T("Antes se guardará un respaldo automático de la configuración actual. ¿Continuar?", "An automatic backup of the current settings will be saved first. Continue?"),
            L.T("Restaurar respaldo", "Restore backup"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        var safety = NewBackup();
        safety.Name = L.T($"Automático: antes de restaurar «{name}»", $"Automatic: before restoring “{name}”");
        BackupStore.Save(safety);
        if (Device(s => s.RestoreBackup(backup), L.T($"Respaldo «{name}» aplicado.", $"Backup “{name}” applied.")))
        {
            // Older backups have no names: keep the current ones in that case.
            if (backup.MacroNames is { } names) NameStore.Macros.ReplaceAll(names);
            PopulateFromSession();
        }
        RefreshBackups();
    }

    private void RenameBackup_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not BackupInfo info) return;
        var name = Dialogs.Prompt(this, L.T("Renombrar respaldo", "Rename backup"), L.T("Nuevo nombre:", "New name:"), info.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        try { BackupStore.Rename(info.Path, name.Trim()); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { Message(ex.Message); return; }
        RefreshBackups();
    }

    private void ExportBackup_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not BackupInfo info) return;
        var backup = BackupStore.TryRead(info.Path);
        if (backup is null) { Message(L.T("No se pudo leer el respaldo.", "Could not read the backup.")); return; }
        ExportH83(backup, info.Name);
    }

    /// <summary>Exports the keyboard as it is now, without adding a backup to the list.</summary>
    private void ExportCurrent_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null) return;
        var b = NewBackup();
        b.CreatedAt = DateTime.Now;
        b.Name = $"{SupportedKeyboard.H83Pro.Name} {b.CreatedAt:yyyy-MM-dd HH.mm}";
        ExportH83(b, b.Name);
    }

    /// <summary>Saves a backup as a .kbs file, or as VIA's layout file (layers, knob and macros only).</summary>
    private void ExportH83(KeyboardBackup backup, string name)
    {
        var dlg = new SaveFileDialog
        {
            Filter = L.T("Respaldo de KBStudio (*.kbs)|*.kbs|Archivo de VIA (*.json)|*.json", "KBStudio backup (*.kbs)|*.kbs|VIA file (*.json)|*.json"),
            FileName = $"{AppFiles.SafeFileName(name)}{KbsFile.Extension}",
        };
        if (dlg.ShowDialog(this) != true) return;
        bool via = dlg.FilterIndex == 2;
        try { DurableFile.WriteAllText(dlg.FileName, via ? ViaLayoutFile.Write(backup, _def) : KbsFile.Write(backup)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Message(ex.Message); return; }
        Message(via
            ? L.T($"Archivo de VIA guardado en {dlg.FileName} (capas, perilla y macros; VIA no guarda la iluminación ni los colores por tecla).", $"VIA file saved to {dlg.FileName} (layers, knob and macros; VIA does not keep the lighting or the per-key colors).")
            : L.T($"Copia guardada en {dlg.FileName}", $"Copy saved to {dlg.FileName}"));
    }

    private void DeleteBackup_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not BackupInfo info) return;
        var answer = MessageBox.Show(this, L.T($"¿Eliminar el respaldo «{info.Name}»? Se enviará a la papelera de reciclaje.", $"Delete the backup “{info.Name}”? It will be sent to the Recycle Bin."),
            L.T("Eliminar respaldo", "Delete backup"), MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        AppFiles.Recycle(info.Path);
        RefreshBackups();
        Message(L.T($"Respaldo «{info.Name}» enviado a la papelera.", $"Backup “{info.Name}” sent to the Recycle Bin."));
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = L.T("Respaldos (*.kbs, *.json de KBStudio o de VIA)|*.kbs;*.json|Todos los archivos (*.*)|*.*", "Backups (*.kbs, KBStudio or VIA *.json)|*.kbs;*.json|All files (*.*)|*.*"),
        };
        if (dlg.ShowDialog(this) != true) return;
        KeyboardBackup backup;
        try
        {
            if (new FileInfo(dlg.FileName).Length > KbsFile.MaxBytes) throw new FormatException(L.T("El archivo es demasiado grande para ser un respaldo.", "The file is too large to be a backup."));
            var text = File.ReadAllText(dlg.FileName);
            // A .kbs of any keyboard (another model is refused with its name), VIA's layout file, or an older KBStudio .json.
            if (KbsFile.LooksLikeKbs(text)) backup = KbsFile.ReadH83(text);
            else if (ViaLayoutFile.LooksLikeVia(text)) backup = ViaLayoutFile.Read(text, _def, _catalog);
            else backup = BackupStore.TryRead(dlg.FileName) ?? throw new FormatException(L.T("El archivo no es un respaldo válido.", "The file is not a valid backup."));
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            Message(ex.Message);
            MessageBox.Show(this, ex.Message, L.T("Importar respaldo", "Import backup"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        backup.Imported = true;
        backup.Name ??= Path.GetFileNameWithoutExtension(dlg.FileName);
        backup.CreatedAt ??= File.GetLastWriteTime(dlg.FileName);
        BackupStore.Save(backup);
        RefreshBackups();
        Message(L.T($"Respaldo «{backup.Name}» añadido a la lista. Pulsa Restaurar para aplicarlo.", $"Backup “{backup.Name}” added to the list. Click Restore to apply it."));
    }

    private void OpenBackupFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(BackupStore.Folder);
        System.Diagnostics.Process.Start("explorer.exe", BackupStore.Folder);
    }
}
