using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using H83Studio.Core;
using H83Studio.Core.Ajazz;
using H83Studio.Core.Keycodes;
using H83Studio.Core.Layout;

namespace H83Studio.App.Controls;

/// <summary>Key assignment for the AJAZZ AK992: pick a key on the drawing, then what it should do.</summary>
public partial class Ak992KeysPanel : UserControl
{
    private static readonly Brush ChangedBrush = new SolidColorBrush(Color.FromArgb(0x55, 0x3D, 0x8B, 0xFF));

    private readonly KeycodeCatalog _catalog = KeycodeCatalog.Default;
    private readonly PickerFilter _filter;
    private Ak992Device? _device;
    private Ak992Keymap? _factory;
    private Ak992Keymap? _current;

    /// <summary>What the keyboard has now: the app's copy of what it last wrote, or factory (null when not connected).</summary>
    public Ak992Keymap? Current => _device is null ? null : _current;
    /// <summary>Factory keymap of the connected keyboard (command 0x07), or null when none is loaded.</summary>
    public Ak992Keymap? Factory => _device is null ? null : _factory;
    private int? _selected;
    private bool _busy;

    /// <summary>Status line text for the main window.</summary>
    public event Action<string>? Message;
    /// <summary>The device stopped answering: the main window should drop it and look for keyboards again.</summary>
    public event Action<Exception>? DeviceFailed;
    /// <summary>The user changed the keymap and it was written: label, keymap before and after (for undo).</summary>
    public event Action<string, Ak992Keymap, Ak992Keymap>? Changed;

    /// <summary>True while a keymap write is running.</summary>
    public bool Busy => _busy;

    /// <summary>
    /// Writes a whole keymap for undo, redo or "revert all" through the same path as a normal edit (the app's copy in
    /// ak992-keymap.json follows). Does not raise <see cref="Changed"/>.
    /// </summary>
    public Task<bool> WriteKeymap(Ak992Keymap keymap) => Write(keymap);

    public Ak992KeysPanel()
    {
        InitializeComponent();
        Keyboard.Groups = KeyboardArt.Ak992Groups;
        Keyboard.Knob = Ak992Layout.Knob;
        Keyboard.KnobToolTip = L.T("Perilla de volumen: la controla el teclado y no se puede cambiar", "Volume knob: the keyboard handles it and it cannot be changed");
        Keyboard.Build(Ak992Layout.Definition);
        Keyboard.KeyClicked += k => Select(k.Col);
        Keyboard.KeyMenu = KeyMenu;
        _filter = new PickerFilter(SearchBox, SearchClearButton, PickerTabs, SearchEmptyText);
        BuildPicker();
    }

    /// <summary>Shows a connected keyboard. <paramref name="current"/> is the app's copy of what it last wrote, if any.</summary>
    public void Load(Ak992Device device, Ak992Keymap factory, Ak992Keymap? current)
    {
        _device = device;
        _factory = factory;
        _current = current ?? factory;
        _selected = null;
        RefreshKeys();
        UpdateSelection();
    }

    public void Unload()
    {
        _device = null;
        _selected = null;
    }

    // ───────────────────────── Drawing ─────────────────────────

    private void RefreshKeys()
    {
        if (_current is null || _factory is null) return;
        foreach (var slot in Ak992Layout.Slots)
        {
            var action = _current[slot];
            var label = action.IsMacro && NameStore.Ak992Macros.Get(action.B1) is { } macroName ? $"M{action.B1}\n{macroName}" : action.Label(_catalog);
            bool changed = action != _factory[slot];
            Keyboard.SetKeyLabel(0, slot, label.Length == 0 ? "∅" : label,
                L.T($"Tecla: {Ak992Layout.PhysicalName(slot)}\nHace: {action.Describe(_catalog)}", $"Key: {Ak992Layout.PhysicalName(slot)}\nDoes: {action.Describe(_catalog)}") +
                (changed ? L.T($"\nDe fábrica: {_factory[slot].Label(_catalog)}", $"\nFactory: {_factory[slot].Label(_catalog)}") : ""));
            Keyboard.HighlightKey(0, slot, changed ? ChangedBrush : null);
        }
        Keyboard.SetSelected(b => b.Tag is KeyPosition k && k.Col == _selected);
    }

    private void Select(int slot)
    {
        _selected = slot;
        UpdateSelection();
        Keyboard.SetSelected(b => b.Tag is KeyPosition k && k.Col == _selected);
    }

