using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using H83Studio.Core;
using H83Studio.Core.Layout;
using H83Studio.Core.Lighting;

namespace H83Studio.App.Controls;

/// <summary>
/// Per-key colour editor: the keyboard drawing with each key painted in its stored colour, the 10 side LEDs,
/// multi-selection, an RGB colour picker, live apply and save. Works when the firmware reports
/// per-key support (factory firmware with the H83 add-on, or KBStudio's own firmware).
/// </summary>
public partial class PerKeyEditor : UserControl
{
    /// <summary>Runs a device action through the main window (handles disconnects and messages).</summary>
    public Func<Action<KeyboardSession>, string?, bool> RunDevice { get; set; } = (_, _) => false;

    /// <summary>Raised when the general lighting changed (e.g. an effect was switched on so per-key can show).</summary>
    public event Action? GeneralLightingChanged;

    private KeyboardSession? _session;
    private KeyboardDefinition? _def;
    private Func<int, int, string> _label = (_, _) => "";
    private readonly HashSet<int> _selected = [];
    private readonly Dictionary<int, Button> _sideButtons = [];
    private bool _loading;
    private bool _ready; // XAML raises Changed events during InitializeComponent, before every control exists
    private readonly Debouncer _reactionSend, _indicatorSend, _layerSend;

    public PerKeyEditor()
    {
        InitializeComponent();
        _reactionSend = new Debouncer(150, () => Send(s => s.SetReaction(ChosenReaction)));
        _indicatorSend = new Debouncer(150, () => Send(s => s.SetIndicators(ChosenIndicators)));
        _layerSend = new Debouncer(150, () => { if (ChosenLayerScheme is { } ls) Send(s => s.SetLayerScheme(ls)); });
        Board.KeyClicked += k => { if (LedMap.Led(k.Row, k.Col) is int led) Toggle(led); };
        Board.KeyMenu = KeyMenu;
        ReactionPicker.ColorPicked += (_, _) => Reaction_Changed(this, new RoutedEventArgs());
        CapsPicker.ColorPicked += (_, _) => Indicator_Changed(this, new RoutedEventArgs());
        BatteryPicker.ColorPicked += (_, _) => Indicator_Changed(this, new RoutedEventArgs());
        Layer1Picker.ColorPicked += (_, _) => LayerScheme_Changed(this, new RoutedEventArgs());
        Layer3Picker.ColorPicked += (_, _) => LayerScheme_Changed(this, new RoutedEventArgs());
        BuildSide(LeftSidePanel, LedMap.LeftSide);
        BuildSide(RightSidePanel, LedMap.RightSide);
        BuildLayerLegend();
        _ready = true;
    }

    /// <summary>Sends a live change to the keyboard; marks the editor as having unsaved changes.</summary>
    private void Send(Action<KeyboardSession> action)
    {
        if (RunDevice(action, null)) DirtyText.Visibility = Visibility.Visible;
    }

