using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using H83Studio.Core;
using H83Studio.Core.Macros;
using Microsoft.Win32;

namespace H83Studio.App.Controls;

/// <summary>
/// The macro library window: pick a saved macro to replace or extend the current one, delete entries, and export or
/// import .kbmacros files. Entries the target keyboard cannot run are shown with the reason and cannot be inserted.
/// </summary>
public static class MacroLibraryDialog
{
    /// <summary>The chosen macro text and whether to append it (false = replace), or null when closed.</summary>
    public static (string Text, bool Append)? Show(Window owner, MacroLibrary library, Func<string, string?> check, Action<string> message)
    {
        (string, bool)? result = null;

        var list = new ListBox { SelectionMode = SelectionMode.Extended, MinHeight = 260, MaxHeight = 420, Width = 260 };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        var preview = new TextBox
        {
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), MinHeight = 120,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        var problem = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Foreground = Brushes.OrangeRed, Visibility = Visibility.Collapsed };
        var replace = new Button { Content = L.T("Reemplazar la macro", "Replace the macro"), MinWidth = 150, Margin = new Thickness(0, 0, 6, 0),
            ToolTip = L.T("Cambia los bloques de la macro actual por los de esta", "Replaces the current macro's blocks with this one's") };
        var append = new Button { Content = L.T("Añadir al final", "Append"), MinWidth = 120,
            ToolTip = L.T("Añade los bloques de esta macro al final de la actual", "Adds this macro's blocks at the end of the current one") };
        var delete = new Button { Content = L.T("Borrar", "Delete"), MinWidth = 80, Margin = new Thickness(0, 0, 6, 0) };
        var export = new Button { Content = L.T("Exportar…", "Export…"), MinWidth = 90, Margin = new Thickness(0, 0, 6, 0),
            ToolTip = L.T($"Guarda las macros seleccionadas (o todas si no hay ninguna) en un archivo {MacroLibrary.FileExtension}", $"Saves the selected macros (or all if none is selected) to a {MacroLibrary.FileExtension} file") };
        var import = new Button { Content = L.T("Importar…", "Import…"), MinWidth = 90, Margin = new Thickness(0, 0, 6, 0),
            ToolTip = L.T($"Añade a la biblioteca las macros de un archivo {MacroLibrary.FileExtension}", $"Adds the macros of a {MacroLibrary.FileExtension} file to the library") };
        var close = new Button { Content = L.T("Cerrar", "Close"), IsCancel = true, MinWidth = 90 };

        var win = new Window
        {
            Title = L.T("Biblioteca de macros", "Macro library"), Owner = owner, SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };

        MacroLibraryEntry? Selected() => list.SelectedItems.Count == 1 ? (MacroLibraryEntry)((ListBoxItem)list.SelectedItem).Tag : null;