    private void UpdateSelection()
    {
        if (_selected is not int s || _current is null)
        {
            SelectionText.Text = L.T("Haz clic en una tecla para cambiarla.", "Click a key to change it.");
            return;
        }
        SelectionText.Text = L.T($"Tecla «{Ak992Layout.PhysicalName(s)}»: {_current[s].Describe(_catalog)}. Elige abajo qué debe hacer (clic derecho: de fábrica, copiar…).",
            $"Key “{Ak992Layout.PhysicalName(s)}”: {_current[s].Describe(_catalog)}. Choose below what it should do (right click: factory, copy…).");
    }

    // ───────────────────────── Right-click menu ─────────────────────────

    private Ak992Action? _clipboard;

    /// <summary>Selects the key and offers the actions that need no picker: factory, none, copy and paste.</summary>
    private ContextMenu? KeyMenu(KeyPosition k)
    {
        if (_current is null || _factory is null || _device is null) return null;
        int slot = k.Col;
        Select(slot);
        var factory = _factory[slot];
        var menu = new ContextMenu();
        menu.Items.Add(KeyboardView.MenuItem(L.T($"Volver a la de fábrica ({factory.Label(_catalog)})", $"Back to factory ({factory.Label(_catalog)})"),
            () => Assign(factory), _current[slot] != factory, ""));
        menu.Items.Add(KeyboardView.MenuItem(L.T("Sin función", "No function"), () => Assign(Ak992Action.None), _current[slot] != Ak992Action.None, ""));
        menu.Items.Add(new Separator());
        menu.Items.Add(KeyboardView.MenuItem(L.T("Copiar asignación", "Copy assignment"), () =>
        {
            _clipboard = _current[slot];
            Message?.Invoke(L.T($"Copiado: {_clipboard.Value.Label(_catalog)}.", $"Copied: {_clipboard.Value.Label(_catalog)}."));
        }, true, ""));
        menu.Items.Add(KeyboardView.MenuItem(
            _clipboard is { } c ? L.T($"Pegar asignación ({c.Label(_catalog)})", $"Paste assignment ({c.Label(_catalog)})") : L.T("Pegar asignación", "Paste assignment"),
            () => { if (_clipboard is { } v) Assign(v); }, _clipboard is not null, ""));
        return menu;
    }

    // ───────────────────────── Picker ─────────────────────────

    private sealed record Choice(string Label, string Tooltip, Func<Ak992Action> Action);

    /// <summary>Picker keys by category, with texts from <paramref name="catalog"/> and the current language (see L.In).</summary>
    private IEnumerable<(string Category, Choice Choice)> Choices(KeycodeCatalog catalog)
    {
        Choice Key(byte usage, string? tip = null)
        {
            var label = catalog.ToLabel(usage);
            return new Choice(label, tip ?? (catalog.Explain(usage) ?? label), () => Ak992Action.Key(usage, Mods()));
        }
        IEnumerable<byte> Range(int from, int to) => Enumerable.Range(from, to - from + 1).Select(i => (byte)i);

        foreach (var u in Range(0x04, 0x27).Concat(Range(0x28, 0x38))) yield return (L.T("Letras y símbolos", "Letters and symbols"), Key(u));
        foreach (var u in Range(0x39, 0x52).Append((byte)0x65).Concat(Range(0x68, 0x73))) yield return (L.T("Funciones y navegación", "Function and navigation"), Key(u));
        foreach (var u in Range(0x53, 0x63)) yield return (L.T("Teclado numérico", "Numpad"), Key(u));
        foreach (var (bit, name) in Ak992Action.ModifierNames)
            yield return (L.T("Modificadores", "Modifiers"), new Choice(name, L.T($"{name} (sola)", $"{name} (alone)"), () => new Ak992Action(Ak992Action.TypeKey, (byte)(bit | Mods()), 0)));
        foreach (var (usage, name) in Ak992Action.ConsumerNames)
            yield return (L.T("Multimedia", "Media"), new Choice(name, $"{name} (Consumer 0x{usage:X4})", () => Ak992Action.Consumer(usage)));
        // Mouse buttons and system controls: seen in the official app (docs/ak992-protocolo.md §3.2), untested on this keyboard.
        foreach (var (button, name) in Ak992Action.MouseButtonNames)
            yield return (L.T("Ratón", "Mouse"), new Choice(name,
                L.T($"{name}: la tecla actúa como un botón del ratón (10 {button:X2} 00). Sin probar en este teclado.", $"{name}: the key acts as a mouse button (10 {button:X2} 00). Untested on this keyboard."),
                () => Ak992Action.Mouse(button)));
        foreach (var (code, name) in Ak992Action.SystemNames)
            yield return (L.T("Sistema", "System"), new Choice(name,
                L.T($"{name}: orden de sistema para el PC (40 {code:X2} 00). Sin probar en este teclado.", $"{name}: system command for the PC (40 {code:X2} 00). Untested on this keyboard."),
                () => Ak992Action.SystemControl(code)));
        yield return (L.T("Especiales", "Special"), new Choice("Fn", L.T("Tecla Fn del teclado (da acceso a la capa Fn)", "Keyboard Fn key (gives access to the Fn layer)"), () => Ak992Action.Fn));
    }

