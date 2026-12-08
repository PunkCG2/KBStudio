using System.Windows;
using H83Studio.Core;
using System.Windows.Controls;

namespace H83Studio.App;

public static class Dialogs
{
    /// <summary>Minimal text prompt dialog.</summary>
    public static string? Prompt(Window owner, string title, string label, string initial)
    {
        var box = new TextBox { Text = initial, MinWidth = 320, Margin = new Thickness(0, 6, 0, 12) };
        var ok = new Button { Content = L.T("Aceptar", "OK"), IsDefault = true, MinWidth = 90 };
        var cancel = new Button { Content = L.T("Cancelar", "Cancel"), IsCancel = true, MinWidth = 90, Margin = new Thickness(6, 0, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = label });
        panel.Children.Add(box);
        panel.Children.Add(buttons);
        var win = new Window
        {
            Title = title, Content = panel, Owner = owner, SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        ok.Click += (_, _) => win.DialogResult = true;
        win.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return win.ShowDialog() == true ? box.Text : null;
    }
}
