using System.IO;
using H83Studio.Core;
using H83Studio.Core.Ajazz;
using H83Studio.App.Controls;

namespace H83Studio.App;

public partial class MainWindow
{
    // ───────────────────────── AK992 backup ─────────────────────────

    private void SetUpAk992Backup()
    {
        Ak992BackupView.Message += Message;
        Ak992BackupView.Capture = CaptureAk992;
        Ak992BackupView.Apply = ApplyAk992Backup;
    }

    private void Ak992DeviceLost(Exception ex)
    {
        DropAk992(L.T("Se perdió la comunicación con el AK992.", "Lost communication with the AK992."));
        Message(ex.Message);
        _devicesChanged = true;
        UpdateShell();
    }

    /// <summary>The app's keymap and macro copies, plus the lighting and colour groups read live (0x05 / 0x0A).</summary>
    private async Task<Ak992Backup?> CaptureAk992()
    {
        if (_ak is not { } dev || Ak992Keys.Current is not { } keymap)
        {
            Message(L.T("No se pudo leer el AK992: vuelve a conectarlo e inténtalo de nuevo.", "Could not read the AK992: reconnect it and try again."));
            return null;
        }
        var macros = Ak992MacroStore.Load();
        try
        {
            var b = await Task.Run(() => Ak992Backup.Capture(dev, keymap, macros));
            b.MacroNames = NameStore.Ak992Macros.All.ToDictionary(kv => kv.Key, kv => kv.Value);
            return b;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or ObjectDisposedException or AggregateException)
        {
            Ak992DeviceLost(ex);
            return null;
        }
    }

    /// <summary>Writes a snapshot, then updates the app's copies and reloads every AK992 tab from the result.</summary>
    private async Task<bool> ApplyAk992Backup(Ak992Backup backup, string name)
    {
        if (_ak is not { } dev || Ak992Keys.Factory is not { } factory) return false;
        Ak992RestorePlan plan;
        try { plan = backup.Prepare(_catalog, _akMacroBytes); }
        catch (FormatException ex)
        {
            Message(ex.Message);
            System.Windows.MessageBox.Show(this, ex.Message, L.T("Restaurar respaldo", "Restore backup"), System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
            return false;
        }

        Ak992Tabs.IsEnabled = false;
        Message(L.T($"Restaurando «{name}»…", $"Restoring “{name}”…"));
        try
        {
            await Task.Run(() => Ak992Backup.Restore(dev, plan));
            try
            {
                Ak992Store.SaveKeymap(plan.Keymap);
                Ak992MacroStore.Save(plan.Macros);
                // Older snapshots have no names: keep the current ones in that case.
                if (backup.MacroNames is { } names) NameStore.Ak992Macros.ReplaceAll(names);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Message(L.T($"Escrito en el teclado, pero no se pudo guardar la copia local: {ex.Message}", $"Written to the keyboard, but the local copy could not be saved: {ex.Message}"));
            }

            // Show what the keyboard now holds: lighting and colours are read back, keys and macros come from the copies.
            var (light, colors) = await Task.Run(() => (Ak992LightingPanel.ReadFrom(dev), Ak992ColorsPanel.ReadFrom(dev)));
            Ak992Keys.Load(dev, factory, plan.Keymap);
            Ak992Colors.Load(dev, colors, light.Lighting.CustomGroup);
            Ak992Light.Load(dev, light.Profile, light.Lighting);
            Ak992MacroEditor.Load(_catalog, plan.Macros, _akMacroBytes, Ak992MacroBytes);
            _akMacrosSaved = [.. plan.Macros];
            Ak992Keys.RefreshMacroNames();
            // The earlier undo steps were recorded against what the restore replaced: start a new history (the connect
            // snapshot stays, so "revert all" can still go back past the restore).
            _akUndo.Clear();
            UpdateUndoUi();
            return true;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or ObjectDisposedException or AggregateException)
        {
            Ak992DeviceLost(ex);
            return false;
        }
        finally
        {
            Ak992Tabs.IsEnabled = true;
            Ak992BackupView.Refresh();
        }
    }
}