    private byte Mods() =>
        (byte)((ModCtrl.IsChecked == true ? 0x01 : 0) | (ModShift.IsChecked == true ? 0x02 : 0) |
               (ModAlt.IsChecked == true ? 0x04 : 0) | (ModWin.IsChecked == true ? 0x08 : 0));

    private List<string>? _choiceSearch;

    /// <summary>Search text of each choice (same order as Choices): labels, tooltips and category in Spanish and English.</summary>
    private List<string> ChoiceSearch()
    {
        if (_choiceSearch is not null) return _choiceSearch;
        var es = L.In(false, () => Choices(KeycodeCatalog.For(false)).ToList());
        var en = L.In(true, () => Choices(KeycodeCatalog.For(true)).ToList());
        return _choiceSearch = es.Zip(en, (a, b) => PickerSearch.Index(
            a.Choice.Label, a.Choice.Tooltip, a.Category, b.Choice.Label, b.Choice.Tooltip, b.Category)).ToList();
    }

    /// <summary>Builds every picker button once; the search box only shows or hides them (PickerFilter).</summary>
    private void BuildPicker()
    {
        int selectedTab = Math.Max(0, PickerTabs.SelectedIndex);
        PickerTabs.Items.Clear();
        _filter.Clear();
        var style = (Style)FindResource("PickerKey");
        var search = ChoiceSearch();
        var choices = Choices(_catalog).Select((c, i) => (c.Category, c.Choice, Search: search[i]));
        foreach (var group in choices.GroupBy(c => c.Category))
        {
            var panel = new WrapPanel();
            var keys = new List<(Button, string)>();
            foreach (var (_, choice, text) in group)
            {
                var b = new Button { Content = choice.Label.Length == 0 ? " " : choice.Label, ToolTip = choice.Tooltip, Style = style };
                b.Click += (_, _) => Assign(choice.Action());
                panel.Children.Add(b);
                keys.Add((b, text));
            }
            var tab = new TabItem { Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalAlignment = VerticalAlignment.Top } };
            PickerTabs.Items.Add(tab);
            _filter.Add(tab, group.Key, keys);
        }
        PickerTabs.Items.Add(BuildMacroTab(style));
        PickerTabs.SelectedIndex = Math.Min(selectedTab, PickerTabs.Items.Count - 1);
        _filter.Apply();
    }

    private RadioButton? _macroOnce, _macroHeld, _macroTimes;
    private TextBox? _macroTimesBox;

    /// <summary>Macros tab: how the macro runs, then which macro.</summary>
    private TabItem BuildMacroTab(Style style)
    {
        var root = new StackPanel();
        var modes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 8) };
        modes.Children.Add(new TextBlock { Text = L.T("Al pulsar la tecla:", "When the key is pressed:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        bool wasHeld = _macroHeld?.IsChecked == true, wasTimes = _macroTimes?.IsChecked == true;
        string times = _macroTimesBox?.Text ?? "3";
        _macroOnce = new RadioButton { Content = L.T("Una vez", "Once"), GroupName = "ak992macro", IsChecked = !wasHeld && !wasTimes, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        _macroHeld = new RadioButton { Content = L.T("Repetir mientras se mantiene", "Repeat while held"), GroupName = "ak992macro", IsChecked = wasHeld, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = L.T("Se repite mientras la tecla está pulsada y se corta al soltarla", "Repeats while the key is held and stops when released") };
        _macroTimes = new RadioButton { Content = L.T("Repetir", "Repeat"), GroupName = "ak992macro", IsChecked = wasTimes, VerticalAlignment = VerticalAlignment.Center };
        _macroTimesBox = new TextBox { Text = times, Width = 44, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = L.T("Número de veces (1 a 255) que se ejecuta con una pulsación", "Number of times (1 to 255) it runs per key press") };
        modes.Children.Add(_macroOnce);
        modes.Children.Add(_macroHeld);
        modes.Children.Add(_macroTimes);
        modes.Children.Add(_macroTimesBox);
        modes.Children.Add(new TextBlock { Text = L.T("veces", "times"), VerticalAlignment = VerticalAlignment.Center });
        root.Children.Add(modes);

        var panel = new WrapPanel();
        var keys = new List<(Button, string)>();
        for (int i = 0; i < Ak992Macros.SlotCount; i++)
        {
            int index = i;
            var name = NameStore.Ak992Macros.Get(i);
            var b = new Button
            {
                Content = name is null ? $"M{i}" : $"M{i}\n{name}", Style = style,
                ToolTip = $"Macro M{i}" + (name is null ? "" : $" ({name})") + L.T(". Se edita en la pestaña Macros.", ". Edit it in the Macros tab."),
            };
            b.Click += (_, _) => Assign(MacroAction(index));
            panel.Children.Add(b);
            keys.Add((b, PickerSearch.Index($"M{i}", name, "macro")));
        }
        root.Children.Add(panel);
        var tab = new TabItem { Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalAlignment = VerticalAlignment.Top } };
        _filter.Add(tab, "Macros", keys);
        return tab;
    }

    private Ak992Action MacroAction(int index)
    {
        if (_macroHeld?.IsChecked == true) return Ak992Action.MacroWhileHeldAction(index);
        if (_macroTimes?.IsChecked == true)
        {
            int n = int.TryParse(_macroTimesBox?.Text, out var v) ? Math.Clamp(v, 1, 255) : 1;
            return n == 1 ? Ak992Action.MacroOnce(index) : Ak992Action.MacroTimes(index, n);
        }
        return Ak992Action.MacroOnce(index);
    }

    /// <summary>Macro names changed in the Macros tab.</summary>
    public void RefreshMacroNames()
    {
        BuildPicker();
        RefreshKeys();
    }

    // ───────────────────────── Writing ─────────────────────────

    private async void Assign(Ak992Action action)
    {
        if (_selected is not int slot || _current is null)
        {
            Message?.Invoke(L.T("Primero haz clic en una tecla del dibujo.", "First click a key in the drawing."));
            return;
        }
        if (_current[slot] == action) return;
        var name = Ak992Layout.PhysicalName(slot);
        var before = _current;
        if (await Write(_current.With(slot, action)))
        {
            Changed?.Invoke($"{name}: {OneLine(before[slot].Label(_catalog))} → {OneLine(action.Label(_catalog))}", before, _current);
            Message?.Invoke(L.T(L.T($"«{name}» ahora hace: {action.Label(_catalog)}.", $"\"{name}\" now does: {action.Label(_catalog)}."), $"\"{name}\" now does: {action.Label(_catalog)}."));
        }
    }

    private static string OneLine(string label) => label.Length == 0 ? "∅" : label.Replace('\n', ' ');

    private async void Resend_Click(object sender, RoutedEventArgs e)
    {
        if (_current is not null && await Write(_current)) Message?.Invoke(L.T("Teclas enviadas otra vez al teclado.", "Keys sent to the keyboard again."));
    }

    private async void Factory_Click(object sender, RoutedEventArgs e)
    {
        if (_factory is null) return;
        var answer = MessageBox.Show(Window.GetWindow(this)!,
            L.T("Todas las teclas del AK992 volverán a su función de fábrica. La iluminación y los emparejamientos no cambian.\n\n¿Continuar?", "All AK992 keys will return to their factory function. Lighting and pairings are not changed.\n\nContinue?"),
            L.T("Restablecer teclas", "Reset keys"), MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;
        var before = _current;
        if (await Write(_factory, rememberCopy: false))
        {
            Ak992Store.Clear();
            if (before is not null) Changed?.Invoke(L.T("todas las teclas de fábrica", "all keys to factory"), before, _factory);
            Message?.Invoke(L.T("Teclas restablecidas a las de fábrica.", "Keys reset to factory."));
        }
    }

    /// <summary>Writes the whole keymap; on success it becomes the current one (and is remembered).</summary>
    private async Task<bool> Write(Ak992Keymap keymap, bool rememberCopy = true)
    {
        if (_device is not { } dev || _busy) return false;
        _busy = true;
        IsEnabled = false;
        try
        {
            await Task.Run(() => dev.WriteKeymap(keymap));
            _current = keymap;
            if (rememberCopy)
            {
                try { Ak992Store.SaveKeymap(keymap); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Message?.Invoke(L.T(L.T($"Escrito en el teclado, pero no se pudo guardar la copia local: {ex.Message}", $"Written to the keyboard, but the local copy could not be saved: {ex.Message}"), $"Written to the keyboard, but the local copy could not be saved: {ex.Message}"));
                }
            }
            RefreshKeys();
            UpdateSelection();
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
            IsEnabled = true;
        }
    }
}
