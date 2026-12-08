using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using H83Studio.Core;
using H83Studio.Core.Ajazz;
using H83Studio.Core.Hid;
using Microsoft.Win32;

namespace H83Studio.App.Controls;

/// <summary>
/// Backup tab of the AK992: named snapshots in <see cref="Ak992BackupStore"/>, export/import as .kbs. Reading and
/// writing the keyboard is left to the window (<see cref="Capture"/> / <see cref="Apply"/>), which owns the device and
/// the other tabs.
/// </summary>
public partial class Ak992BackupPanel : UserControl
{
    /// <summary>Reads the current state (app copies + live lighting and colours), or null when it failed (already reported).</summary>
    public Func<Task<Ak992Backup?>>? Capture { get; set; }
    /// <summary>Writes a snapshot to the keyboard (after the panel's confirmations). True on success.</summary>
    public Func<Ak992Backup, string, Task<bool>>? Apply { get; set; }
    public event Action<string>? Message;

    private bool _busy;

    public Ak992BackupPanel()
    {
        InitializeComponent();
        Refresh();
    }

    private Window Owner => Window.GetWindow(this)!;

    public void Refresh()
    {
        IReadOnlyList<BackupInfo> items;
        try { items = Ak992BackupStore.List(); }
        catch (Exception ex) { App.Log(ex); items = []; }
        BackupList.ItemsSource = items;
        EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Runs one device operation at a time, with the panel disabled meanwhile.</summary>
    private async Task Run(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        IsEnabled = false;
        try { await action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Message?.Invoke(ex.Message); }
        catch (Exception ex)
        {
            // The click handlers discard this task: without this, any other failure would vanish without a trace.
            App.Log(ex);
            Message?.Invoke(ex.Message);
            MessageBox.Show(Owner, ex.Message, L.T("Respaldo", "Backup"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _busy = false;
            IsEnabled = true;
        }
    }

    private void Create_Click(object sender, RoutedEventArgs e) => _ = Create();

    private void NameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) _ = Create();
    }

    private Task Create() => Run(async () =>
    {
        if (Capture is null || await Capture() is not { } b) return;
        var name = NameBox.Text.Trim();
        b.Name = name.Length > 0 ? name : L.T($"Respaldo {DateTime.Now:dd/MM/yyyy HH:mm}", $"Backup {DateTime.Now:dd/MM/yyyy HH:mm}");
        Ak992BackupStore.Save(b);
        NameBox.Text = "";
        Refresh();
        Message?.Invoke(L.T($"Respaldo «{b.Name}» creado.", $"Backup “{b.Name}” created."));
    });

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not BackupInfo info) return;
        _ = Run(async () =>
        {
            var backup = Ak992BackupStore.TryRead(info.Path);
            if (backup is null) { Message?.Invoke(L.T("No se pudo leer el respaldo.", "Could not read the backup.")); return; }
            await Restore(backup, info.Name);
        });
    }

    private async Task Restore(Ak992Backup backup, string name)
    {
        if (Capture is null || Apply is null) return;
        if (backup.Imported == true)
        {
            // A file from someone else can bind macros that type commands: show what it contains first.
            var lines = backup.Sensitive();
            var detail = lines.Count == 0 ? L.T("No tiene macros ni teclas especiales.", "It has no macros or special keys.")
                : string.Join("\n", lines.Take(25)) + (lines.Count > 25 ? L.T($"\n… y {lines.Count - 25} más.", $"\n… and {lines.Count - 25} more.") : "");
            if (MessageBox.Show(Owner,
                    L.T($"«{name}» es un respaldo importado. Revisa lo que hará el teclado antes de aplicarlo:\n\n{detail}\n\n", $"“{name}” is an imported backup. Review what the keyboard will do before applying it:\n\n{detail}\n\n") +
                    L.T("Las macros escriben texto y pulsan teclas por ti: aplica solo respaldos de confianza. ¿Seguir?", "Macros type text and press keys for you: only apply backups you trust. Continue?"),
                    L.T("Respaldo importado", "Imported backup"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
        }
        var answer = MessageBox.Show(Owner,
            L.T($"Se reemplazarán las teclas, las macros, la iluminación y los colores por tecla del AK992 con «{name}».\n\n", $"The keys, macros, lighting and per-key colors of the AK992 will be replaced with “{name}”.\n\n") +
            L.T("Antes se guardará un respaldo automático de la configuración actual. ¿Continuar?", "An automatic backup of the current settings will be saved first. Continue?"),
            L.T("Restaurar respaldo", "Restore backup"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        if (await Capture() is not { } safety) return; // the keyboard could not be read: do not write without a way back
        safety.Name = L.T($"Automático: antes de restaurar «{name}»", $"Automatic: before restoring “{name}”");
        Ak992BackupStore.Save(safety);
        Refresh();
        if (await Apply(backup, name)) Message?.Invoke(L.T($"Respaldo «{name}» aplicado.", $"Backup “{name}” applied."));
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not BackupInfo info) return;
        var name = Dialogs.Prompt(Owner, L.T("Renombrar respaldo", "Rename backup"), L.T("Nuevo nombre:", "New name:"), info.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        try { Ak992BackupStore.Rename(info.Path, name.Trim()); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { Message?.Invoke(ex.Message); return; }
        Refresh();
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not BackupInfo info) return;
        var backup = Ak992BackupStore.TryRead(info.Path);
        if (backup is null) { Message?.Invoke(L.T("No se pudo leer el respaldo.", "Could not read the backup.")); return; }
        Export(backup, info.Name);
    }

    private void ExportCurrent_Click(object sender, RoutedEventArgs e) => _ = Run(async () =>
    {
        if (Capture is null || await Capture() is not { } b) return;
        b.CreatedAt = DateTime.Now;
        b.Name = $"{SupportedKeyboard.Ak992.Name} {b.CreatedAt:yyyy-MM-dd HH.mm}";
        Export(b, b.Name);
    });

    private void Export(Ak992Backup backup, string name)
    {
        var dlg = new SaveFileDialog
        {
            Filter = L.T("Respaldo de KBStudio (*.kbs)|*.kbs", "KBStudio backup (*.kbs)|*.kbs"),
            FileName = $"{AppFiles.SafeFileName(name)}{KbsFile.Extension}",
        };
        if (dlg.ShowDialog(Owner) != true) return;
        try { DurableFile.WriteAllText(dlg.FileName, KbsFile.Write(backup)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Message?.Invoke(ex.Message); return; }
        Message?.Invoke(L.T($"Copia guardada en {dlg.FileName}", $"Copy saved to {dlg.FileName}"));
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not BackupInfo info) return;
        var answer = MessageBox.Show(Owner, L.T($"¿Eliminar el respaldo «{info.Name}»? Se enviará a la papelera de reciclaje.", $"Delete the backup “{info.Name}”? It will be sent to the Recycle Bin."),
            L.T("Eliminar respaldo", "Delete backup"), MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        AppFiles.Recycle(info.Path);
        Refresh();
        Message?.Invoke(L.T($"Respaldo «{info.Name}» enviado a la papelera.", $"Backup “{info.Name}” sent to the Recycle Bin."));
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = L.T("Respaldo de KBStudio (*.kbs)|*.kbs|Todos los archivos (*.*)|*.*", "KBStudio backup (*.kbs)|*.kbs|All files (*.*)|*.*"),
        };
        if (dlg.ShowDialog(Owner) != true) return;
        Ak992Backup backup;
        try
        {
            if (new FileInfo(dlg.FileName).Length > KbsFile.MaxBytes) throw new FormatException(L.T("El archivo es demasiado grande para ser un respaldo.", "The file is too large to be a backup."));
            backup = KbsFile.ReadAk992(File.ReadAllText(dlg.FileName)); // a file for the H83 is refused with its name
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            Message?.Invoke(ex.Message);
            MessageBox.Show(Owner, ex.Message, L.T("Importar respaldo", "Import backup"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        backup.Imported = true;
        backup.Name ??= Path.GetFileNameWithoutExtension(dlg.FileName);
        backup.CreatedAt ??= File.GetLastWriteTime(dlg.FileName);
        try { Ak992BackupStore.Save(backup); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Message?.Invoke(ex.Message); return; }
        Refresh();
        Message?.Invoke(L.T($"Respaldo «{backup.Name}» añadido a la lista. Pulsa Restaurar para aplicarlo.", $"Backup “{backup.Name}” added to the list. Click Restore to apply it."));
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Ak992BackupStore.Folder);
        System.Diagnostics.Process.Start("explorer.exe", Ak992BackupStore.Folder);
    }
}
