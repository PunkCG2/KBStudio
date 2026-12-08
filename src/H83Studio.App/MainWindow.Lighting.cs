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
using Microsoft.Win32;

namespace H83Studio.App;

public partial class MainWindow
{
    // ───────────────────────── Lighting ─────────────────────────

    private void PopulateLighting()
    {
        var l = _session?.Lighting;
        LightingTab.IsEnabled = l is not null;
        if (l is null) return;
        _suppressLighting = true;
        RefreshEffectList(l.Effect);
        BrightnessSlider.Value = l.Brightness;
        SpeedSlider.Value = l.Speed;
        EffectColorPicker.Hsv = new Hsv(l.Hue, l.Saturation, l.Brightness);
        _suppressLighting = false;
        UpdateLightingVisibility();
    }

    private bool _syncingBrightness;

    private void Lighting_Changed(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, BrightnessSlider) && !_syncingBrightness && !_suppressLighting && EffectColorPicker is not null)
        {
            var h = EffectColorPicker.Hsv;
            EffectColorPicker.Hsv = h with { V = (byte)BrightnessSlider.Value };
        }
        UpdateLightingVisibility();
        if (_suppressLighting || _session?.Lighting is null) return;
        _lightingSend.Kick(); // debounce slider drags
    }

    /// <summary>
    /// H83 effects that paint their own rainbow (or heat) colours and ignore the chosen colour, per QMK's animation code:
    /// the CYCLE_* family, rainbow chevron, rainbow beacon and typing heatmap. Dual beacon, raindrops, the reactive
    /// effects and multisplash start from the chosen hue, so they keep the colour picker.
    /// </summary>
    private static readonly HashSet<int> H83RainbowEffects = [3, 4, 5, 6, 7, 8, 9, 10, 12, 14];

    /// <summary>H83 effects whose animation does not use the speed setting: solid colour and typing heatmap.</summary>
    private static readonly HashSet<int> H83StillEffects = [1, 14];

    private void UpdateLightingVisibility()
    {
        int effect = EffectBox.SelectedIndex;
        bool knownList = EffectBox.Items.Count == H83EffectNames.Length;
        bool ignoresSpeed = effect == 0 || (knownList && H83StillEffects.Contains(effect));
        SpeedPanel.Visibility = ignoresSpeed ? Visibility.Collapsed : Visibility.Visible;
        bool ignoresColor = effect == 0 || (knownList && H83RainbowEffects.Contains(effect));
        ColorPanel.Visibility = ignoresColor ? Visibility.Collapsed : Visibility.Visible;
        EffectNameBox.IsEnabled = RenameEffectButton.IsEnabled = effect > 0;
        if (!_suppressLighting) EffectNameBox.Text = effect > 0 ? _effectNames.Get(effect) ?? "" : "";
        if (EffectColorPicker is null) return;
        var hsv = EffectColorPicker.Hsv;
        var (cr, cg, cb) = LedMap.ToRgb(hsv);
        ColorPreview.Background = new SolidColorBrush(Color.FromRgb(cr, cg, cb));
        ColorValueText.Text = L.T($"En el teclado: #{cr:X2}{cg:X2}{cb:X2}  ·  H {hsv.H}  S {hsv.S}  V {hsv.V}", $"On the keyboard: #{cr:X2}{cg:X2}{cb:X2}  ·  H {hsv.H}  S {hsv.S}  V {hsv.V}");
    }

    private void ApplyLighting()
    {
        if (_session?.Lighting is null || EffectBox.SelectedIndex < 0) return;
        var hsv = EffectColorPicker.Hsv;
        var state = new RgbMatrixState((byte)BrightnessSlider.Value, (byte)EffectBox.SelectedIndex,
            (byte)SpeedSlider.Value, hsv.H, hsv.S);
        Device(s => s.SetLighting(state));
    }

    // Quick colors as QMK hue/saturation (0-255).
    private static readonly (string Name, byte Hue, byte Sat)[] QuickColors =
    [
        (L.T("Rojo", "Red"), 0, 255), (L.T("Naranja", "Orange"), 21, 255), (L.T("Amarillo", "Yellow"), 43, 255), (L.T("Verde", "Green"), 85, 255), (L.T("Cian", "Cyan"), 128, 255),
        (L.T("Azul", "Blue"), 170, 255), (L.T("Morado", "Purple"), 191, 255), ("Magenta", 213, 255), (L.T("Rosa", "Pink"), 234, 140), (L.T("Blanco", "White"), 0, 0),
    ];

    private void BuildColorSwatches()
    {
        foreach (var (name, hue, sat) in QuickColors)
        {
            var (cr, cg, cb) = LedMap.ToRgb(new Hsv(hue, sat, 255)); // exactly what the keyboard shows
            var c = Color.FromRgb(cr, cg, cb);
            var b = new Button
            {
                Width = 28, Height = 28, Margin = new Thickness(0, 0, 6, 6), ToolTip = name,
                Background = new SolidColorBrush(c),
                Template = SwatchTemplate(),
            };
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) =>
            {
                EffectColorPicker.Hsv = new Hsv(hue, sat, (byte)Math.Max(1, BrightnessSlider.Value));
                Lighting_Changed(b, new RoutedEventArgs());
            };
            ColorSwatches.Children.Add(b);
        }
    }

    private static ControlTemplate SwatchTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetResourceReference(Border.BorderBrushProperty, "SubtleBorderBrush");
        return new ControlTemplate(typeof(Button)) { VisualTree = border };
    }

    /// <summary>Known name when the firmware has exactly the H83 Pro's effect set, otherwise "Efecto N".</summary>
    private static string DefaultEffectName(int i, int count) =>
        count == H83EffectNames.Length && i < H83EffectNames.Length ? H83EffectNames[i] : L.T("Efecto ", "Effect ") + i;

    private void RefreshEffectList(int selected)
    {
        int count = _session?.EffectCount is > 0 and var n ? n : FallbackEffectCount;
        EffectBox.ItemsSource = Enumerable.Range(0, count)
            .Select(i => i == 0 ? L.T("0 · Apagado", "0 · Off") : $"{i} · {_effectNames.Get(i) ?? DefaultEffectName(i, count)}")
            .ToList();
        EffectBox.SelectedIndex = selected < count ? selected : -1;
        EffectCountText.Text = _session?.EffectCount > 0
            ? count == H83EffectNames.Length
                ? L.T($"Tu firmware tiene {count - 1} efectos; los nombres son los de QMK. Puedes renombrarlos si quieres.", $"Your firmware has {count - 1} effects; the names are QMK's. You can rename them if you like.")
                : L.T($"Tu firmware tiene {count - 1} efectos. Ponles nombre para reconocerlos.", $"Your firmware has {count - 1} effects. Name them so you can recognize them.")
            : L.T("No se pudo detectar cuántos efectos tiene el firmware.", "Could not detect how many effects the firmware has.");
        EffectNameBox.Text = selected > 0 ? _effectNames.Get(selected) ?? "" : "";
    }

    private void RenameEffect_Click(object sender, RoutedEventArgs e) => RenameEffect();

    private void EffectNameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) RenameEffect();
    }

    private void RenameEffect()
    {
        int effect = EffectBox.SelectedIndex;
        if (effect <= 0) return;
        _effectNames.Set(effect, EffectNameBox.Text);
        bool was = _suppressLighting;
        _suppressLighting = true;
        RefreshEffectList(effect);
        _suppressLighting = was;
        Message(L.T($"Efecto {effect} renombrado.", $"Effect {effect} renamed."));
    }

    private void SaveLighting_Click(object sender, RoutedEventArgs e)
    {
        ApplyLighting();
        Device(s => s.SaveLighting(), L.T("Iluminación guardada en el teclado.", "Lighting saved to the keyboard."));
    }
}
