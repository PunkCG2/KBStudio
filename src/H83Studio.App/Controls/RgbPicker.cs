using System.Globalization;
using H83Studio.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using H83Studio.Core.Lighting;

namespace H83Studio.App.Controls;

/// <summary>
/// Colour picker with R, G and B sliders (each with a number box), a hex box and a swatch.
/// The keyboard stores colours as HSV 0-255; <see cref="Hsv"/> converts with the firmware's own formula.
/// </summary>
public sealed class RgbPicker : UserControl
{
    private readonly Slider[] _sliders = new Slider[3];
    private readonly TextBox[] _numbers = new TextBox[3];
    private readonly Border[] _tracks = new Border[3];
    private readonly TextBox _hex;
    private readonly Border _swatch;
    private readonly TextBlock _note;
    private byte _r = 255, _g = 0, _b = 0;
    private bool _updating;

    /// <summary>Raised when the user changes the colour (not when it is set from code).</summary>
    public event EventHandler? ColorPicked;

    public RgbPicker()
    {
        var root = new StackPanel { MinWidth = 220 };

        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        _swatch = new Border { Width = 44, Height = 28, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1) };
        _swatch.SetResourceReference(Border.BorderBrushProperty, "SubtleBorderBrush");
        DockPanel.SetDock(_swatch, Dock.Left);
        top.Children.Add(_swatch);
        _hex = new TextBox { Margin = new Thickness(8, 0, 0, 0), FontFamily = new FontFamily("Consolas"), VerticalContentAlignment = VerticalAlignment.Center, MaxLength = 7, ToolTip = L.T("Color en hexadecimal, por ejemplo #FF8800. Pulsa Enter para aplicarlo.", "Color in hexadecimal, for example #FF8800. Press Enter to apply it.") };
        _hex.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ApplyHex(); e.Handled = true; } };
        _hex.LostKeyboardFocus += (_, _) => ApplyHex();
        top.Children.Add(_hex);
        root.Children.Add(top);

        string[] names = ["R", "G", "B"];
        for (int i = 0; i < 3; i++)
        {
            int channel = i;
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });

            var label = new TextBlock { Text = names[i], VerticalAlignment = VerticalAlignment.Center, Opacity = 0.8 };
            row.Children.Add(label);

            var trackHost = new Grid { Margin = new Thickness(4, 0, 6, 0) };
            _tracks[i] = new Border { Height = 6, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(6, 0, 6, 0) };
            _sliders[i] = new Slider { Minimum = 0, Maximum = 255, SmallChange = 1, LargeChange = 16, IsSnapToTickEnabled = true, TickFrequency = 1, Margin = new Thickness(0, 0, 0, 4) };
            _sliders[i].ValueChanged += (_, _) => { if (!_updating) SetChannel(channel, (byte)_sliders[channel].Value, fromUser: true); };
            trackHost.Children.Add(_tracks[i]);
            trackHost.Children.Add(_sliders[i]);
            Grid.SetColumn(trackHost, 1);
            row.Children.Add(trackHost);

            _numbers[i] = new TextBox { FontFamily = new FontFamily("Consolas"), HorizontalContentAlignment = HorizontalAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center, MaxLength = 3, ToolTip = L.T("0 a 255", "0 to 255") };
            _numbers[i].KeyDown += (_, e) => { if (e.Key == Key.Enter) { ApplyNumber(channel); e.Handled = true; } };
            _numbers[i].LostKeyboardFocus += (_, _) => ApplyNumber(channel);
            Grid.SetColumn(_numbers[i], 2);
            row.Children.Add(_numbers[i]);
            root.Children.Add(row);
        }

        _note = new TextBlock { FontSize = 11, Opacity = 0.65, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0), Visibility = Visibility.Collapsed };
        root.Children.Add(_note);
        Content = root;
        Refresh();
    }

    /// <summary>The colour as typed or chosen by the user.</summary>
    public Color Color
    {
        get => Color.FromRgb(_r, _g, _b);
        set { _r = value.R; _g = value.G; _b = value.B; Refresh(); }
    }

    /// <summary>The colour in the keyboard's HSV (closest the firmware can show). Setting it shows the firmware's RGB.</summary>
    public Hsv Hsv
    {
        get => ColorMath.ToHsv(_r, _g, _b);
        set { (_r, _g, _b) = LedMap.ToRgb(value); Refresh(); }
    }

    private void SetChannel(int channel, byte value, bool fromUser)
    {
        switch (channel) { case 0: _r = value; break; case 1: _g = value; break; default: _b = value; break; }
        Refresh();
        if (fromUser) ColorPicked?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyNumber(int channel)
    {
        if (_updating) return;
        var current = channel switch { 0 => _r, 1 => _g, _ => _b };
        if (int.TryParse(_numbers[channel].Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n is >= 0 and <= 255)
        {
            if (n != current) SetChannel(channel, (byte)n, fromUser: true);
        }
        else Refresh(); // invalid: show the current value again
    }

    private void ApplyHex()
    {
        if (_updating) return;
        if (ColorMath.TryParseHex(_hex.Text, out var r, out var g, out var b))
        {
            if (r == _r && g == _g && b == _b) { Refresh(); return; }
            _r = r; _g = g; _b = b;
            Refresh();
            ColorPicked?.Invoke(this, EventArgs.Empty);
        }
        else Refresh();
    }

    private void Refresh()
    {
        _updating = true;
        try
        {
            byte[] v = [_r, _g, _b];
            for (int i = 0; i < 3; i++)
            {
                _sliders[i].Value = v[i];
                if (!_numbers[i].IsKeyboardFocused) _numbers[i].Text = v[i].ToString(CultureInfo.InvariantCulture);
                var from = (byte[])v.Clone(); from[i] = 0;
                var to = (byte[])v.Clone(); to[i] = 255;
                _tracks[i].Background = new LinearGradientBrush(Color.FromRgb(from[0], from[1], from[2]), Color.FromRgb(to[0], to[1], to[2]), 0);
            }
            if (!_hex.IsKeyboardFocused) _hex.Text = $"#{_r:X2}{_g:X2}{_b:X2}";
            _swatch.Background = new SolidColorBrush(Color);

            // The keyboard stores HSV 0-255: say so when the closest colour it can show differs visibly.
            var (fr, fg, fb) = LedMap.ToRgb(Hsv);
            int diff = Math.Max(Math.Abs(fr - _r), Math.Max(Math.Abs(fg - _g), Math.Abs(fb - _b)));
            _note.Visibility = diff > 6 ? Visibility.Visible : Visibility.Collapsed;
            _note.Text = L.T($"El teclado lo mostrará como #{fr:X2}{fg:X2}{fb:X2} (guarda los colores con menos precisión).", $"The keyboard will show it as #{fr:X2}{fg:X2}{fb:X2} (it stores colors with less precision).");
        }
        finally { _updating = false; }
    }
}
