using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using H83Studio.Core;
using H83Studio.Core.Hid;
using H83Studio.Core.Keycodes;
using H83Studio.Core.Macros;

namespace H83Studio.App.Controls;

/// <summary>
/// Block-based macro editor: a palette of block types, a drag-and-drop sequence, a property panel for the
/// selected block, a recorder that turns real typing into blocks, and an advanced text mode.
/// </summary>
public partial class MacroEditor : UserControl
{
    private const string DragFormat = "H83Studio.MacroBlock";

    private sealed record BlockStyle(string Title, string Glyph, Color Color, string Help);

    private static readonly Dictionary<MacroStepKind, BlockStyle> Styles = new()
    {
        [MacroStepKind.Text] = new(L.T("Escribir", "Type"), "", Color.FromRgb(0x42, 0x8B, 0xFF), L.T("Escribe un texto (letras, números, espacios).", "Types text (letters, numbers, spaces).")),
        [MacroStepKind.Tap] = new(L.T("Pulsar", "Tap"), "", Color.FromRgb(0x9E, 0xA7, 0xB3), L.T("Pulsa y suelta una tecla.", "Presses and releases a key.")),
        [MacroStepKind.Combo] = new(L.T("Combinación", "Combo"), "", Color.FromRgb(0xB3, 0x7F, 0xEB), L.T("Pulsa varias teclas juntas, como Ctrl + C.", "Presses several keys together, like Ctrl + C.")),
        [MacroStepKind.Down] = new(L.T("Mantener", "Hold"), "", Color.FromRgb(0x4C, 0xAF, 0x50), L.T("Deja una tecla pulsada hasta un bloque «Soltar».", "Keeps a key pressed until a \"Release\" block.")),
        [MacroStepKind.Up] = new(L.T("Soltar", "Release"), "", Color.FromRgb(0xFF, 0x98, 0x00), L.T("Suelta una tecla que estaba mantenida.", "Releases a key that was being held.")),
        [MacroStepKind.Delay] = new(L.T("Esperar", "Wait"), "", Color.FromRgb(0xFF, 0xD5, 0x4F), L.T("Pausa antes del siguiente bloque.", "Pauses before the next block.")),
        [MacroStepKind.Mouse] = new(L.T("Ratón", "Mouse"), "", Color.FromRgb(0x26, 0xA6, 0x9A), L.T("Hace clic, pulsa o suelta un botón del ratón.", "Clicks, presses or releases a mouse button.")),
    };

    private KeycodeCatalog _catalog = KeycodeCatalog.Default;
    private MacroRecorder _recorder = new(KeycodeCatalog.Default);
    private Func<IReadOnlyList<string>, int>? _bytesFor;
    private int _bufferSize;

    private readonly List<List<MacroStep>> _macros = [];
    private List<string> _savedTexts = [];
    private int _current = -1;
    private int _selected = -1;
    private bool _syncingText;

    // Drag state
    private Point _dragStart;
    private object? _dragPayload; // MacroStepKind (new block) or int (index being moved)
    private readonly Rectangle _insertMarker = new() { Width = 4, Height = 54, RadiusX = 2, RadiusY = 2, Margin = new Thickness(0, 4, 6, 4) };

    // Keyboard capture state
    private bool _hooked;
    private enum CaptureMode { None, Record, SingleKey, Combo }
    private CaptureMode _capture;
    private readonly List<KeyEvent> _events = [];
    private readonly HashSet<byte> _captureHeld = [];
    private List<MacroStep> _recordBase = [];
    private Action<byte>? _onSingleKey;
    private Action<List<string>>? _onCombo;

    /// <summary>Where macro names are kept (each keyboard has its own).</summary>
    public NameStore Names { get; set; } = NameStore.Macros;
    private NameStore _names => Names;
    private bool _loadingName;

    /// <summary>Raised when a macro is renamed (index, new name or null).</summary>
    public event Action<int, string?>? MacroRenamed;

    /// <summary>Raised with the text of every macro when the user clicks Save.</summary>
    public event Action<List<string>>? SaveRequested;

    /// <summary>Raised with a status message for the user (library save, export, import).</summary>
    public event Action<string>? Message;

    private bool _supportsMouse;
    private bool _forceDirty;

    /// <summary>
    /// True when the keyboard can run mouse blocks in macros (the AK992). Only then does the palette offer the
    /// «Ratón» block; the H83 editor never shows it.
    /// </summary>
    public bool SupportsMouse
    {
        get => _supportsMouse;
        set
        {
            if (_supportsMouse == value) return;
            _supportsMouse = value;
            Palette.Children.Clear();
            BuildPalette();
            if (value && AdvancedBox.ToolTip is string tip)
                AdvancedBox.ToolTip = tip + L.T(" · {@LEFT} clic · {+@LEFT}/{-@LEFT} pulsar/soltar botón (LEFT, RIGHT, MIDDLE, BACK, FORWARD)",
                    " · {@LEFT} click · {+@LEFT}/{-@LEFT} press/release button (LEFT, RIGHT, MIDDLE, BACK, FORWARD)");
        }
    }

