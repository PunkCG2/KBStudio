using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using H83Studio.Core;
using System.Windows.Shapes;
using H83Studio.Core.Layout;

namespace H83Studio.App.Controls;

/// <summary>
/// Draws the keyboard like the printed manual: a rounded case, framed key groups (Esc, F-row blocks, main block,
/// navigation column, arrows) and keycaps with a skirt and a top face. Keys are buttons; the knob is round.
/// </summary>
public sealed class KeyboardView : Canvas
{
    public const double Unit = 56;
    private const double Gap = 4;
    /// <summary>Space between the case edge and the keys.</summary>
    private const double CasePad = 18;
    private const double GroupPad = 2.5;

    private readonly Dictionary<(int Row, int Col), Button> _keys = new();
    private readonly Dictionary<(int Encoder, bool Clockwise), Button> _encoderButtons = new();

    public event Action<KeyPosition>? KeyClicked;
    public event Action<int, bool>? EncoderClicked;

    public bool ShowEncoderButtons { get; set; } = true;

    /// <summary>Builds the right-click menu of a key; null = no menu. Without it, a right click reaches the
    /// drawing's own ContextMenu, if it has one.</summary>
    public Func<KeyPosition, ContextMenu?>? KeyMenu { get; set; }

    /// <summary>A menu item; <paramref name="enabled"/> false greys it out.</summary>
    public static MenuItem MenuItem(string header, Action click, bool enabled = true, string? glyph = null)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled };
        if (glyph is not null)
            item.Icon = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14 };
        item.Click += (_, _) => click();
        return item;
    }

    /// <summary>Key groups to frame, as matrix positions (see <see cref="KeyboardArt"/>).</summary>
    public IReadOnlyList<IReadOnlyCollection<(int Row, int Col)>> Groups { get; set; } = KeyboardArt.H83ProGroups;

    /// <summary>A knob drawn for looks only (not part of the keymap), in key units; null = none.</summary>
    public (double X, double Y, double Size)? Knob { get; set; }
    public string? KnobToolTip { get; set; }
    /// <summary>Stands for the decorative <see cref="Knob"/> in <see cref="Groups"/>.</summary>
    public static readonly (int Row, int Col) KnobMarker = (-1, -1);

    public void Build(KeyboardDefinition def)
    {
        Children.Clear();
        _keys.Clear();
        _encoderButtons.Clear();

        double width = Knob is { } kb ? Math.Max(def.Width, kb.X + kb.Size) : def.Width;
        double caseWidth = width * Unit + CasePad * 2 - Gap;
        double caseHeight = def.Height * Unit + CasePad * 2 - Gap;
        Width = caseWidth + (ShowEncoderButtons ? Unit * 1.7 : 0);
        Height = caseHeight;

        // Case (theme brushes are resource references, so a theme change repaints without rebuilding)
        var shell = new Rectangle { Width = caseWidth, Height = caseHeight, RadiusX = 22, RadiusY = 22, StrokeThickness = 2 };
        shell.SetResourceReference(Shape.FillProperty, "CaseBrush");
        shell.SetResourceReference(Shape.StrokeProperty, "CaseEdgeBrush");
        Children.Add(shell);

        // The decorative knob takes part in the groups as the position KnobMarker.
        var knob = Knob is { } kn ? new KeyPosition(KnobMarker.Row, KnobMarker.Col, kn.X, kn.Y, kn.Size, kn.Size, null) : null;
        var groupable = knob is null ? def.Keys : def.Keys.Append(knob).ToList();

        // Framed key groups (the "wells" the keys sit in)
        foreach (var group in Groups)
        {
            var keys = groupable.Where(k => group.Contains((k.Row, k.Col))).ToList();
            if (keys.Count == 0) continue;
            // One rounded band per key row, merged: gives the right outline for T-shaped groups like the arrows.
            // A band is as tall as the row's shortest key; taller keys (numpad + and Enter) add their own outline,
            // so the band does not reach down into the next row (where the AK992's arrows sit).
            Geometry? outline = null;
            void Add(double x0, double y0, double x1, double y1)
            {
                var rect = new RectangleGeometry(new Rect(
                    CasePad + x0 * Unit - GroupPad, CasePad + y0 * Unit - GroupPad,
                    (x1 - x0) * Unit - Gap + GroupPad * 2, (y1 - y0) * Unit + GroupPad * 2), 8, 8);
                outline = outline is null ? rect : Geometry.Combine(outline, rect, GeometryCombineMode.Union, null);
            }
            foreach (var band in keys.GroupBy(k => k.Y))
            {
                double y1 = band.Min(k => k.Y + k.Height);
                Add(band.Min(k => k.X), band.Key, band.Max(k => k.X + k.Width), y1);
                foreach (var tall in band.Where(k => k.Y + k.Height > y1))
                    Add(tall.X, tall.Y, tall.X + tall.Width, tall.Y + tall.Height);
            }
            var well = new Path { Data = outline, StrokeThickness = 1.5 };
            well.SetResourceReference(Shape.FillProperty, "WellBrush");
            well.SetResourceReference(Shape.StrokeProperty, "WellEdgeBrush");
            Children.Add(well);
        }

        if (knob is not null)
        {
            // Drawn like the keyboard's knob, but it does nothing here (the keyboard handles it on its own).
            var k = new Button
            {
                Width = knob.Width * Unit - Gap, Height = knob.Height * Unit - Gap, Focusable = false, Cursor = Cursors.Arrow,
                Style = (Style)Application.Current.FindResource("KnobCap"), ToolTip = KnobToolTip,
            };
            SetLeft(k, CasePad + knob.X * Unit);
            SetTop(k, CasePad + knob.Y * Unit);
            Children.Add(k);
        }

        foreach (var k in def.Keys)
        {
            var btn = new Button
            {
                Width = k.Width * Unit - Gap,
                Height = k.Height * Unit - Gap,
                Style = (Style)Application.Current.FindResource(k.EncoderIndex is null ? "KeyCap" : "KnobCap"),
                Tag = k,
            };
            btn.Click += (_, _) => KeyClicked?.Invoke(k);
            // Right click: the panel selects the key and builds the menu for it (null = no menu on this key).
            btn.PreviewMouseRightButtonUp += (_, e) =>
            {
                if (KeyMenu?.Invoke(k) is not { } menu) return;
                menu.PlacementTarget = btn;
                menu.IsOpen = true;
                e.Handled = true;
            };
            SetLeft(btn, CasePad + k.X * Unit);
            SetTop(btn, CasePad + k.Y * Unit);
            Children.Add(btn);
            _keys[(k.Row, k.Col)] = btn;

            if (k.EncoderIndex is int e && ShowEncoderButtons)
            {
                // Rotation buttons to the right of the case, aligned with the knob row.
                for (int d = 0; d < 2; d++)
                {
                    bool cw = d == 1;
                    var eb = new Button
                    {
                        Width = Unit * 1.5 - Gap,
                        Height = Unit / 2 - Gap / 2,
                        Style = (Style)Application.Current.FindResource("EncoderCap"),
                        ToolTip = cw ? L.T("Perilla: girar a la derecha", "Knob: turn right") : L.T("Perilla: girar a la izquierda", "Knob: turn left"),
                    };
                    eb.Click += (_, _) => EncoderClicked?.Invoke(e, cw);
                    SetLeft(eb, caseWidth + Unit * 0.15);
                    SetTop(eb, CasePad + k.Y * Unit + d * Unit / 2);
                    Children.Add(eb);
                    _encoderButtons[(e, cw)] = eb;
                }
            }
        }
    }

    public void SetKeyLabel(int row, int col, string label, string tooltip)
    {
        if (!_keys.TryGetValue((row, col), out var b)) return;
        b.Content = label;
        b.ToolTip = tooltip;
    }

    public void SetEncoderLabel(int encoder, bool clockwise, string label, string tooltip)
    {
        if (!_encoderButtons.TryGetValue((encoder, clockwise), out var b)) return;
        b.Content = (clockwise ? "↻ " : "↺ ") + label;
        b.ToolTip = tooltip;
    }

    public void SetSelected(Func<Button, bool> isSelected)
    {
        foreach (var b in _keys.Values.Concat(_encoderButtons.Values))
        {
            if (isSelected(b)) b.SetResourceReference(Control.BorderBrushProperty, "AccentBrush");
            else b.ClearValue(Control.BorderBrushProperty); // the style's transparent border
        }
    }

    /// <summary>Colours a key's top face (null = default).</summary>
    public void HighlightKey(int row, int col, Brush? background)
    {
        if (_keys.TryGetValue((row, col), out var b))
        {
            if (background is null) b.ClearValue(Control.BackgroundProperty);
            else b.Background = background;
        }
    }

    /// <summary>Colours a key's top face with a theme brush, which follows theme changes (null = default).</summary>
    public void HighlightKeyResource(int row, int col, string? brushKey)
    {
        if (!_keys.TryGetValue((row, col), out var b)) return;
        if (brushKey is null) b.ClearValue(Control.BackgroundProperty);
        else b.SetResourceReference(Control.BackgroundProperty, brushKey);
    }

    public Button? KeyButton(int row, int col) => _keys.GetValueOrDefault((row, col));
    public Button? EncoderButton(int encoder, bool cw) => _encoderButtons.GetValueOrDefault((encoder, cw));
}