        bool Persist()
        {
            try { MacroLibraryStore.Save(library); return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(win, L.T($"No se pudo guardar la biblioteca: {ex.Message}", $"Could not save the library: {ex.Message}"),
                    L.T("Biblioteca de macros", "Macro library"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }

        void Fill()
        {
            list.Items.Clear();
            foreach (var e in library.Entries)
            {
                var row = new StackPanel { Margin = new Thickness(0, 2, 0, 2) };
                row.Children.Add(new TextBlock { Text = e.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
                var reason = check(e.Text);
                row.Children.Add(new TextBlock
                {
                    Text = reason is null ? (e.UsesMouse ? L.T("usa el ratón", "uses the mouse") : MacroSteps.ToText(MacroSteps.Parse(e.Text)))
                                          : L.T("⚠ no compatible con este teclado", "⚠ not compatible with this keyboard"),
                    FontSize = 11, Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis,
                });
                list.Items.Add(new ListBoxItem { Content = row, Tag = e, ToolTip = e.Name });
            }
            if (list.Items.Count > 0) list.SelectedIndex = 0;
            Update();
        }

        void Update()
        {
            var e = Selected();
            var reason = e is null ? null : check(e.Text);
            preview.Text = e?.Text ?? (list.SelectedItems.Count > 1
                ? L.T($"{list.SelectedItems.Count} macros seleccionadas.", $"{list.SelectedItems.Count} macros selected.")
                : library.Entries.Count == 0
                    ? L.T("La biblioteca está vacía. Usa «Guardar en la biblioteca» en el editor, o importa un archivo.", "The library is empty. Use \"Save to library\" in the editor, or import a file.")
                    : "");
            problem.Text = reason is null ? "" : L.T($"Este teclado no puede ejecutar esta macro: {reason}", $"This keyboard cannot run this macro: {reason}");
            problem.Visibility = reason is null ? Visibility.Collapsed : Visibility.Visible;
            replace.IsEnabled = append.IsEnabled = e is not null && reason is null;
            delete.IsEnabled = list.SelectedItems.Count > 0;
            export.IsEnabled = library.Entries.Count > 0;
        }

        list.SelectionChanged += (_, _) => Update();
        replace.Click += (_, _) => { if (Selected() is { } e) { result = (e.Text, false); win.DialogResult = true; } };
        append.Click += (_, _) => { if (Selected() is { } e) { result = (e.Text, true); win.DialogResult = true; } };
        list.MouseDoubleClick += (_, _) => { if (append.IsEnabled && Selected() is { } e) { result = (e.Text, true); win.DialogResult = true; } };

        delete.Click += (_, _) =>
        {
            var names = list.SelectedItems.Cast<ListBoxItem>().Select(i => ((MacroLibraryEntry)i.Tag).Name).ToList();
            if (names.Count == 0) return;
            var question = names.Count == 1
                ? L.T($"¿Borrar «{names[0]}» de la biblioteca?", $"Delete \"{names[0]}\" from the library?")
                : L.T($"¿Borrar {names.Count} macros de la biblioteca?", $"Delete {names.Count} macros from the library?");
            if (MessageBox.Show(win, question, L.T("Biblioteca de macros", "Macro library"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            var backup = library.Entries.ToList();
            foreach (var n in names) library.Remove(n);
            if (!Persist()) library = new MacroLibrary(backup);
            Fill();
        };

        export.Click += (_, _) =>
        {
            var entries = list.SelectedItems.Count > 0
                ? list.SelectedItems.Cast<ListBoxItem>().Select(i => (MacroLibraryEntry)i.Tag).ToList()
                : library.Entries.ToList();
            var dlg = new SaveFileDialog
            {
                Filter = L.T($"Macros de KBStudio (*{MacroLibrary.FileExtension})|*{MacroLibrary.FileExtension}", $"KBStudio macros (*{MacroLibrary.FileExtension})|*{MacroLibrary.FileExtension}"),
                FileName = AppFiles.SafeFileName(entries.Count == 1 ? entries[0].Name : L.T("macros", "macros")) + MacroLibrary.FileExtension,
            };
            if (dlg.ShowDialog(win) != true) return;
            try
            {
                DurableFile.WriteAllText(dlg.FileName, MacroLibrary.Serialize(entries));
                message(L.T($"{entries.Count} macro(s) exportada(s) a {dlg.FileName}.", $"{entries.Count} macro(s) exported to {dlg.FileName}."));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(win, ex.Message, L.T("Exportar macros", "Export macros"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };

        import.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog
            {
                Filter = L.T($"Macros de KBStudio (*{MacroLibrary.FileExtension})|*{MacroLibrary.FileExtension}|Todos los archivos (*.*)|*.*",
                             $"KBStudio macros (*{MacroLibrary.FileExtension})|*{MacroLibrary.FileExtension}|All files (*.*)|*.*"),
            };
            if (dlg.ShowDialog(win) != true) return;
            List<MacroLibraryEntry> entries;
            try { entries = MacroLibrary.Deserialize(File.ReadAllText(dlg.FileName)); }
            catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(win, ex.Message, L.T("Importar macros", "Import macros"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var backup = library.Entries.ToList();
            int added = library.Import(entries);
            if (added > 0 && !Persist())
            {
                library = new MacroLibrary(backup);
                added = 0;
            }
            Fill();
            int incompatible = entries.Count(e => check(e.Text) is not null);
            message(L.T($"{added} macro(s) importada(s) de {entries.Count}." + (incompatible > 0 ? $" {incompatible} no se pueden usar en este teclado." : ""),
                        $"{added} of {entries.Count} macro(s) imported." + (incompatible > 0 ? $" {incompatible} cannot be used on this keyboard." : "")));
        };

        var right = new DockPanel { Margin = new Thickness(12, 0, 0, 0), Width = 360 };
        var insertRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        insertRow.Children.Add(replace); insertRow.Children.Add(append);
        DockPanel.SetDock(insertRow, Dock.Bottom);
        DockPanel.SetDock(problem, Dock.Bottom);
        right.Children.Add(insertRow);
        right.Children.Add(problem);
        right.Children.Add(preview);

        var top = new DockPanel();
        DockPanel.SetDock(list, Dock.Left);
        top.Children.Add(list);
        top.Children.Add(right);

        var bottom = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(close, Dock.Right);
        bottom.Children.Add(close);
        var manage = new StackPanel { Orientation = Orientation.Horizontal };
        manage.Children.Add(delete); manage.Children.Add(export); manage.Children.Add(import);
        bottom.Children.Add(manage);

        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(top);
        root.Children.Add(bottom);
        win.Content = root;

        Fill();
        return win.ShowDialog() == true ? result : null;
    }
}
