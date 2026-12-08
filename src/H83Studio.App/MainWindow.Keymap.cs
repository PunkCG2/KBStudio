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
    // ───────────────────────── Win/Mac mode and layer groups ─────────────────────────

    private H83Studio.Core.Lighting.LayerStateInfo? _mode;   // last state read from the keyboard (add-on v3), null when unknown
    private readonly DispatcherTimer _modeTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <summary>Layers of each mode on the H83 Pro: the Win/Mac switch picks base layer 0 or 2; Fn adds 1.</summary>
    private static readonly (string Name, int[] Layers)[] Modes = [("Windows", [0, 1]), ("Mac", [2, 3])];

    private bool? ActiveIsMac => _mode?.IsMac;

    private void BuildLayerButtons()
    {
        var s = _session;
        LayerButtons.Items.Clear();
        if (s is null) return;
        bool known = ActiveIsMac is not null;
        BothModesBox.Visibility = known ? Visibility.Visible : Visibility.Collapsed;
        bool showAll = !known || BothModesBox.IsChecked == true;
        foreach (var (name, layers) in Modes)
        {
            bool active = known && (name == "Mac") == ActiveIsMac;
            if (!showAll && !active) continue;
            var header = new TextBlock
            {
                Text = active ? L.T($"{name} (activo):", $"{name} (active):") : $"{name}:",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(LayerButtons.Items.Count == 0 ? 0 : 14, 0, 6, 0),
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                Opacity = active || !known ? 1 : 0.7,
            };
            LayerButtons.Items.Add(header);
            foreach (var l in layers.Where(l => l < s.LayerCount))
            {
                int layer = l;
                bool isBase = l % 2 == 0;
                var rb = new RadioButton
                {
                    Content = isBase ? $"{l} · base" : $"{l} · Fn",
                    GroupName = "layers",
                    Margin = new Thickness(0, 0, 6, 0),
                    IsChecked = l == _layer,
                    Style = TryFindResource(typeof(ToggleButton)) as Style,
                    ToolTip = isBase ? L.T($"Capa {l}: teclas normales en modo {name}", $"Layer {l}: normal keys in {name} mode") : L.T($"Capa {l}: mientras mantienes Fn en modo {name}", $"Layer {l}: while holding Fn in {name} mode"),
                };
                rb.Checked += (_, _) => { _layer = layer; RefreshKeymap(); };
                LayerButtons.Items.Add(rb);
            }
        }
        // Layers beyond the two modes (keyboards with more than 4 layers)
        for (int l = 4; l < s.LayerCount; l++)
        {
            int layer = l;
            var rb = new RadioButton { Content = l.ToString(), GroupName = "layers", Margin = new Thickness(0, 0, 6, 0), IsChecked = l == _layer, Style = TryFindResource(typeof(ToggleButton)) as Style };
            rb.Checked += (_, _) => { _layer = layer; RefreshKeymap(); };
            LayerButtons.Items.Add(rb);
        }
    }

    /// <summary>Reads the Win/Mac switch; when it changes, shows that mode's layers (keeping Fn/base).</summary>
    private void PollLayerState()
    {
        if (_session is null || _connecting || FirmwareView.IsBusy) return;
        H83Studio.Core.Lighting.LayerStateInfo? now;
        try { now = _session.ReadLayerState(); }
        catch (Exception) { return; } // disconnects are handled by the connection timer
        bool? wasMac = ActiveIsMac;
        _mode = now;
        if (now is null || wasMac == now.Value.IsMac) return;
        if (BothModesBox.IsChecked != true || wasMac is null)
        {
            int offset = _layer % 2;                 // keep "base" or "Fn"
            if (_layer < 4) _layer = (now.Value.IsMac ? 2 : 0) + offset;
        }
        BuildLayerButtons();
        RefreshKeymap();
    }

    private void BothModes_Changed(object sender, RoutedEventArgs e)
    {
        if (_session is null) return;
        if (BothModesBox.IsChecked != true && ActiveIsMac is bool mac && _layer < 4) _layer = (mac ? 2 : 0) + _layer % 2;
        BuildLayerButtons();
        RefreshKeymap();
    }

    private void PopulateFromSession()
    {
        var s = _session!;
        _keymapVersion++;
        _mode = null;
        PollLayerState();
        BuildLayerButtons();
        if (_layer >= s.LayerCount) _layer = 0;

        RefreshKeymap();
        BuildPicker();
        PopulateLighting();
        PerKeyView.Load(s, _def, (r, c) => Label(s.Keymap[0, r, c]));
        PopulateMacros();
        RefreshBackups();
        // Connect, reload or backup restore: the keyboard now holds what was just read, so earlier steps no longer apply.
        _h83Undo.Clear();
        UpdateUndoUi();
        DeviceInfoText.Text =
            L.T($"VID 0x{_def.VendorId:X4} · PID 0x{_def.ProductId:X4} · matriz {_def.Rows}×{_def.Cols} · {s.LayerCount} capas\n", $"VID 0x{_def.VendorId:X4} · PID 0x{_def.ProductId:X4} · matrix {_def.Rows}×{_def.Cols} · {s.LayerCount} layers\n") +
            L.T($"{s.MacroCount} macros ({s.MacroBufferSize} bytes) · VIA protocolo {s.ProtocolVersion}", $"{s.MacroCount} macros ({s.MacroBufferSize} bytes) · VIA protocol {s.ProtocolVersion}");
    }

    // ───────────────────────── Keymap ─────────────────────────

    private void RefreshKeymap()
    {
        if (_session is null) return;
        foreach (var k in _def.Keys)
        {
            var v = _session.Keymap[_layer, k.Row, k.Col];
            var tip = L.T($"{_catalog.ToCode(v)}  ·  matriz {k.Row},{k.Col}", $"{_catalog.ToCode(v)}  ·  matrix {k.Row},{k.Col}");
            if (_catalog.Explain(v) is { } why) tip = $"{why}\n{tip}";
            Keyboard.SetKeyLabel(k.Row, k.Col, Label(v), tip);
        }
        for (int e = 0; e < _session.Encoders.GetLength(1); e++)
            foreach (var cw in new[] { false, true })
            {
                var v = _session.Encoders[_layer, e, cw ? 1 : 0];
                Keyboard.SetEncoderLabel(e, cw, Label(v), _catalog.ToCode(v));
            }
        UpdateSelectionVisual();
        // Scanning every key of every layer is costly: recompute only when the keymap or the Win/Mac mode changed.
        var key = (_keymapVersion, ActiveIsMac);
        if (key != _layerHelpKey) { _layerHelp = DescribeLayerAccess(); _layerHelpKey = key; }
        LayerHelpText.Text = _layerHelp;
    }

    /// <summary>Explains how each layer is reached, based on the layer keys in the keymap.</summary>
    private int _keymapVersion;                       // bumped whenever the cached keymap changes
    private (int, bool?) _layerHelpKey = (-1, null);
    private string _layerHelp = "";

    private string DescribeLayerAccess()
    {
        var s = _session!;
        // The H83 Pro's Win/Mac switch selects the base layer: 0 = Windows, 2 = Mac (Fn then gives 1 or 3).
        var parts = new List<string>();
        if (ActiveIsMac is bool mac)
            parts.Add(L.T($"El interruptor está en {(mac ? "Mac" : "Win")}: el teclado usa las capas {(mac ? "2 y 3" : "0 y 1")}.", $"The switch is on {(mac ? "Mac" : "Win")}: the keyboard uses layers {(mac ? "2 and 3" : "0 and 1")}."));
        parts.Add(L.T("Capa 0: base de Windows (interruptor en Win).", "Layer 0: Windows base (switch on Win)."));
        for (int target = 1; target < s.LayerCount; target++)
        {
            if (target == 2)
            {
                parts.Add(L.T("Capa 2: base de Mac (interruptor en Mac).", "Layer 2: Mac base (switch on Mac)."));
                continue;
            }
            var ways = new List<string>();
            for (int l = 0; l < s.LayerCount; l++)
                foreach (var k in _def.Keys)
                {
                    var code = _catalog.ToCode(s.Keymap[l, k.Row, k.Col]);
                    if (LayerArgument(code) != target || !IsLayerKey(code)) continue;
                    var baseLabel = _catalog.ToLabel(s.Keymap[0, k.Row, k.Col]);
                    ways.Add(l == 0 ? L.T($"{code} en la tecla {baseLabel}", $"{code} on key {baseLabel}") : L.T($"{code} en la capa {l} (tecla {baseLabel})", $"{code} on layer {l} (key {baseLabel})"));
                }
            parts.Add(ways.Count > 0
                ? L.T($"Capa {target}: {string.Join(", ", ways.Distinct())}.", $"Layer {target}: {string.Join(", ", ways.Distinct())}.")
                : L.T($"Capa {target}: sin acceso. Para usarla, pon MO({target}) (mientras mantienes) o TG({target}) (activa/desactiva) en una tecla de otra capa, por ejemplo en la capa 1.", $"Layer {target}: no access. To use it, put MO({target}) (while held) or TG({target}) (toggle) on a key in another layer, for example layer 1."));
        }
        return string.Join("  ", parts) + L.T("  Las teclas transparentes (KC_TRNS) usan lo que haya en la capa base activa.", "  Transparent keys (KC_TRNS) use whatever is on the active base layer.");
    }

    private static bool IsLayerKey(string code) =>
        code.StartsWith("MO(") || code.StartsWith("TG(") || code.StartsWith("TO(") || code.StartsWith("TT(") ||
        code.StartsWith("OSL(") || code.StartsWith("LT(") || code.StartsWith("DF(") || code.StartsWith("LM(");

    private void Select(KeyPosition k)
    {
        _selectedKey = k;
        _selectedEncoder = null;
        UpdateSelectionVisual();
    }

    private void SelectEncoder(int e, bool cw)
    {
        _selectedEncoder = (e, cw);
        _selectedKey = null;
        UpdateSelectionVisual();
    }

    private void UpdateSelectionVisual()
    {
        var keyBtn = _selectedKey is { } k ? Keyboard.KeyButton(k.Row, k.Col) : null;
        var encBtn = _selectedEncoder is { } e ? Keyboard.EncoderButton(e.Encoder, e.Clockwise) : null;
        Keyboard.SetSelected(b => b == keyBtn || b == encBtn);

        if (_session is null) { SelectionText.Text = ""; return; }
        if (_selectedKey is { } sk)
            SelectionText.Text = L.T($"Tecla {sk.Row},{sk.Col}: {_catalog.ToCode(_session.Keymap[_layer, sk.Row, sk.Col])} — elige un reemplazo abajo", $"Key {sk.Row},{sk.Col}: {_catalog.ToCode(_session.Keymap[_layer, sk.Row, sk.Col])} — pick a replacement below");
        else if (_selectedEncoder is { } se)
            SelectionText.Text = L.T($"Perilla {(se.Clockwise ? "derecha" : "izquierda")}: {_catalog.ToCode(_session.Encoders[_layer, se.Encoder, se.Clockwise ? 1 : 0])}", $"Knob {(se.Clockwise ? "right" : "left")}: {_catalog.ToCode(_session.Encoders[_layer, se.Encoder, se.Clockwise ? 1 : 0])}");
        else
            SelectionText.Text = L.T("Haz clic en una tecla para cambiarla.", "Click a key to change it.");
        ManualCodeBox.Text = "";
    }

    private ushort? _keyClipboard;

    /// <summary>Right click on a key: selects it and offers the assignments that need no picker.</summary>
    private ContextMenu? KeyMenu(KeyPosition k)
    {
        if (_session is not { } s) return null;
        Select(k);
        ushort now = s.Keymap[_layer, k.Row, k.Col];
        _catalog.TryParse("KC_TRNS", out var Transparent);
        _catalog.TryParse("KC_NO", out var None);
        var menu = new ContextMenu();
        if (_layer > 0)
            menu.Items.Add(Controls.KeyboardView.MenuItem(L.T("Transparente (usa la capa de abajo)", "Transparent (uses the layer below)"),
                () => Assign(Transparent, advance: false), now != Transparent, ""));
        menu.Items.Add(Controls.KeyboardView.MenuItem(L.T("Sin función", "No function"), () => Assign(None, advance: false), now != None, ""));
        menu.Items.Add(new Separator());
        menu.Items.Add(Controls.KeyboardView.MenuItem(L.T("Copiar asignación", "Copy assignment"), () =>
        {
            _keyClipboard = now;
            Message(L.T($"Copiado: {_catalog.ToCode(now)}.", $"Copied: {_catalog.ToCode(now)}."));
        }, true, ""));
        menu.Items.Add(Controls.KeyboardView.MenuItem(
            _keyClipboard is { } c ? L.T($"Pegar asignación ({_catalog.ToCode(c)})", $"Paste assignment ({_catalog.ToCode(c)})") : L.T("Pegar asignación", "Paste assignment"),
            () => { if (_keyClipboard is { } v) Assign(v, advance: false); }, _keyClipboard is not null, ""));
        return menu;
    }

    private void Assign(ushort keycode, bool advance = true)
    {
        if (_session is not { } session) return;
        var before = H83Keys(session);
        int layer = _layer;
        if (_selectedKey is { } k)
        {
            ushort old = session.Keymap[layer, k.Row, k.Col];
            if (!Device(s => s.SetKey(_layer, k.Row, k.Col, keycode), L.T($"Capa {_layer}, tecla {k.Row},{k.Col} → {_catalog.ToCode(keycode)}", $"Layer {_layer}, key {k.Row},{k.Col} → {_catalog.ToCode(keycode)}"))) return;
            RecordH83(L.T($"capa {layer}: {OneLine(_catalog.ToLabel(old))} → {OneLine(_catalog.ToLabel(keycode))}", $"layer {layer}: {OneLine(_catalog.ToLabel(old))} → {OneLine(_catalog.ToLabel(keycode))}"), before, H83Keys(session));
            _keymapVersion++;
            // Advance to the next key in layout order for fast editing (not from the right-click menu).
            int i = _def.Keys.ToList().IndexOf(k);
            if (advance) _selectedKey = i >= 0 && i + 1 < _def.Keys.Count ? _def.Keys[i + 1] : null;
        }
        else if (_selectedEncoder is { } e)
        {
            ushort old = session.Encoders[layer, e.Encoder, e.Clockwise ? 1 : 0];
            if (!Device(s => s.SetEncoder(_layer, e.Encoder, e.Clockwise, keycode), L.T($"Perilla → {_catalog.ToCode(keycode)}", $"Knob → {_catalog.ToCode(keycode)}"))) return;
            RecordH83(L.T($"capa {layer}, perilla {(e.Clockwise ? "derecha" : "izquierda")}: {OneLine(_catalog.ToLabel(old))} → {OneLine(_catalog.ToLabel(keycode))}",
                          $"layer {layer}, knob {(e.Clockwise ? "right" : "left")}: {OneLine(_catalog.ToLabel(old))} → {OneLine(_catalog.ToLabel(keycode))}"), before, H83Keys(session));
        }
        else
        {
            Message(L.T("Primero selecciona una tecla o un giro de la perilla.", "First select a key or a knob turn."));
            return;
        }
        RefreshKeymap();
    }

    private Controls.PickerFilter? _pickerFilter;
    private IReadOnlyDictionary<(string Category, string Code), string>? _keycodeSearch;

    /// <summary>
    /// Builds every picker button once; the search box only shows or hides them (Controls.PickerFilter), so typing
    /// never rebuilds the picker. Rebuilt when the keyboard or the macro names change.
    /// </summary>
    private void BuildPicker()
    {
        _pickerFilter ??= new Controls.PickerFilter(SearchBox, SearchClearButton, PickerTabs, SearchEmptyText);
        _keycodeSearch ??= PickerSearch.KeycodeIndex();
        int selected = Math.Max(0, PickerTabs.SelectedIndex);
        PickerTabs.Items.Clear();
        _pickerFilter.Clear();
        int macroCount = _session?.MacroCount ?? 16;
        var pickerStyle = (Style)FindResource("PickerKey");
        foreach (var cat in _catalog.Categories)
        {
            var panel = new WrapPanel();
            IEnumerable<KeycodeEntry> entries = cat.Keycodes;
            if (cat.Id == "macro") entries = entries.Take(macroCount);
            if (cat.Id == "layers" && _session is not null)
                entries = entries.Where(e => LayerArgument(e.Code) is not int n || n < _session.LayerCount);
            var keys = new List<(Button, string)>();
            foreach (var entry in entries)
            {
                var label = Label(entry.Value);
                var b = new Button
                {
                    Content = label.Length == 0 ? " " : label,
                    ToolTip = entry.Title is null ? entry.Code : $"{entry.Title}\n{entry.Code}",
                    Style = pickerStyle,
                };
                b.Click += (_, _) => Assign(entry.Value);
                panel.Children.Add(b);
                // Both languages, code and explanation from the index; plus the cap label (macro names).
                var text = _keycodeSearch.TryGetValue((cat.Id, entry.Code), out var indexed) ? indexed
                    : PickerSearch.Index(entry.Code, entry.Label, entry.Title, cat.Label);
                keys.Add((b, $"{text} {PickerSearch.Normalize(label)}"));
            }
            var tab = new TabItem { Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalAlignment = VerticalAlignment.Top } };
            PickerTabs.Items.Add(tab);
            _pickerFilter.Add(tab, cat.Label, keys);
        }
        PickerTabs.SelectedIndex = Math.Min(selected, PickerTabs.Items.Count - 1);
        _pickerFilter.Apply();
    }

    /// <summary>Key label; macro keys show the macro's name when it has one.</summary>
    private string Label(ushort v)
    {
        var code = _catalog.ToCode(v);
        if (code.StartsWith("MACRO(") && LayerArgument(code) is int n && NameStore.Macros.Get(n) is { } name)
            return $"M{n}\n{name}";
        return _catalog.ToLabel(v);
    }

    private static int? LayerArgument(string code)
    {
        int open = code.IndexOf('('), comma = code.IndexOf(','), close = code.IndexOf(')');
        if (open < 0) return null;
        int end = comma > open ? comma : close;
        return int.TryParse(code[(open + 1)..end], out var n) ? n : null;
    }

    private void AssignManual_Click(object sender, RoutedEventArgs e) => AssignManual();

    private void ManualCodeBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) AssignManual();
    }

    private void AssignManual()
    {
        if (_catalog.TryParse(ManualCodeBox.Text, out var v)) Assign(v);
        else Message(L.T($"Código no reconocido: '{ManualCodeBox.Text}'.", $"Unrecognized code: '{ManualCodeBox.Text}'."));
    }
}