/// <summary>Visual grouping of the H83 Pro's keys, as printed in its manual.</summary>
public static class KeyboardArt
{
    private static IEnumerable<(int, int)> Row(int row, int from, int to) => Enumerable.Range(from, to - from + 1).Select(c => (row, c));

    public static readonly IReadOnlyList<IReadOnlyCollection<(int Row, int Col)>> H83ProGroups =
    [
        new HashSet<(int, int)> { (0, 0) },                       // Esc
        Row(0, 1, 4).ToHashSet(),                                 // F1-F4
        Row(0, 5, 8).ToHashSet(),                                 // F5-F8
        Row(0, 9, 12).ToHashSet(),                                // F9-F12
        new HashSet<(int, int)> { (0, 13) },                      // Del
        Row(1, 0, 13).Concat(Row(2, 0, 13)).Concat(Row(3, 0, 13)).Concat(Row(4, 0, 13)).Concat(Row(5, 0, 11)).ToHashSet(), // main block
        new HashSet<(int, int)> { (1, 15), (2, 15), (3, 15), (4, 15) }, // Home / End / PgUp / PgDn
        new HashSet<(int, int)> { (4, 14), (5, 13), (5, 14), (5, 15) }, // arrows
    ];

    private static HashSet<(int, int)> Slots(params int[] slots) => slots.Select(s => (0, s)).ToHashSet();
    private static IEnumerable<int> Span(int from, int to) => Enumerable.Range(from, to - from + 1);

    /// <summary>Visual grouping of the AJAZZ AK992's keys (Row 0, Col = slot), as printed in its manual.</summary>
    public static readonly IReadOnlyList<IReadOnlyCollection<(int Row, int Col)>> Ak992Groups =
    [
        Slots([.. Span(0, 13), 101]),                                                   // Esc … PrtSc, Del
        Slots(102, 104, 105).Append(KeyboardView.KnobMarker).ToHashSet(),               // Home, PgUp, PgDn and the knob
        Slots([.. Span(14, 53), 55, 56, .. Span(58, 67), 69, 70, 71, 72, 75, 79, 80, 82]), // main block
        Slots([.. Span(84, 97), 107, 110, 111]),                                        // numeric pad
        Slots(106, 83, 108, 109),                                                       // arrows
    ];
}