    public MacroEditor()
    {
        InitializeComponent();
        AdvancedBox.ToolTip = L.T("{KC_ENT} tecla · {KC_LCTL,KC_C} combinación · {+KC_LSFT}/{-KC_LSFT} mantener/soltar · {100} espera · \\{ \\} llaves",
            "{KC_ENT} key · {KC_LCTL,KC_C} combo · {+KC_LSFT}/{-KC_LSFT} hold/release · {100} wait · \\{ \\} braces");
        _insertMarker.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "AccentBrush");
        BuildPalette();
        UpdateRecordButton();
        Loaded += (_, _) => AttachHook();
        Unloaded += (_, _) => { StopCapture(); if (_hooked) ComponentDispatcher.ThreadPreprocessMessage -= OnPreprocessMessage; _hooked = false; };
        IsVisibleChanged += (_, _) => { if (!IsVisible) StopCapture(); };
    }

    // ───────────────────────── Public API ─────────────────────────

    public void Load(KeycodeCatalog catalog, IReadOnlyList<string> macros, int bufferSize, Func<IReadOnlyList<string>, int> bytesFor)
    {
        StopCapture();
        _catalog = catalog;
        _recorder = new MacroRecorder(catalog);
        _bufferSize = bufferSize;
        _bytesFor = bytesFor;
        _macros.Clear();
        foreach (var text in macros)
        {
            try { _macros.Add(MacroSteps.Parse(text)); }
            catch (FormatException) { _macros.Add([MacroStep.TextStep(text)]); }
        }
        _savedTexts = Texts();
        _forceDirty = false;
        int keep = Math.Clamp(_current, 0, Math.Max(0, _macros.Count - 1));
        _current = -1;
        RefreshList();
        MacroList.SelectedIndex = _macros.Count > 0 ? keep : -1;
    }

    /// <summary>Marks the current content as saved on the keyboard.</summary>
    public void MarkSaved()
    {
        _savedTexts = Texts();
        _forceDirty = false;
        RefreshUsage();
    }

    /// <summary>Shows the macros as not saved even if their text did not change (e.g. a setting that changes how they compile).</summary>
    public void MarkUnsaved()
    {
        _forceDirty = true;
        RefreshUsage();
    }

    private List<string> Texts() => _macros.Select(MacroSteps.ToText).ToList();

    /// <summary>True when the editor holds edits that were not saved to the keyboard.</summary>
    public bool HasUnsavedChanges => _forceDirty || !Texts().SequenceEqual(_savedTexts);

    // ───────────────────────── Macro list ─────────────────────────

    private void RefreshList()
    {
        int sel = MacroList.SelectedIndex;
        MacroList.Items.Clear();
        for (int i = 0; i < _macros.Count; i++)
        {
            var preview = _macros[i].Count == 0 ? L.T("vacía", "empty") : string.Join("  ", _macros[i].Select(Summary));
            var row = new StackPanel { Margin = new Thickness(0, 2, 0, 2) };
            row.Children.Add(new TextBlock { Text = ListTitle(i), FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            row.Children.Add(new TextBlock
            {
                Text = preview, Opacity = _macros[i].Count == 0 ? 0.45 : 0.75, FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            MacroList.Items.Add(new ListBoxItem { Content = row, Padding = new Thickness(8, 4, 6, 4), ToolTip = ListTitle(i) });
        }
        if (sel >= 0 && sel < MacroList.Items.Count) MacroList.SelectedIndex = sel;
        RefreshUsage();
    }

    private string ListTitle(int i) => _names.Get(i) is { } n ? $"M{i} · {n}" : $"M{i}";

    private void RefreshListItem(int i)
    {
        if (i < 0 || i >= MacroList.Items.Count) return;
        var item = (ListBoxItem)MacroList.Items[i];
        item.ToolTip = ListTitle(i);
        if (item.Content is StackPanel row && row.Children[1] is TextBlock preview)
        {
            ((TextBlock)row.Children[0]).Text = ListTitle(i);
            preview.Text = _macros[i].Count == 0 ? L.T("vacía", "empty") : string.Join("  ", _macros[i].Select(Summary));
            preview.Opacity = _macros[i].Count == 0 ? 0.45 : 0.75;
        }
    }

    private void MacroList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MacroList.SelectedIndex < 0 || MacroList.SelectedIndex == _current) return;
        StopCapture();
        _current = MacroList.SelectedIndex;
        _selected = -1;
        TitleText.Text = $"M{_current}";
        _loadingName = true;
        MacroNameBox.Text = _names.Get(_current) ?? "";
        _loadingName = false;
        NameHint.Visibility = MacroNameBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        RenderSteps();
        SyncAdvancedText();
    }

    private void MacroNameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        NameHint.Visibility = MacroNameBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_loadingName || _current < 0) return;
        _names.Set(_current, MacroNameBox.Text);
        RefreshListItem(_current);
        MacroRenamed?.Invoke(_current, _names.Get(_current));
    }

    private void RefreshUsage()
    {
        if (_bytesFor is null) return;
        var texts = Texts();
        try
        {
            int used = _bytesFor(texts);
            UsageBar.Value = _bufferSize > 0 ? Math.Min(1, (double)used / _bufferSize) : 0;
            UsageText.Text = used > _bufferSize
                ? L.T($"Usado {used} de {_bufferSize} bytes: sobran {used - _bufferSize}. Acorta las macros para poder guardar.",
                      $"Used {used} of {_bufferSize} bytes: {used - _bufferSize} too many. Shorten the macros to be able to save.")
                : L.T($"Usado {used} de {_bufferSize} bytes", $"Used {used} of {_bufferSize} bytes");
            if (used > _bufferSize) UsageText.Foreground = Brushes.OrangeRed;
            else UsageText.ClearValue(TextBlock.ForegroundProperty);
            SaveButton.IsEnabled = used <= _bufferSize;
        }
        catch (FormatException ex)
        {
            UsageText.Text = ex.Message;
            UsageText.Foreground = Brushes.OrangeRed;
            SaveButton.IsEnabled = false;
        }
        DirtyText.Visibility = !_forceDirty && texts.SequenceEqual(_savedTexts) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        StopCapture();
        SaveRequested?.Invoke(Texts());
    }

    private List<MacroStep> Steps => _current >= 0 ? _macros[_current] : [];

    private void Changed(bool rerender = true)
    {
        if (rerender) RenderSteps();
        RefreshListItem(_current);
        RefreshUsage();
        SyncAdvancedText();
    }

    // ───────────────────────── Palette ─────────────────────────

    private void BuildPalette()
    {
        foreach (var (kind, style) in Styles)
        {
            if (kind == MacroStepKind.Mouse && !SupportsMouse) continue;
            var chip = MakeChip(style, null);
            chip.ToolTip = style.Help;
            chip.Cursor = Cursors.Hand;
            chip.Margin = new Thickness(0, 0, 8, 6);
            chip.MouseLeftButtonDown += (_, e) => { _dragStart = e.GetPosition(this); _dragPayload = kind; };
            chip.MouseMove += (_, e) => TryStartDrag(chip, e);
            chip.MouseLeftButtonUp += (_, _) =>
            {
                if (_dragPayload is MacroStepKind k) { InsertNew(k, Steps.Count); }
                _dragPayload = null;
            };
            Palette.Children.Add(chip);
        }
    }

    private static MacroStep NewStep(MacroStepKind kind) => kind switch
    {
        MacroStepKind.Text => MacroStep.TextStep(""),
        MacroStepKind.Tap => MacroStep.TapStep("KC_ENT"),
        MacroStepKind.Combo => MacroStep.ComboStep("KC_LCTL", "KC_C"),
        MacroStepKind.Down => MacroStep.DownStep("KC_LSFT"),
        MacroStepKind.Up => MacroStep.UpStep("KC_LSFT"),
        MacroStepKind.Mouse => MacroStep.MouseStep("LEFT"),
        _ => MacroStep.DelayStep(100),
    };

    private void InsertNew(MacroStepKind kind, int index)
    {
        if (_current < 0) return;
        Steps.Insert(Math.Clamp(index, 0, Steps.Count), NewStep(kind));
        _selected = Math.Clamp(index, 0, Steps.Count - 1);
        Changed();
    }

    // ───────────────────────── Sequence rendering ─────────────────────────

    private void RenderSteps()
    {
        StepsPanel.Children.Clear();
        var steps = Steps;
        for (int i = 0; i < steps.Count; i++)
        {
            int index = i;
            var card = MakeChip(Styles[steps[i].Kind], Detail(steps[i]), withDelete: () => RemoveAt(index), selected: i == _selected);
            card.Margin = new Thickness(0, 4, 6, 4);
            card.Cursor = Cursors.Hand;
            card.Tag = i;
            card.MouseLeftButtonDown += (_, e) => { _dragStart = e.GetPosition(this); _dragPayload = index; e.Handled = true; };
            card.MouseMove += (_, e) => TryStartDrag(card, e);
            card.MouseLeftButtonUp += (_, e) =>
            {
                if (_dragPayload is int) Select(index);
                _dragPayload = null;
                e.Handled = true;
            };
            StepsPanel.Children.Add(card);
        }
        EmptyHint.Visibility = steps.Count == 0 && _capture != CaptureMode.Record ? Visibility.Visible : Visibility.Collapsed;
        RenderProperties();
    }

    private void Select(int index)
    {
        _selected = index;
        RenderSteps();
    }

    private void RemoveAt(int index)
    {
        if (index < 0 || index >= Steps.Count) return;
        Steps.RemoveAt(index);
        if (_selected >= Steps.Count) _selected = Steps.Count - 1;
        else if (_selected > index) _selected--;
        Changed();
    }

    private void Sequence_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _selected = -1;
        RenderSteps();
    }

    /// <summary>A block card: colored strip, icon, title and optional detail.</summary>
    private Border MakeChip(BlockStyle style, string? detail, Action? withDelete = null, bool selected = false)
    {
        var accent = new SolidColorBrush(style.Color);
        var icon = new TextBlock
        {
            Text = style.Glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 15,
            Foreground = accent, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
        };
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock { Text = style.Title, FontWeight = FontWeights.SemiBold, FontSize = 12 });
        if (detail is not null)
            texts.Children.Add(new TextBlock { Text = detail, FontSize = 13, MaxWidth = 220, TextTrimming = TextTrimming.CharacterEllipsis });

        var content = new DockPanel();
        if (withDelete is not null)
        {
            var del = new Button
            {
                Content = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10 },
                Padding = new Thickness(4), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), ToolTip = L.T("Quitar bloque", "Remove block"), Focusable = false,
            };
            del.Click += (_, _) => withDelete();
            del.PreviewMouseLeftButtonDown += (_, e) => { _dragPayload = null; };
            DockPanel.SetDock(del, Dock.Right);
            content.Children.Add(del);
        }
        DockPanel.SetDock(icon, Dock.Left);
        content.Children.Add(icon);
        content.Children.Add(texts);

        var card = new Border
        {
            Child = content,
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, style.Color.R, style.Color.G, style.Color.B)),
            BorderThickness = selected ? new Thickness(2) : new Thickness(1, 1, 1, 1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 7, 6, 7),
            MinHeight = 46,
        };
        card.SetResourceReference(Border.BackgroundProperty, "BlockBrush");
        if (selected) card.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        return card;
    }

    private string KeyLabel(string code)
    {
        if (!_catalog.TryParse(code, out var v)) return code;
        var label = _catalog.ToLabel(v);
        var lines = label.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return lines.Length == 0 ? code : lines[^1];
    }

    private string Detail(MacroStep s) => s.Kind switch
    {
        MacroStepKind.Text => s.Text.Length == 0 ? L.T("(vacío)", "(empty)") : $"“{s.Text}”",
        MacroStepKind.Combo => string.Join(" + ", s.KeyList.Select(KeyLabel)),
        MacroStepKind.Delay => $"{s.DelayMs} ms",
        MacroStepKind.Mouse => MouseDetail(s),
        _ => s.KeyList.Count > 0 ? KeyLabel(s.KeyList[0]) : "?",
    };

    private static string MouseDetail(MacroStep s)
    {
        var button = MacroMouse.Label(s.KeyList.FirstOrDefault() ?? "?");
        return s.Mouse switch
        {
            MacroMouseAction.Down => L.T($"Pulsar {button}", $"Press {button}"),
            MacroMouseAction.Up => L.T($"Soltar {button}", $"Release {button}"),
            _ => L.T($"Clic {button}", $"{button} click"),
        };
    }

    private string Summary(MacroStep s) => s.Kind switch
    {
        MacroStepKind.Text => s.Text,
        MacroStepKind.Tap => $"[{Detail(s)}]",
        MacroStepKind.Combo => $"[{Detail(s)}]",
        MacroStepKind.Down => $"[↓{Detail(s)}]",
        MacroStepKind.Up => $"[↑{Detail(s)}]",
        MacroStepKind.Mouse => $"[🖱{Detail(s)}]",
        _ => $"⏱{s.DelayMs}",
    };

    // ───────────────────────── Drag and drop ─────────────────────────

    private void TryStartDrag(FrameworkElement source, MouseEventArgs e)
    {
        if (_dragPayload is null || e.LeftButton != MouseButtonState.Pressed) return;
        var d = e.GetPosition(this) - _dragStart;
        if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var payload = _dragPayload;
        _dragPayload = null;
        if (_current < 0) return;
        source.Opacity = 0.5;
        try { DragDrop.DoDragDrop(source, new DataObject(DragFormat, payload), DragDropEffects.Move | DragDropEffects.Copy); }
        finally
        {
            source.Opacity = 1;
            RemoveMarker();
        }
    }

    private int DropIndex(DragEventArgs e)
    {
        int index = 0;
        foreach (UIElement child in StepsPanel.Children)
        {
            if (child == _insertMarker || child is not FrameworkElement fe) continue;
            var p = e.GetPosition(fe);
            if (p.Y < 0 || (p.Y <= fe.ActualHeight && p.X < fe.ActualWidth / 2)) return index;
            index++;
        }
        return index;
    }

    private void Sequence_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DragFormat)) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
        e.Effects = e.Data.GetData(DragFormat) is int ? DragDropEffects.Move : DragDropEffects.Copy;
        RemoveMarker();
        int index = DropIndex(e);
        StepsPanel.Children.Insert(Math.Min(index, StepsPanel.Children.Count), _insertMarker);
        EmptyHint.Visibility = Visibility.Collapsed;
        e.Handled = true;
    }

    private void Sequence_DragLeave(object sender, DragEventArgs e) => RemoveMarker();

    private void RemoveMarker() => StepsPanel.Children.Remove(_insertMarker);

    private void Sequence_Drop(object sender, DragEventArgs e)
    {
        RemoveMarker();
        int index = DropIndex(e);
        switch (e.Data.GetData(DragFormat))
        {
            case MacroStepKind kind:
                InsertNew(kind, index);
                break;
            case int from when from >= 0 && from < Steps.Count:
                var step = Steps[from];
                Steps.RemoveAt(from);
                if (index > from) index--;
                Steps.Insert(Math.Clamp(index, 0, Steps.Count), step);
                _selected = Steps.IndexOf(step);
                Changed();
                break;
        }
        e.Handled = true;
    }

    // ───────────────────────── Property panel ─────────────────────────

    private void RenderProperties()
    {
        if (_selected < 0 || _selected >= Steps.Count)
        {
            PropertyHost.Content = new TextBlock
            {
                Text = Steps.Count == 0 ? L.T("Añade bloques para construir la macro.", "Add blocks to build the macro.") : L.T("Haz clic en un bloque para editarlo. Arrástralo para cambiar su orden.", "Click a block to edit it. Drag it to change its order."),
                Opacity = 0.6, TextWrapping = TextWrapping.Wrap,
            };
            return;
        }
        var step = Steps[_selected];
        var style = Styles[step.Kind];
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = $"{style.Title} — {style.Help}", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap });

        switch (step.Kind)
        {
            case MacroStepKind.Text:
                var box = new TextBox { Text = step.Text, MinWidth = 320 };
                box.TextChanged += (_, _) => Replace(step with { Text = box.Text });
                panel.Children.Add(box);
                panel.Children.Add(Note(L.T("Solo letras sin acentos, números, espacios y signos ASCII. Los signos pueden salir distintos según la distribución de teclado del PC; para «ñ», acentos o símbolos usa bloques de tecla.", "Only unaccented letters, numbers, spaces and ASCII symbols. Symbols may come out different depending on the PC keyboard layout; for \"ñ\", accents or special symbols use key blocks.")));
                Dispatcher.BeginInvoke(() => { box.Focus(); box.CaretIndex = box.Text.Length; });
                break;

            case MacroStepKind.Delay:
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                var slider = new Slider { Minimum = 0, Maximum = 3000, Width = 320, Value = step.DelayMs, TickFrequency = 50, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
                var num = new TextBox { Text = step.DelayMs.ToString(), Width = 70, Margin = new Thickness(10, 0, 4, 0) };
                slider.ValueChanged += (_, _) => { if (!num.IsKeyboardFocused) num.Text = ((int)slider.Value).ToString(); };
                num.TextChanged += (_, _) =>
                {
                    if (!int.TryParse(num.Text, out var ms) || ms < 0) return;
                    Replace(step = step with { DelayMs = Math.Min(ms, 60000) });
                    if (num.IsKeyboardFocused) slider.Value = Math.Min(ms, slider.Maximum);
                };
                row.Children.Add(slider); row.Children.Add(num); row.Children.Add(new TextBlock { Text = "ms", VerticalAlignment = VerticalAlignment.Center });
                panel.Children.Add(row);
                break;

            case MacroStepKind.Combo:
                var keysRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
                for (int k = 0; k < step.KeyList.Count; k++)
                {
                    int ki = k;
                    if (k > 0) keysRow.Children.Add(new TextBlock { Text = "+", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) });
                    var chip = new Button { Content = $"{KeyLabel(step.KeyList[k])}  ✕", ToolTip = L.T("Quitar esta tecla", "Remove this key") };
                    chip.Click += (_, _) =>
                    {
                        var keys = step.KeyList.Where((_, j) => j != ki).ToArray();
                        ReplaceAndRender(keys.Length == 1 ? MacroStep.TapStep(keys[0]) : step with { Keys = keys });
                    };
                    keysRow.Children.Add(chip);
                }
                panel.Children.Add(keysRow);
                var captureCombo = new Button { Content = L.T("⌨ Capturar combinación", "⌨ Capture combo"), HorizontalAlignment = HorizontalAlignment.Left, Focusable = false };
                captureCombo.Click += (_, _) => StartComboCapture(captureCombo, keys =>
                    ReplaceAndRender(keys.Count == 1 ? MacroStep.TapStep(keys[0]) : MacroStep.ComboStep([.. keys])));
                panel.Children.Add(captureCombo);
                panel.Children.Add(Note(L.T("O elige teclas abajo para añadirlas a la combinación:", "Or pick keys below to add them to the combo:")));
                panel.Children.Add(KeyPicker(code => ReplaceAndRender(step with { Keys = [.. step.KeyList, code] })));
                break;

            case MacroStepKind.Mouse:
                var mouseRow = new StackPanel { Orientation = Orientation.Horizontal };
                var action = new ComboBox { Width = 140, Margin = new Thickness(0, 0, 8, 0) };
                foreach (var (a, label) in new[] { (MacroMouseAction.Click, L.T("Clic", "Click")), (MacroMouseAction.Down, L.T("Pulsar", "Press")), (MacroMouseAction.Up, L.T("Soltar", "Release")) })
                    action.Items.Add(new ComboBoxItem { Content = label, Tag = a, IsSelected = step.Mouse == a });
                var buttonBox = new ComboBox { Width = 160 };
                foreach (var (name, _) in MacroMouse.Buttons)
                    buttonBox.Items.Add(new ComboBoxItem { Content = MacroMouse.Label(name), Tag = name, IsSelected = string.Equals(step.KeyList.FirstOrDefault(), name, StringComparison.OrdinalIgnoreCase) });
                action.SelectionChanged += (_, _) => { if (action.SelectedItem is ComboBoxItem { Tag: MacroMouseAction a }) Replace(step = step with { Mouse = a }); };
                buttonBox.SelectionChanged += (_, _) => { if (buttonBox.SelectedItem is ComboBoxItem { Tag: string n }) Replace(step = step with { Keys = [n] }); };
                mouseRow.Children.Add(action);
                mouseRow.Children.Add(new TextBlock { Text = L.T("botón", "button"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
                mouseRow.Children.Add(buttonBox);
                panel.Children.Add(mouseRow);
                panel.Children.Add(Note(L.T("Experimental: los botones del ratón en macros del AK992 todavía no se han probado en el teclado. «Pulsar» deja el botón pulsado hasta un bloque «Soltar».",
                    "Experimental: mouse buttons in AK992 macros have not been tested on the keyboard yet. \"Press\" keeps the button down until a \"Release\" block.")));
                break;

            default: // Tap, Down, Up
                var current = new TextBlock { Text = L.T($"Tecla: {KeyLabel(step.KeyList.FirstOrDefault() ?? "")}", $"Key: {KeyLabel(step.KeyList.FirstOrDefault() ?? "")}"), FontSize = 14, Margin = new Thickness(0, 0, 0, 6) };
                panel.Children.Add(current);
                var capture = new Button { Content = L.T("⌨ Capturar tecla", "⌨ Capture key"), HorizontalAlignment = HorizontalAlignment.Left, Focusable = false };
                capture.Click += (_, _) => StartSingleKeyCapture(capture, hid => ReplaceAndRender(step with { Keys = [_catalog.ToCode(hid)] }));
                panel.Children.Add(capture);
                panel.Children.Add(Note(L.T("O elige una tecla:", "Or pick a key:")));
                panel.Children.Add(KeyPicker(code => ReplaceAndRender(step with { Keys = [code] })));
                break;
        }
        PropertyHost.Content = panel;
    }

    private static TextBlock Note(string text) => new() { Text = text, Opacity = 0.65, Margin = new Thickness(0, 8, 0, 4), TextWrapping = TextWrapping.Wrap };

    /// <summary>Search box + grid of basic keycodes (macros only accept 0x00-0xFF).</summary>
    private FrameworkElement KeyPicker(Action<string> pick)
    {
        var entries = _catalog.Categories.SelectMany(c => c.Keycodes)
            .Where(k => k.Value is > 0x03 and <= 0xFF).GroupBy(k => k.Value).Select(g => g.First()).ToList();
        var search = new TextBox { Width = 220, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = L.T("Buscar tecla: ej. ctrl, f5, enter, vol", "Search key: e.g. ctrl, f5, enter, vol") };
        var wrap = new WrapPanel();
        void Fill()
        {
            wrap.Children.Clear();
            var f = search.Text.Trim();
            foreach (var k in entries.Where(k => f.Length == 0 || k.Code.Contains(f, StringComparison.OrdinalIgnoreCase)
                         || k.Label.Contains(f, StringComparison.OrdinalIgnoreCase) || (k.Title?.Contains(f, StringComparison.OrdinalIgnoreCase) ?? false)))
            {
                var b = new Button { Content = k.Label, ToolTip = k.Title is null ? k.Code : $"{k.Title}\n{k.Code}", Style = (Style)FindResource("PickerKey"), Height = 40, Width = 58 };
                b.Click += (_, _) => pick(k.Code);
                wrap.Children.Add(b);
            }
        }
        search.TextChanged += (_, _) => Fill();
        Fill();
        var root = new StackPanel();
        var searchRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        searchRow.Children.Add(new TextBlock { Text = L.T("🔍 Buscar:", "🔍 Search:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        searchRow.Children.Add(search);
        root.Children.Add(searchRow);
        root.Children.Add(new ScrollViewer { Content = wrap, MaxHeight = 140, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        return root;
    }

    /// <summary>Replaces the selected block without rebuilding the property panel (keeps typing focus).</summary>
    private void Replace(MacroStep step)
    {
        if (_selected < 0 || _selected >= Steps.Count) return;
        Steps[_selected] = step;
        if (StepsPanel.Children.OfType<Border>().FirstOrDefault(b => b.Tag is int i && i == _selected) is { } card)
        {
            var refreshed = MakeChip(Styles[step.Kind], Detail(step), () => RemoveAt((int)card.Tag), selected: true);
            // Detach the new content from its temporary card before moving it: WPF elements have one parent.
            var content = refreshed.Child;
            refreshed.Child = null;
            card.Child = content;
        }
        Changed(rerender: false);
    }

    private void ReplaceAndRender(MacroStep step)
    {
        if (_selected < 0 || _selected >= Steps.Count) return;
        Steps[_selected] = step;
        Changed();
    }

    // ───────────────────────── Library ─────────────────────────

    private void Library_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = LibraryButton, Placement = PlacementMode.Bottom };
        var save = new MenuItem { Header = L.T("Guardar en la biblioteca…", "Save to library…"), IsEnabled = _current >= 0 && Steps.Count > 0 };
        save.Click += (_, _) => SaveToLibrary();
        var insert = new MenuItem { Header = L.T("Insertar desde la biblioteca…", "Insert from library…"), IsEnabled = _current >= 0 };
        insert.Click += (_, _) => InsertFromLibrary();
        menu.Items.Add(save);
        menu.Items.Add(insert);
        menu.IsOpen = true;
    }

    /// <summary>Null when this keyboard can run the macro text, otherwise the reason.</summary>
    private string? CheckForThisKeyboard(string text)
    {
        if (_bytesFor is null) return null;
        try { _bytesFor([text]); return null; }
        catch (FormatException ex) { return ex.InnerException?.Message ?? ex.Message; }
    }

    private MacroLibrary? LoadLibrary()
    {
        var (library, error) = MacroLibraryStore.Load();
        if (error is not null)
            MessageBox.Show(Window.GetWindow(this), error, L.T("Biblioteca de macros", "Macro library"), MessageBoxButton.OK, MessageBoxImage.Warning);
        return library;
    }

    private void SaveToLibrary()
    {
        if (_current < 0 || Steps.Count == 0) return;
        StopCapture();
        var owner = Window.GetWindow(this);
        if (LoadLibrary() is not { } library) return;
        var name = Dialogs.Prompt(owner, L.T("Guardar en la biblioteca", "Save to library"),
            L.T("Nombre de la macro en la biblioteca:", "Macro name in the library:"), _names.Get(_current) ?? $"M{_current}");
        if (string.IsNullOrWhiteSpace(name)) return;
        if (library.Find(name) is { } existing &&
            MessageBox.Show(owner, L.T($"Ya hay una macro «{existing.Name}» en la biblioteca. ¿Reemplazarla?", $"There is already a macro \"{existing.Name}\" in the library. Replace it?"),
                L.T("Biblioteca de macros", "Macro library"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            var entry = library.Save(name, MacroSteps.ToText(Steps));
            MacroLibraryStore.Save(library);
            Message?.Invoke(L.T($"«{entry.Name}» guardada en la biblioteca.", $"\"{entry.Name}\" saved to the library.")
                + (entry.UsesMouse ? L.T(" Usa el ratón: solo se podrá insertar en macros del AK992.", " It uses the mouse: it can only be inserted in AK992 macros.") : ""));
        }
        catch (Exception ex) when (ex is FormatException or System.IO.IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(owner, ex.Message, L.T("Biblioteca de macros", "Macro library"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void InsertFromLibrary()
    {
        if (_current < 0) return;
        StopCapture();
        if (LoadLibrary() is not { } library) return;
        if (MacroLibraryDialog.Show(Window.GetWindow(this), library, CheckForThisKeyboard, m => Message?.Invoke(m)) is not { } pick) return;
        List<MacroStep> steps;
        try { steps = MacroSteps.Parse(pick.Text); }
        catch (FormatException ex)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message, L.T("Biblioteca de macros", "Macro library"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        // The dialog only lets compatible macros through; check again in case the keyboard changed meanwhile.
        if (CheckForThisKeyboard(pick.Text) is { } reason)
        {
            MessageBox.Show(Window.GetWindow(this), L.T($"Este teclado no puede ejecutar esa macro: {reason}", $"This keyboard cannot run that macro: {reason}"),
                L.T("Biblioteca de macros", "Macro library"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (pick.Append) Steps.AddRange(steps);
        else
        {
            Steps.Clear();
            Steps.AddRange(steps);
        }
        _selected = -1;
        Changed();
    }

    // ───────────────────────── Advanced text ─────────────────────────

    private void TextMode_Changed(object sender, RoutedEventArgs e)
    {
        AdvancedBox.Visibility = TextModeToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SyncAdvancedText();
    }

    private void SyncAdvancedText()
    {
        if (AdvancedBox.Visibility != Visibility.Visible || AdvancedBox.IsKeyboardFocused) return;
        _syncingText = true;
        AdvancedBox.Text = MacroSteps.ToText(Steps);
        AdvancedBox.ClearValue(BorderBrushProperty);
        _syncingText = false;
    }

    private void AdvancedBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingText || _current < 0) return;
        try
        {
            var steps = MacroSteps.Parse(AdvancedBox.Text);
            _macros[_current] = steps;
            _selected = -1;
            AdvancedBox.ClearValue(BorderBrushProperty);
            RenderSteps();
            RefreshListItem(_current);
            RefreshUsage();
        }
        catch (FormatException ex)
        {
            AdvancedBox.BorderBrush = Brushes.OrangeRed;
            UsageText.Text = ex.Message;
        }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (_current < 0 || Steps.Count == 0) return;
        if (MessageBox.Show(Window.GetWindow(this), L.T($"¿Vaciar la macro M{_current}?", $"Clear macro M{_current}?"), L.T("Vaciar macro", "Clear macro"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        StopCapture();
        Steps.Clear();
        _selected = -1;
        Changed();
    }

    // ───────────────────────── Recording and key capture ─────────────────────────

    /// <summary>
    /// Keyboard messages are read before WPF sees them (ComponentDispatcher), so recorded keys never act on the app
    /// and the scan code (physical key) is available.
    /// </summary>
    private void AttachHook()
    {
        if (_hooked) return;
        ComponentDispatcher.ThreadPreprocessMessage += OnPreprocessMessage;
        _hooked = true;
        if (Window.GetWindow(this) is { } w) w.Deactivated += (_, _) => StopCapture();
    }

    private void OnPreprocessMessage(ref MSG msg, ref bool handled)
    {
        if (handled) return;
        if (WndProc(msg.hwnd, msg.message, msg.wParam, msg.lParam, ref handled) != IntPtr.Zero) handled = true;
    }

    private void Record_Click(object sender, RoutedEventArgs e)
    {
        if (_capture == CaptureMode.Record) { StopCapture(); return; }
        if (_current < 0) return;
        StopCapture();
        AttachHook();
        _capture = CaptureMode.Record;
        _events.Clear();
        _captureHeld.Clear();
        _recordBase = [.. Steps];
        _selected = -1;
        Keyboard.ClearFocus(); // typing must not land in a text box
        Window.GetWindow(this)?.Activate();
        UpdateRecordButton();
        RenderSteps();
    }

    private void StartSingleKeyCapture(Button button, Action<byte> onKey)
    {
        StopCapture();
        AttachHook();
        _capture = CaptureMode.SingleKey;
        _onSingleKey = onKey;
        button.Content = L.T("Pulsa una tecla…", "Press a key…");
        Keyboard.ClearFocus();
    }

    private void StartComboCapture(Button button, Action<List<string>> onCombo)
    {
        StopCapture();
        AttachHook();
        _capture = CaptureMode.Combo;
        _events.Clear();
        _captureHeld.Clear();
        _onCombo = onCombo;
        button.Content = L.T("Pulsa la combinación…", "Press the combo…");
        Keyboard.ClearFocus();
    }

    private void StopCapture()
    {
        var was = _capture;
        _capture = CaptureMode.None;
        _onSingleKey = null;
        _onCombo = null;
        if (was == CaptureMode.Record)
        {
            _selected = -1;
            Changed();
        }
        else if (was != CaptureMode.None) RenderProperties();
        UpdateRecordButton();
    }

    private void UpdateRecordButton()
    {
        bool rec = _capture == CaptureMode.Record;
        RecordButton.Content = rec ? L.T("■ Detener", "■ Stop") : L.T("● Grabar", "● Record");
        RecordButton.Foreground = rec ? Brushes.White : Brushes.OrangeRed;
        RecordButton.Background = rec ? new SolidColorBrush(Color.FromRgb(0xC6, 0x28, 0x28)) : null;
        if (!rec) RecordButton.ClearValue(BackgroundProperty);
        if (rec) SequenceBorder.BorderBrush = Brushes.OrangeRed;
        else SequenceBorder.SetResourceReference(Border.BorderBrushProperty, "FaintBorderBrush");
    }

    private const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_capture == CaptureMode.None || msg is not (WM_KEYDOWN or WM_KEYUP or WM_SYSKEYDOWN or WM_SYSKEYUP)) return IntPtr.Zero;
        handled = true; // keys being recorded must not act on the app
        var hid = ScanCodes.FromLParam(lParam.ToInt64());
        if (hid is not byte key) return IntPtr.Zero;
        bool down = msg is WM_KEYDOWN or WM_SYSKEYDOWN;
        var ev = new KeyEvent(down, key, Environment.TickCount64);

        switch (_capture)
        {
            case CaptureMode.SingleKey when down:
                var onKey = _onSingleKey;
                StopCapture();
                onKey?.Invoke(key);
                break;

            case CaptureMode.Combo:
                _events.Add(ev);
                if (down) _captureHeld.Add(key); else _captureHeld.Remove(key);
                if (!down && _captureHeld.Count == 0)
                {
                    var step = _recorder.ToSteps(_events, includeDelays: false)
                        .FirstOrDefault(s => s.Kind is MacroStepKind.Combo or MacroStepKind.Tap);
                    var keys = step?.KeyList.ToList();
                    // Letters typed alone come back as Text; turn them into a key.
                    if (keys is null && _events.FirstOrDefault(x => x.Down) is { Down: true } first) keys = [_catalog.ToCode(first.Key)];
                    var onCombo = _onCombo;
                    StopCapture();
                    if (keys is { Count: > 0 }) onCombo?.Invoke(keys);
                }
                break;

            case CaptureMode.Record:
                _events.Add(ev);
                _macros[_current] = [.. _recordBase, .. _recorder.ToSteps(_events, RecordDelaysBox.IsChecked == true)];
                RenderSteps();
                RefreshListItem(_current);
                RefreshUsage();
                break;
        }
        return IntPtr.Zero;
    }
}
