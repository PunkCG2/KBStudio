using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using H83Studio.Core;
using H83Studio.Core.Ajazz;
using H83Studio.Core.Layout;

namespace H83Studio.App.Controls;

/// <summary>Per-key colour groups of the AJAZZ AK992 (Fn+1/2/3).</summary>
public partial class Ak992ColorsPanel : UserControl
{
    private static readonly string[] Quick =
        ["#FF0000", "#FF7200", "#FFF005", "#00D70F", "#0099FF", "#3153FF", "#5E01D2", "#FF16A9", "#FFFFFF"];

    private readonly HashSet<int> _selected = [];
    private Ak992Device? _device;
    private Ak992CustomColors[]? _groups;
    private int _group;
    private int? _lastClicked;
    private bool _busy;
    private bool _loading;
    private (byte R, byte G, byte B)? _queued;
    private bool _showsThisGroup;
    private readonly Debouncer _paint;

    public event Action<string>? Message;
    public event Action<Exception>? DeviceFailed;
    /// <summary>The user wants to see a group on the keyboard (switch the effect to per-key colours with that group).</summary>
    public event Action<int>? ShowGroupRequested;
    /// <summary>The user wants the keyboard back on the effect it had before per-key colours.</summary>
    public event Action? RestoreRequested;
    /// <summary>
    /// Keys were painted: label, the three groups before and after, and a merge key (null = never merge) so a live
    /// picker drag becomes one undo step.
    /// </summary>
    public event Action<string, Ak992CustomColors[], Ak992CustomColors[], string?>? Painted;

