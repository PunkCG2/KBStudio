using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using H83Studio.Core;

namespace H83Studio.App;

public partial class MainWindow
{
    // ───────────────────────── Settings: language and theme ─────────────────────────

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = SettingsButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };

        var language = new MenuItem { Header = L.T("Idioma", "Language") };
        foreach (var (code, name) in new[] { ("es", "Español"), ("en", "English") })
        {
            var item = new MenuItem { Header = name, IsCheckable = true, IsChecked = (L.English ? "en" : "es") == code };
            item.Click += (_, _) => ChangeLanguage(code);
            language.Items.Add(item);
        }
        menu.Items.Add(language);

        var theme = new MenuItem { Header = L.T("Tema", "Theme") };
        foreach (var (value, name) in new[]
                 {
                     (AppTheme.System, L.T("Según Windows", "Same as Windows")),
                     (AppTheme.Light, L.T("Claro", "Light")),
                     (AppTheme.Dark, L.T("Oscuro", "Dark")),
                 })
        {
            var item = new MenuItem { Header = name, IsCheckable = true, IsChecked = AppSettings.Current.Theme == value };
            item.Click += (_, _) => ChangeTheme(value);
            theme.Items.Add(item);
        }
        menu.Items.Add(theme);
        AddDiagnosticsItems(menu);

        menu.IsOpen = true;
    }

    private void ChangeTheme(AppTheme theme)
    {
        AppSettings.Current.Theme = theme;
        Theme.Apply(theme);
        if (AppSettings.Save() is { } error) Message(L.T($"No se pudo guardar la preferencia: {error}", $"Could not save the preference: {error}"));
    }

    /// <summary>
    /// Every text is built in the chosen language when it is created, so a new language takes a restart. The restart
    /// waits for any firmware operation (closing the window is refused while one runs).
    /// </summary>
    private void ChangeLanguage(string code)
    {
        if ((L.English ? "en" : "es") == code) return;
        AppSettings.Current.Language = code;
        if (AppSettings.Save() is { } error)
        {
            Message(L.T($"No se pudo guardar la preferencia: {error}", $"Could not save the preference: {error}"));
            return;
        }
        // Asked in the language being chosen, which is the one the user can read.
        bool en = code == "en";
        var answer = MessageBox.Show(this,
            en ? "KBStudio needs to restart to change the language. Restart now?"
               : "KBStudio tiene que reiniciarse para cambiar el idioma. ¿Reiniciar ahora?",
            "KBStudio", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
        {
            Message(en ? "The language will change the next time KBStudio starts." : "El idioma cambiará la próxima vez que abras KBStudio.");
            return;
        }
        if (FirmwareView.IsBusy)
        {
            Message(L.T("Hay una operación de firmware en curso: reinicia la app cuando termine.",
                        "A firmware operation is running: restart the app when it finishes."));
            return;
        }
        var exe = Environment.ProcessPath;
        if (exe is null) return;
        Application.Current.Exit += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false }); }
            catch (Exception ex) { App.Log(ex); }
        };
        Close();
    }
}