    /// <summary>Shows the keyboard (labels from the base layer) and the colours of the connected keyboard.</summary>
    public void Load(KeyboardSession? session, KeyboardDefinition def, Func<int, int, string> label)
    {
        _session = session;
        _label = label;
        if (_def != def) { _def = def; Board.Build(def); }
        _selected.Clear();
        _loading = true;

        var info = session?.PerKey;
        EditorPanel.IsEnabled = info is not null;
        EnabledBox.IsChecked = info?.Enabled == true;
        StatusText.Text = info is null
            ? L.T("El firmware del teclado no admite color por tecla. Se necesita el firmware de fábrica con el añadido de KBStudio " +
              "(pestaña Firmware). Sin él, el teclado funciona igual que siempre.",
              "The keyboard firmware does not support per-key color. It needs the factory firmware with the KBStudio add-on " +
              "(Firmware tab). Without it, the keyboard works as usual.")
            : info.Kind == 'F'
                ? L.T($"Firmware de fábrica con el añadido de KBStudio (Bluetooth, 2.4G y batería intactos). {info.LedCount} luces.",
                      $"Factory firmware with the KBStudio add-on (Bluetooth, 2.4G and battery untouched). {info.LedCount} lights.") +
                  (info.MacroBytes is int m ? L.T($" Los colores se guardan al final del espacio de macros: quedan {m} bytes para macros.", $" Colors are stored at the end of the macro space: {m} bytes are left for macros.") : "")
                : L.T($"Firmware KBStudio. {info.LedCount} luces.", $"KBStudio firmware. {info.LedCount} lights.");
        DirtyText.Visibility = Visibility.Collapsed;

        var reaction = session?.PerKeyReaction;
        ReactionPanel.Visibility = reaction is null ? Visibility.Collapsed : Visibility.Visible;
        if (reaction is { } re)
        {
            ReactionBox.SelectedIndex = (int)re.Mode;
            DurationSlider.Value = 255 - re.Speed;
            ReactionPicker.Hsv = new Hsv(re.H, re.S, 255);
        }
        UpdateReactionControls();

        var ind = session?.PerKeyIndicators;
        IndicatorPanel.Visibility = ind is null ? Visibility.Collapsed : Visibility.Visible;
        if (ind is { } i)
        {
            CapsModeBox.SelectedIndex = (int)i.CapsLock.Mode;
            CapsPicker.Hsv = i.CapsLock.Color;
            BatteryModeBox.SelectedIndex = (int)i.Battery.Mode;
            BatteryPicker.Hsv = i.Battery.Color;
        }
        UpdateIndicatorControls();

        var ls = session?.PerKeyLayers;
        LayerSchemePanel.Visibility = ls is null ? Visibility.Collapsed : Visibility.Visible;
        if (ls is not null)
        {
            LayerByTypeItem.IsEnabled = info?.SupportsLayerByType == true || ls.Mode == LayerSchemeMode.ByType;
            LayerByTypeItem.ToolTip = LayerByTypeItem.IsEnabled ? null
                : L.T("Necesita el añadido 3.2 o posterior (pestaña Firmware).", "Needs add-on 3.2 or later (Firmware tab).");
            LayerModeBox.SelectedIndex = (int)ls.Mode;
            LayerDimSlider.Value = ls.Dim;
            Layer1Picker.Hsv = ls.Colors[1];
            Layer3Picker.Hsv = ls.Colors[3];
        }
        UpdateLayerControls();
        _loading = false;
        Render();
    }

    private Reaction ChosenReaction => new(
        (ReactionMode)Math.Max(0, ReactionBox.SelectedIndex), ReactionPicker.Hsv.H, ReactionPicker.Hsv.S, (byte)(255 - DurationSlider.Value));

    private void UpdateReactionControls()
    {
        var r = ChosenReaction;
        DurationText.Text = L.T($"Duración: {r.DurationMs} ms", $"Duration: {r.DurationMs} ms");
        ReactionColorPanel.Visibility = r.Mode is ReactionMode.Flash or ReactionMode.Wave ? Visibility.Visible : Visibility.Collapsed;
        DurationSlider.IsEnabled = r.Mode != ReactionMode.None;
    }