    public Ak992ColorsPanel()
    {
        InitializeComponent();
        _paint = new Debouncer(250, () => { var c = ColorPicker.Color; _ = Paint((c.R, c.G, c.B)); });
        Keyboard.Groups = KeyboardArt.Ak992Groups;
        Keyboard.Knob = Ak992Layout.Knob;
        Keyboard.KnobToolTip = L.T("Perilla de volumen: la controla el teclado y no se puede cambiar", "Volume knob: the keyboard handles it and it cannot be changed");
        Keyboard.Build(Ak992Layout.Definition);
        foreach (var slot in Ak992Layout.Slots) Keyboard.SetKeyLabel(0, slot, Ak992Layout.PhysicalName(slot), Ak992Layout.PhysicalName(slot));
        Keyboard.KeyClicked += k => Toggle(k.Col);
        Keyboard.KeyMenu = KeyMenu;

        for (int g = 0; g < Ak992CustomColors.GroupCount; g++)
        {
            int group = g;
            var rb = new RadioButton
            {
                Content = Ak992CustomColors.GroupNames[g], GroupName = "ak992group", Margin = new Thickness(0, 0, 6, 0),
                Style = TryFindResource(typeof(ToggleButton)) as Style, IsChecked = g == 0,
            };
            rb.Checked += (_, _) =>
            {
                _group = group;
                Refresh();
                if (!_loading) ShowGroupRequested?.Invoke(group);
            };
            GroupButtons.Children.Add(rb);
        }
        foreach (var hex in Quick)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var b = new Button
            {
                Width = 26, Height = 26, Margin = new Thickness(0, 0, 6, 6), Background = new SolidColorBrush(color),
                BorderThickness = new Thickness(1), ToolTip = hex,
            };
            b.SetResourceReference(BorderBrushProperty, "SubtleBorderBrush");
            b.Click += (_, _) => { ColorPicker.Color = color; ColorChosen(); };
            Swatches.Children.Add(b);
        }
        ColorPicker.Color = Colors.White;
        ColorPicker.ColorPicked += (_, _) => ColorChosen();
        UpdateSelectionText();
    }

    /// <summary>Reads the three groups (on the caller's thread).</summary>
    public static Ak992CustomColors[] ReadFrom(Ak992Device device) =>
        Enumerable.Range(0, Ak992CustomColors.GroupCount).Select(g => device.ReadCustomColors(g, Ak992Layout.SlotCount)).ToArray();

    public void Load(Ak992Device device, Ak992CustomColors[] groups, int activeGroup)
    {
        _device = device;
        _groups = groups;
        _group = Math.Clamp(activeGroup, 0, Ak992CustomColors.GroupCount - 1);
        _loading = true;
        ((RadioButton)GroupButtons.Children[_group]).IsChecked = true;
        _loading = false;
        _selected.Clear();
        Refresh();
    }

    public void Unload() => _device = null;

    /// <summary>True while a colour write is running.</summary>
    public bool Busy => _busy;

    /// <summary>Copy of the three groups as the app last wrote or read them (null when none are loaded).</summary>
    public Ak992CustomColors[]? Snapshot() => _groups?.Select(g => g.Clone()).ToArray();

    /// <summary>
    /// Writes the groups that differ from <paramref name="target"/> (undo, redo, "revert all") through the normal 0x0B
    /// write. Does not raise <see cref="Painted"/>. False when busy, not connected, or the write failed.
    /// </summary>
    public async Task<bool> WriteGroups(Ak992CustomColors[] target)
    {
        if (_device is not { } dev || _groups is null || _busy || target.Length != _groups.Length) return false;
        _busy = true;
        try
        {
            for (int g = 0; g < target.Length; g++)
            {
                if (target[g].ToBytes().AsSpan().SequenceEqual(_groups[g].ToBytes())) continue;
                var colors = target[g].Clone();
                int group = g;
                await Task.Run(() => dev.WriteCustomColors(group, colors));
                _groups[g] = colors;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or ObjectDisposedException or AggregateException)
        {
            DeviceFailed?.Invoke(ex);
            return false;
        }
        finally
        {
            _busy = false;
            Refresh();
            if (_queued is { } next) { _queued = null; _ = Paint(next); } // a paint asked for during the write
        }
    }

    private void Refresh()
    {
        if (_groups is null) return;
        var colors = _groups[_group];
        foreach (var slot in Ak992Layout.Slots)
        {
            var (r, g, b) = colors[slot];
            var btn = Keyboard.KeyButton(0, slot);
            if (btn is null) continue;
            bool off = r == 0 && g == 0 && b == 0;
            Keyboard.HighlightKey(0, slot, off ? null : new SolidColorBrush(Color.FromRgb(r, g, b)));
            // Dark text on bright keys.
            if (off) btn.ClearValue(ForegroundProperty);
            else btn.Foreground = 0.299 * r + 0.587 * g + 0.114 * b > 140 ? Brushes.Black : Brushes.White;
            btn.ToolTip = $"{Ak992Layout.PhysicalName(slot)}: " + (off ? L.T("apagada", "off") : $"#{r:X2}{g:X2}{b:X2}");
        }
        Keyboard.SetSelected(b => b.Tag is KeyPosition k && _selected.Contains(k.Col));
        UpdateSelectionText();
    }

    private void Toggle(int slot)
    {
        bool added = _selected.Add(slot);
        if (!added) _selected.Remove(slot);
        _lastClicked = slot;
        // One key selected: show its colour so it can be adjusted from there (without repainting it).
        if (added && _selected.Count == 1 && _groups is not null)
        {
            var (r, g, b) = _groups[_group][slot];
            ColorPicker.Color = r == 0 && g == 0 && b == 0 ? ColorPicker.Color : Color.FromRgb(r, g, b);
        }
        Keyboard.SetSelected(b => b.Tag is KeyPosition k && _selected.Contains(k.Col));
        UpdateSelectionText();
    }

    private void UpdateSelectionText()
    {
        SelectionText.Text = _selected.Count switch
        {
            0 => L.T("Ninguna tecla seleccionada.", "No keys selected."),
            1 => L.T($"Seleccionada: {Ak992Layout.PhysicalName(_selected.First())}.", $"Selected: {Ak992Layout.PhysicalName(_selected.First())}."),
            var n => L.T($"{n} teclas seleccionadas.", $"{n} keys selected."),
        };
    }

    /// <summary>Right click on a key: selection helpers and turning the selected keys off.</summary>
    private ContextMenu? KeyMenu(KeyPosition k)
    {
        if (_groups is null || _device is null) return null;
        int slot = k.Col;
        var menu = new ContextMenu();
        menu.Items.Add(KeyboardView.MenuItem(L.T("Seleccionar todas", "Select all"), () => { _selected.UnionWith(Ak992Layout.Slots); Refresh(); }, true, ""));
        menu.Items.Add(KeyboardView.MenuItem(L.T("No seleccionar ninguna", "Select none"), () => { _selected.Clear(); Refresh(); }, _selected.Count > 0, ""));
        menu.Items.Add(KeyboardView.MenuItem(L.T("Invertir selección", "Invert selection"), () =>
        {
            var all = Ak992Layout.Slots.ToHashSet();
            all.ExceptWith(_selected);
            _selected.Clear();
            _selected.UnionWith(all);
            Refresh();
        }, true, ""));
        menu.Items.Add(KeyboardView.MenuItem(L.T($"Añadir las del mismo color que «{Ak992Layout.PhysicalName(slot)}»", $"Add those with the same color as “{Ak992Layout.PhysicalName(slot)}”"), () =>
        {
            var target = _groups[_group][slot];
            _selected.UnionWith(Ak992Layout.Slots.Where(s => _groups[_group][s] == target));
            Refresh();
        }, true, ""));
        menu.Items.Add(new Separator());
        menu.Items.Add(KeyboardView.MenuItem(L.T($"Apagar seleccionadas ({_selected.Count})", $"Turn off selected ({_selected.Count})"),
            () => _ = Paint((0, 0, 0), merge: false), _selected.Count > 0, ""));
        return menu;
    }

    /// <summary>The colour changed: paint the selected keys (debounced, as each write is saved in flash).</summary>
    private void ColorChosen()
    {
        if (_selected.Count == 0) { Message?.Invoke(L.T("Selecciona teclas para aplicarles el color.", "Select keys to apply the color to.")); return; }
        _paint.Kick();
    }

    private async Task Paint((byte R, byte G, byte B) color, bool merge = true)
    {
        if (_device is not { } dev || _groups is null || _selected.Count == 0) return;
        if (_busy) { _queued = color; return; } // a write is running: send this one right after
        if (!_showsThisGroup) ShowGroupRequested?.Invoke(_group); // make the change visible
        var updated = _groups[_group].Clone();
        foreach (var s in _selected) updated[s] = color;
        int group = _group;
        var before = Snapshot()!;
        _busy = true;
        try
        {
            await Task.Run(() => dev.WriteCustomColors(group, updated));
            _groups[group] = updated;
            Refresh();
            // Live picker drags paint the same keys again and again: one undo step per group and selection.
            var label = $"{Ak992CustomColors.GroupNames[group]}: " + (color == (0, 0, 0)
                ? L.T($"{_selected.Count} teclas apagadas", $"{_selected.Count} keys off")
                : L.T($"{_selected.Count} teclas en #{color.R:X2}{color.G:X2}{color.B:X2}", $"{_selected.Count} keys to #{color.R:X2}{color.G:X2}{color.B:X2}"));
            Painted?.Invoke(label, before, Snapshot()!, merge ? $"ak992color:{group}:{string.Join(',', _selected.Order())}" : null);
            Message?.Invoke($"{Ak992CustomColors.GroupNames[group]}: " + L.T($"{_selected.Count} teclas ", $"{_selected.Count} keys ") +
                            (color == (0, 0, 0) ? L.T("apagadas.", "turned off.") : L.T($"en #{color.R:X2}{color.G:X2}{color.B:X2}.", $"set to #{color.R:X2}{color.G:X2}{color.B:X2}.")));
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or ObjectDisposedException or AggregateException)
        {
            DeviceFailed?.Invoke(ex);
        }
        finally
        {
            _busy = false;
            if (_queued is { } next) { _queued = null; _ = Paint(next); }
        }
    }

    /// <summary>What the keyboard shows now, to explain it and offer the way back.</summary>
    public void SetKeyboardState(bool showsCustomColors, int group, string previousEffect)
    {
        _showsThisGroup = showsCustomColors && group == _group;
        if (showsCustomColors)
        {
            ModeText.Text = L.T($"El teclado muestra «{Ak992CustomColors.GroupNames[group]}». Para volver a la iluminación normal pulsa el botón, " +
                                "elige otro efecto en la pestaña Iluminación o pulsa Fn+\\ en el teclado.",
                                $"The keyboard is showing \"{Ak992CustomColors.GroupNames[group]}\". To return to normal lighting, press the button, " +
                                "choose another effect in the Lighting tab, or press Fn+\\ on the keyboard.");
            ModeButton.Content = L.T($"Volver a «{previousEffect}»", $"Back to \"{previousEffect}\"");
        }
        else
        {
            ModeText.Text = L.T($"El teclado usa ahora el efecto «{previousEffect}», así que no se ven estos colores. Elegir un grupo o cambiar un color los muestra.", $"The keyboard is now using the \"{previousEffect}\" effect, so these colors are not visible. Choosing a group or changing a color shows them.");
            ModeButton.Content = L.T("Mostrar este grupo", "Show this group");
        }
        _modeIsCustom = showsCustomColors;
    }

    private bool _modeIsCustom;

    private void ModeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_modeIsCustom) RestoreRequested?.Invoke();
        else ShowGroupRequested?.Invoke(_group);
    }
}
