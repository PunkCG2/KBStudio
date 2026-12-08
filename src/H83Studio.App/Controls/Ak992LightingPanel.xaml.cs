using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using H83Studio.Core;
using H83Studio.Core.Ajazz;

namespace H83Studio.App.Controls;

/// <summary>General lighting of the AJAZZ AK992: effect, brightness, speed, direction and colour.</summary>
public partial class Ak992LightingPanel : UserControl
{
    // Colours of the official app's quick palette.
    private static readonly string[] Quick =
        ["#FF0000", "#FF7200", "#FFF005", "#00D70F", "#0099FF", "#3153FF", "#5E01D2", "#FF16A9", "#FFFFFF"];

    private readonly Debouncer _send;
    private Ak992Device? _device;
    private int _profile;
    private Ak992Lighting? _lighting;
    private bool _loading;
    private bool _busy;
    private bool _pending;

    public event Action<string>? Message;
    public event Action<Exception>? DeviceFailed;

    /// <summary>Raised after "Read status" (null when the keyboard refused or did not answer 0x1A).</summary>
    public event Action<Ak992Status?>? StatusRead;

    private bool _systemChanged;

    public Ak992LightingPanel()
    {
        InitializeComponent();
        _send = new Debouncer(250, () => _ = Send());
        BrightnessSlider.ValueChanged += (_, _) => BrightnessLabel.Text = L.T($"Brillo: {BrightnessSlider.Value:0} de 4", $"Brightness: {BrightnessSlider.Value:0} of 4");
        SpeedSlider.ValueChanged += (_, _) => SpeedLabel.Text = L.T($"Velocidad: {SpeedSlider.Value:0} de 4", $"Speed: {SpeedSlider.Value:0} of 4");
        BrightnessLabel.Text = L.T($"Brillo: {BrightnessSlider.Value:0} de 4", $"Brightness: {BrightnessSlider.Value:0} of 4");
        SpeedLabel.Text = L.T($"Velocidad: {SpeedSlider.Value:0} de 4", $"Speed: {SpeedSlider.Value:0} of 4");
        foreach (var (mode, name) in Ak992Lighting.Effects) EffectBox.Items.Add(new ComboBoxItem { Content = name, Tag = mode });
        foreach (var hex in Quick)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var b = new Button
            {
                Width = 26, Height = 26, Margin = new Thickness(0, 0, 6, 6), Background = new SolidColorBrush(color),
                BorderThickness = new Thickness(1), ToolTip = hex,
            };
            b.SetResourceReference(BorderBrushProperty, "SubtleBorderBrush");
            b.Click += (_, _) => { ColorPicker.Color = color; Control_Changed(b, new RoutedEventArgs()); };
            Swatches.Children.Add(b);
        }
        ColorPicker.ColorPicked += (_, _) => Control_Changed(ColorPicker, new RoutedEventArgs());
    }

    /// <summary>Reads the active profile's lighting from the keyboard (on the caller's thread).</summary>
    public static (int Profile, Ak992Lighting Lighting) ReadFrom(Ak992Device device)
    {
        int profile = device.ReadActiveProfile();
        return (profile, device.ReadLighting(profile));
    }

    public void Load(Ak992Device device, int profile, Ak992Lighting lighting)
    {
        _device = device;
        _profile = profile;
        _lighting = lighting;
        _previousMode = null;
        Show();
        ModeChanged?.Invoke();
    }

    public void Unload() => _device = null;

    private byte? _previousMode;
    private bool _reenterCustomMode;

    /// <summary>Raised whenever the effect or group shown here changes (from the app or after a reload).</summary>
    public event Action? ModeChanged;

    /// <summary>Switches to the per-key colours effect with the given group (what Fn+1/2/3 does) and sends it.</summary>
    public void ShowCustomGroup(int group)
    {
        if (_lighting is not { } l || IsShowingGroup(group)) return;
        // Already in per-key mode: the firmware keeps showing the old group when only the group byte changes
        // (verified 2026-12-06), but it loads the group when it enters the mode. So step out and back in.
        if (l.Mode == Ak992Lighting.CustomColorsMode) _reenterCustomMode = true;
        else _previousMode = l.Mode;
        l.Mode = Ak992Lighting.CustomColorsMode;
        l.CustomGroup = group;
        Show();
        _send.Kick();
        ModeChanged?.Invoke();
    }

    public bool IsShowingGroup(int group) =>
        _lighting is { } l && l.Mode == Ak992Lighting.CustomColorsMode && l.CustomGroup == group;

    public byte CurrentMode => _lighting?.Mode ?? 6;

    public bool ShowsCustomColors => _lighting?.Mode == Ak992Lighting.CustomColorsMode;

    /// <summary>Effect to go back to from per-key colours: the one used before, or static.</summary>
    public byte PreviousMode => _previousMode is byte m && m != Ak992Lighting.CustomColorsMode ? m : (byte)6;

    public void RestorePreviousEffect()
    {
        if (_lighting is not { } l || !ShowsCustomColors) return;
        l.Mode = PreviousMode;
        Show();
        _send.Kick();
        ModeChanged?.Invoke();
    }

    /// <summary>Group the keyboard shows in per-key colours mode.</summary>
    public int CustomGroup => _lighting?.CustomGroup ?? 0;

    private void Show()
    {
        if (_lighting is not { } l) return;
        _loading = true;
        try
        {
            var item = EffectBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (byte)i.Tag == l.Mode);
            if (item is null)
            {
                // A mode the list does not know (e.g. the host-driven 0xFE): show it without offering it.
                item = new ComboBoxItem { Content = Ak992Lighting.EffectName(l.Mode), Tag = l.Mode };
                EffectBox.Items.Add(item);
            }
            EffectBox.SelectedItem = item;
            BrightnessSlider.Value = l.Brightness;
            SpeedSlider.Value = l.Speed;
            (l.Direction == 0 ? DirectionA : DirectionB).IsChecked = true;
            MulticolorBox.IsChecked = l.Multicolor;
            // null (a value other than 0/1) shows as half-checked: undetermined, and left as read until the user clicks.
            WinLockBox.IsChecked = l.WinLock;
            MacModeBox.IsChecked = l.MacMode;
            var (r, g, b) = l.Color;
            ColorPicker.Color = Color.FromRgb(r, g, b);
            UpdatePreview();
        }
        finally { _loading = false; }
    }

    private void UpdatePreview()
    {
        ColorPreview.Background = MulticolorBox.IsChecked == true
            ? new LinearGradientBrush(new GradientStopCollection
            {
                new(Colors.Red, 0), new(Colors.Yellow, 0.25), new(Colors.Lime, 0.5), new(Colors.DodgerBlue, 0.75), new(Colors.Magenta, 1),
            }, 0)
            : new SolidColorBrush(ColorPicker.Color);
        // Same rules as the official app (per-mode table at 0x418190): some effects bring their own colours, and then
        // neither the colour nor the rainbow option does anything.
        byte? mode = EffectBox.SelectedItem is ComboBoxItem { Tag: byte m } ? m : null;
        bool ownColors = mode is byte m1 && Ak992Lighting.IgnoresColor(m1);
        SpeedPanel.Visibility = mode is byte m2 && !Ak992Lighting.UsesSpeed(m2) ? Visibility.Collapsed : Visibility.Visible;
        DirectionPanel.Visibility = mode is byte m3 && !Ak992Lighting.UsesDirection(m3) ? Visibility.Collapsed : Visibility.Visible;
        MulticolorBox.Visibility = ownColors ? Visibility.Collapsed : Visibility.Visible;
        ColorPanel.Visibility = ownColors || MulticolorBox.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Control_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || _lighting is not { } l || EffectBox.SelectedItem is not ComboBoxItem item) return;
        if (l.Mode != Ak992Lighting.CustomColorsMode && (byte)item.Tag == Ak992Lighting.CustomColorsMode) _previousMode = l.Mode;
        l.Mode = (byte)item.Tag;
        l.Brightness = (int)BrightnessSlider.Value;
        l.Speed = (int)SpeedSlider.Value;
        l.Direction = (byte)(DirectionB.IsChecked == true ? 1 : 0);
        l.Multicolor = MulticolorBox.IsChecked == true;
        var c = ColorPicker.Color;
        l.Color = (c.R, c.G, c.B);
        UpdatePreview();
        _send.Kick();
        ModeChanged?.Invoke();
    }

    /// <summary>
    /// Win lock / Mac mode changed by the user. They travel in the same record as the lighting, so they use the same
    /// debounced 01/06/02 write; only bytes 0x15 and 0x1B change (see <see cref="Ak992Lighting.WinLock"/>).
    /// </summary>
    private void System_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || _lighting is not { } l) return;
        // A click on a half-checked box gives false or true: from then on the byte is written with 0 or 1.
        if (sender == WinLockBox) l.WinLock = WinLockBox.IsChecked;
        else if (sender == MacModeBox) l.MacMode = MacModeBox.IsChecked;
        else return;
        _systemChanged = true;
        _send.Kick();
    }

    private static string FlagText(bool? on) => on switch { true => L.T("sí", "on"), false => L.T("no", "off"), null => "?" };

    /// <summary>Reads the experimental status record (0x1A) and shows its raw bytes. Failures are shown, never fatal.</summary>
    private async void ReadStatus_Click(object sender, RoutedEventArgs e)
    {
        if (_device is not { } dev) return;
        Ak992Status? status = null;
        try
        {
            status = await Task.Run(dev.ReadStatus);
            StatusHexText.Text = status.Hex;
            StatusHexText.ToolTip = status.BatteryPercent is int pct
                ? L.T($"Byte 4 = {pct}: posible batería en % (sin verificar)", $"Byte 4 = {pct}: possibly the battery in % (unverified)")
                : L.T("Byte 4 fuera de 0-100: no parece un porcentaje", "Byte 4 outside 0-100: does not look like a percentage");
        }
        catch (Exception ex)
        {
            // The meaning (and support) of 0x1A is unverified: a refusal or a timeout is reported here, not as a lost device.
            StatusHexText.Text = L.T("sin respuesta", "no answer");
            StatusHexText.ToolTip = ex.Message;
        }
        StatusRead?.Invoke(status);
    }

    /// <summary>Writes the record (the keyboard saves it in flash, so changes are debounced).</summary>
    private async Task Send()
    {
        if (_device is not { } dev || _lighting is not { } l) return;
        if (_busy) { _pending = true; return; }
        _busy = true;
        try
        {
            var copy = l.Clone();
            int profile = _profile;
            bool system = _systemChanged;
            _systemChanged = false;
            Ak992Lighting? stepOut = null;
            if (_reenterCustomMode && copy.Mode == Ak992Lighting.CustomColorsMode)
            {
                stepOut = copy.Clone();
                stepOut.Mode = PreviousMode;
            }
            _reenterCustomMode = false;
            await Task.Run(() =>
            {
                if (stepOut is not null) dev.WriteLighting(profile, stepOut);
                dev.WriteLighting(profile, copy);
            });
            if (system)
                Message?.Invoke(L.T($"Sistema: tecla Windows bloqueada {FlagText(copy.WinLock)}, modo Mac {FlagText(copy.MacMode)}.",
                    $"System: Windows key locked {FlagText(copy.WinLock)}, Mac mode {FlagText(copy.MacMode)}."));
            else
                Message?.Invoke(L.T(L.T($"Luces: {Ak992Lighting.EffectName(copy.Mode)}, brillo {copy.Brightness}, velocidad {copy.Speed}.", $"Lighting: {Ak992Lighting.EffectName(copy.Mode)}, brightness {copy.Brightness}, speed {copy.Speed}."), $"Lighting: {Ak992Lighting.EffectName(copy.Mode)}, brightness {copy.Brightness}, speed {copy.Speed}."));
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or ObjectDisposedException or AggregateException)
        {
            DeviceFailed?.Invoke(ex);
        }
        finally
        {
            _busy = false;
            if (_pending) { _pending = false; _send.Kick(); }
        }
    }

    private async void Reload_Click(object sender, RoutedEventArgs e)
    {
        if (_device is not { } dev || _busy) return;
        try
        {
            var (profile, lighting) = await Task.Run(() => ReadFrom(dev));
            _profile = profile;
            _lighting = lighting;
            Show();
            ModeChanged?.Invoke();
            Message?.Invoke(L.T("Luces leídas del teclado.", "Lighting read from the keyboard."));
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or ObjectDisposedException or AggregateException)
        {
            DeviceFailed?.Invoke(ex);
        }
    }
}