    private void Reaction_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        UpdateReactionControls();
        if (!_loading && _session?.PerKeyReaction is not null) _reactionSend.Kick();
    }

    private Indicators ChosenIndicators => new(
        new((IndicatorMode)Math.Max(0, CapsModeBox.SelectedIndex), CapsPicker.Hsv),
        new((IndicatorMode)Math.Max(0, BatteryModeBox.SelectedIndex), BatteryPicker.Hsv));

    private void UpdateIndicatorControls()
    {
        var i = ChosenIndicators;
        CapsPicker.Visibility = i.CapsLock.Mode == IndicatorMode.Custom ? Visibility.Visible : Visibility.Collapsed;
        BatteryPicker.Visibility = i.Battery.Mode == IndicatorMode.Custom ? Visibility.Visible : Visibility.Collapsed;
        BatteryWarning.Visibility = i.Battery.Mode == IndicatorMode.Hidden ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Indicator_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        UpdateIndicatorControls();
        if (!_loading && _session?.PerKeyIndicators is not null) _indicatorSend.Kick();
    }

    private LayerScheme? ChosenLayerScheme => _session?.PerKeyLayers is { } current
        ? (current with { Mode = (LayerSchemeMode)Math.Max(0, LayerModeBox.SelectedIndex), Dim = (byte)LayerDimSlider.Value })
            .WithColor(1, Layer1Picker.Hsv)
            .WithColor(3, Layer3Picker.Hsv)
        : null;

    /// <summary>
    /// Colours of the "by function" scheme. Same hue and saturation as key_type_hs in
    /// firmware-src/factory-patch/h83_patch.c (the keyboard uses the global brightness as value).
    /// </summary>
    private static readonly (byte H, byte S, string Es, string En)[] LayerTypeColors =
    [
        (0, 0, "Teclas normales", "Regular keys"),
        (85, 255, "Multimedia y sistema", "Media and system"),
        (43, 255, "Ratón", "Mouse"),
        (21, 255, "Atajos con modificador", "Shortcuts with modifiers"),
        (128, 255, "Capas", "Layers"),
        (213, 255, "Macros", "Macros"),
        (191, 255, "Iluminación", "Lighting"),
        (160, 255, "Bluetooth, 2.4G y batería", "Bluetooth, 2.4G and battery"),
        (0, 255, "Arranque y borrado (bootloader, reset)", "Boot and erase (bootloader, reset)"),
    ];

    private void BuildLayerLegend()
    {
        foreach (var (h, sat, es, en) in LayerTypeColors)
        {
            var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 16, 2) };
            var swatch = new Border
            {
                Width = 14, Height = 14, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 6, 0),
                Background = Brush(new Hsv(h, sat, 255)), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center,
            };
            swatch.SetResourceReference(Border.BorderBrushProperty, "SubtleBorderBrush");
            item.Children.Add(swatch);
            item.Children.Add(new TextBlock { Text = L.T(es, en), VerticalAlignment = VerticalAlignment.Center });
            LayerTypeLegend.Children.Add(item);
        }
        LayerTypeLegend.Children.Add(new TextBlock
        {
            Text = L.T("Con el color por tecla activado, las teclas de efecto, tono, saturación y velocidad no se resaltan: su cambio no se vería.",
                       "With per-key color on, the effect, hue, saturation and speed keys are not highlighted: their change would not show."),
            Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), Width = 720,
        });
    }

    private void UpdateLayerControls()
    {
        var mode = (LayerSchemeMode)Math.Max(0, LayerModeBox.SelectedIndex);
        var perLayer = mode == LayerSchemeMode.PerLayer ? Visibility.Visible : Visibility.Collapsed;
        Layer1Panel.Visibility = perLayer;
        Layer3Panel.Visibility = perLayer;
        LayerTypeLegend.Visibility = mode == LayerSchemeMode.ByType ? Visibility.Visible : Visibility.Collapsed;
        int pct = (int)Math.Round(LayerDimSlider.Value * 100 / 255);
        LayerDimText.Text = pct == 0 ? L.T("Resto de teclas: apagadas", "Other keys: off") : L.T($"Resto de teclas: {pct} % de su color", $"Other keys: {pct}% of their color");
    }

    private void LayerScheme_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        UpdateLayerControls();
        if (!_loading && _session?.PerKeyLayers is not null) _layerSend.Kick();
    }

    private void BuildSide(StackPanel panel, int[] leds)
    {
        foreach (var led in leds)
        {
            var b = new Button
            {
                Width = 18, Height = 46, Margin = new Thickness(0, 3, 0, 3), Style = (Style)FindResource("KeyCap"),
                ToolTip = L.T($"Luz lateral {led}", $"Side light {led}"),
            };
            b.Click += (_, _) => Toggle(led);
            panel.Children.Add(b);
            _sideButtons[led] = b;
        }
    }

    private Hsv ColorOf(int led) =>
        _session is { PerKeyColors: var c } && led < c.Length ? c[led] : new Hsv(0, 0, 0);

    /// <summary>The colour the keyboard shows for a stored HSV (same formula as the firmware).</summary>
    private static Color ToColor(Hsv c)
    {
        var (r, g, b) = LedMap.ToRgb(c);
        return Color.FromRgb(r, g, b);
    }

    private static SolidColorBrush Brush(Hsv c) => new(ToColor(c));

    private static Brush TextBrush(Hsv c)
    {
        var k = ToColor(c);
        return 0.299 * k.R + 0.587 * k.G + 0.114 * k.B > 150 ? Brushes.Black : Brushes.White;
    }

    private void Render()
    {
        if (_def is null) return;
        bool active = _session?.PerKey is not null;
        foreach (var k in _def.Keys)
        {
            var btn = Board.KeyButton(k.Row, k.Col);
            if (btn is null) continue;
            btn.Content = _label(k.Row, k.Col);
            if (LedMap.Led(k.Row, k.Col) is int led && active)
            {
                var c = ColorOf(led);
                Board.HighlightKey(k.Row, k.Col, Brush(c));
                btn.Foreground = TextBrush(c);
                btn.ToolTip = L.T($"Luz {led} · H {c.H} S {c.S} V {c.V}", $"Light {led} · H {c.H} S {c.S} V {c.V}");
            }
            else
            {
                Board.HighlightKey(k.Row, k.Col, null);
                btn.ClearValue(ForegroundProperty);
                btn.ToolTip = k.EncoderIndex is null ? null : L.T("La perilla no tiene luz", "The knob has no light");
            }
        }
        foreach (var (led, b) in _sideButtons)
        {
            if (active) b.Background = Brush(ColorOf(led)); else b.ClearValue(BackgroundProperty);
            if (_selected.Contains(led)) b.SetResourceReference(BorderBrushProperty, "AccentBrush"); else b.ClearValue(BorderBrushProperty);
        }
        Board.SetSelected(btn => btn.Tag is KeyPosition kp && LedMap.Led(kp.Row, kp.Col) is int l && _selected.Contains(l));
        SelectionText.Text = _selected.Count == 0 ? L.T("Ninguna tecla seleccionada.", "No keys selected.") : L.T($"{_selected.Count} seleccionadas.", $"{_selected.Count} selected.");
        ApplyButton.IsEnabled = _selected.Count > 0;
    }

    private void Toggle(int led)
    {
        if (!_selected.Remove(led))
        {
            _selected.Add(led);
            if (_selected.Count == 1)
            {
                // Start from the colour of the first key picked.
                KeyColorPicker.Hsv = ColorOf(led);
            }
        }
        Render();
    }

    /// <summary>Right click on a key: selection helpers (they replace the row of buttons above the drawing).</summary>
    private ContextMenu? KeyMenu(KeyPosition k)
    {
        if (_session is null || EditorPanel.Visibility != Visibility.Visible) return null;
        int? led = LedMap.Led(k.Row, k.Col);
        var menu = new ContextMenu();
        menu.Items.Add(KeyboardView.MenuItem(L.T("Seleccionar todas", "Select all"), () =>
        {
            for (int i = 0; i < LedMap.LedCount; i++) _selected.Add(i);
            Render();
        }, true, ""));
        menu.Items.Add(KeyboardView.MenuItem(L.T("No seleccionar ninguna", "Select none"), () => { _selected.Clear(); Render(); }, _selected.Count > 0, ""));
        menu.Items.Add(KeyboardView.MenuItem(L.T("Invertir selección", "Invert selection"), () =>
        {
            for (int i = 0; i < LedMap.LedCount; i++)
                if (!_selected.Remove(i)) _selected.Add(i);
            Render();
        }, true, ""));
        menu.Items.Add(KeyboardView.MenuItem(L.T("Añadir las del mismo color que esta tecla", "Add those with the same color as this key"), () =>
        {
            if (led is not int l) return;
            var reference = ColorOf(l);
            for (int i = 0; i < LedMap.LedCount; i++)
                if (ColorOf(i) == reference) _selected.Add(i);
            Render();
        }, led is not null, ""));
        return menu;
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_selected.Count == 0) return;
        var color = KeyColorPicker.Hsv;
        var leds = _selected.ToList();
        var before = _session is null ? [] : (Hsv[])_session.PerKeyColors.Clone();
        if (RunDevice(s => s.SetPerKeyColor(leds, color), L.T($"Color aplicado a {leds.Count} luces (sin guardar).", $"Color applied to {leds.Count} lights (unsaved).")))
        {
            DirtyText.Visibility = Visibility.Visible;
            Render();
            if (_session is not null)
                Painted?.Invoke(L.T($"color en {leds.Count} luces", $"color on {leds.Count} lights"), before, (Hsv[])_session.PerKeyColors.Clone());
        }
    }

    /// <summary>Colours were applied with "Apply to selection": label, all colours before and after (for undo).</summary>
    public event Action<string, Hsv[], Hsv[]>? Painted;

    /// <summary>The colours were changed from outside (undo, redo, revert all): repaint and show them as unsaved.</summary>
    public void ColorsChangedElsewhere()
    {
        DirtyText.Visibility = Visibility.Visible;
        Render();
    }

    private void Enabled_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || _session is null) return;
        bool on = EnabledBox.IsChecked == true;
        bool effectChanged = false;
        if (RunDevice(s =>
            {
                s.SetPerKeyEnabled(on);
                // Per-key colours are painted over the running effect, so the lighting must not be off.
                if (on && s.Lighting is { Effect: 0 } l)
                {
                    s.SetLighting(l with { Effect = 1 });
                    effectChanged = true;
                }
            }, on ? L.T("Color por tecla activado (sin guardar).", "Per-key color enabled (unsaved).") : L.T("Color por tecla desactivado (sin guardar).", "Per-key color disabled (unsaved).")))
        {
            DirtyText.Visibility = Visibility.Visible;
            if (effectChanged) GeneralLightingChanged?.Invoke();
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (RunDevice(s => s.SavePerKey(), L.T("Colores por tecla guardados en el teclado.", "Per-key colors saved to the keyboard.")))
            DirtyText.Visibility = Visibility.Collapsed;
    }
}
