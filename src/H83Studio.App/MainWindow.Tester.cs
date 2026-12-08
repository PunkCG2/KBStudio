using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using H83Studio.Core;
using H83Studio.App.Controls;
using H83Studio.Core.Layout;
using H83Studio.Core.Tester;

namespace H83Studio.App;

public partial class MainWindow
{
    // ───────────────────────── Tester ─────────────────────────

    private const int TesterLogLimit = 200;

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source != Tabs) return;
        if (Tabs.SelectedItem == TesterTab && _session is not null) _testerTimer.Start();
        else StopTesterPolling();
    }

    /// <summary>Stops reading the matrix. Keys held now are let go without a time (their releases will not be seen).</summary>
    private void StopTesterPolling()
    {
        _testerTimer.Stop();
        var held = _def.Keys.Where(k => _testRun.IsHeld((k.Row, k.Col))).ToList();
        _testRun.ReleaseAll();
        foreach (var k in held) PaintTesterKey((k.Row, k.Col));
        UpdateTesterProgress();
    }

    /// <summary>The AK992 tester listens to the keyboard only while its tab is open.</summary>
    private void Ak992Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source != Ak992Tabs) return;
        Ak992Tester.Active = Ak992Tabs.SelectedItem == Ak992TesterTab && _ak is not null;
    }

    // Coverage, chatter and rollover of the H83 tester (the matrix positions of every key count).
    private readonly KeyTestSession<(int Row, int Col)> _testRun = new(KeyboardDefinition.H83Pro.Keys.Select(k => (k.Row, k.Col)));

    private void BuildTesterLegend()
    {
        BuildLegend(TesterLegend);
        TesterStatsView.RolloverNote = L.T(
            "En el H83 cuenta las teclas que ve la matriz del teclado, no lo que llega a Windows: comprueba la matriz, no el límite 6KRO/NKRO del USB.",
            "On the H83 this counts the keys the keyboard matrix sees, not what reaches Windows: it checks the matrix, not the USB 6KRO/NKRO limit.");
        TesterStatsView.ChatterNote = L.T(
            "La app lee la matriz del H83 cada 40 ms aprox., así que solo ve rebotes más lentos que eso: para verlos, sube el umbral por encima de 40 ms. El firmware ya filtra los rebotes rápidos.",
            "The app reads the H83 matrix about every 40 ms, so it only sees chatter slower than that: to see it, raise the threshold above 40 ms. The firmware already filters fast chatter.");
        TesterStatsView.ThresholdChanged += ms => _testRun.ChatterThresholdMs = ms;
        foreach (var k in _def.Keys) PaintTesterKey((k.Row, k.Col));
        UpdateTesterProgress();
    }

    /// <summary>The key tester legend: what each key colour means, drawn with the same keycap colours as the drawing.</summary>
    public static void BuildLegend(ItemsControl legend)
    {
        legend.Items.Clear();
        foreach (var (brush, ring, title, text) in new[]
                 {
                     ("UntestedBrush", "CapSkirtBrush", L.T("Falta probar", "Not tested yet"), L.T("Aún no la has pulsado desde que abriste la prueba o la reiniciaste.", "Not pressed since the tester was opened or started over.")),
                     ("PressedBrush", "CapSkirtBrush", L.T("Pulsada ahora", "Pressed now"), L.T("El teclado la está enviando en este momento.", "The keyboard is sending it right now.")),
                     ("TestedBrush", "CapSkirtBrush", L.T("Ya probada", "Tested"), L.T("Funcionó al menos una vez.", "It worked at least once.")),
                     ("TestedBrush", "ChatterBrush", L.T("Con rebotes", "Chattering"), L.T("Se pulsó sola otra vez justo después de soltarla. Pasa el ratón por encima para ver cuántas veces.", "It registered again right after it was released. Hover over it to see how many times.")),
                 })
        {
            var cap = new Border
            {
                Width = 34, Height = 26, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(3, 2, 3, 4),
                Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            cap.SetResourceReference(Border.BackgroundProperty, brush);
            cap.SetResourceReference(Border.BorderBrushProperty, ring);
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold });
            texts.Children.Add(new TextBlock { Text = text, Opacity = 0.75, TextWrapping = TextWrapping.Wrap });
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(cap, Dock.Left);
            row.Children.Add(cap);
            row.Children.Add(texts);
            legend.Items.Add(row);
        }
    }

    private void UpdateTesterProgress()
    {
        int total = _testRun.TestableCount, done = _testRun.TestedCount;
        TesterProgressText.Text = L.T($"Probadas {done} de {total}", $"Tested {done} of {total}");
        TesterProgress.Value = total == 0 ? 0 : (double)done / total;
        TesterStatsView.Show(_testRun, TesterKeyName);
        TesterLogEmpty.Visibility = TesterLog.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>A key's look in the tester drawing: pressed, tested or still to test, plus the chatter ring.</summary>
    private void PaintTesterKey((int Row, int Col) p)
    {
        TesterKeyboard.HighlightKeyResource(p.Row, p.Col,
            _testRun.IsHeld(p) ? "PressedBrush" : _testRun.IsTested(p) ? "TestedBrush" : "UntestedBrush");
        TesterStats.MarkChatter(TesterKeyboard.KeyButton(p.Row, p.Col), _testRun.ChatterCount(p), $"{p.Row},{p.Col}");
    }

    /// <summary>A key's name for the chatter messages: what it does in the base layer, and its matrix position.</summary>
    private string TesterKeyName((int Row, int Col) p)
    {
        string label = _session is { } s && (_mode?.BaseLayer ?? 0) is var layer && layer < s.LayerCount
            ? Label(s.Keymap[layer, p.Row, p.Col]).Replace('\n', ' ').Trim()
            : "";
        return label.Length > 0 ? $"{label} ({p.Row},{p.Col})" : $"{L.T("matriz", "matrix")} {p.Row},{p.Col}";
    }

    private void PollTester()
    {
        if (_connecting) return;
        bool[,]? state = null;
        if (!Device(s => state = s.ReadPressedKeys())) { StopTesterPolling(); return; }
        // Stopwatch time when the read came back: the matrix is only seen once per poll (about 40 ms).
        double now = TesterStats.NowMs;
        bool changed = false;
        foreach (var k in _def.Keys)
        {
            var pos = (k.Row, k.Col);
            bool down = state![k.Row, k.Col];
            if (down == _testRun.IsHeld(pos)) continue; // only touch keys that changed
            changed = true;
            if (!down)
            {
                _testRun.Release(pos, now);
                PaintTesterKey(pos);
                continue;
            }
            var press = _testRun.Press(pos, now);
            PaintTesterKey(pos);
            LogPress(k);
            if (press.Chatter) AddTesterLog(TesterStats.ChatterLogEntry(TesterKeyName(pos), press, _testRun.ChatterThresholdMs));
        }
        if (changed) UpdateTesterProgress();
    }

    private void AddTesterLog(ListBoxItem item)
    {
        TesterLog.Items.Insert(0, item);
        while (TesterLog.Items.Count > TesterLogLimit) TesterLog.Items.RemoveAt(TesterLog.Items.Count - 1);
    }

    /// <summary>Adds a key press to the log: which key, the layer in effect and what the key does there.</summary>
    private void LogPress(KeyPosition k)
    {
        if (_session is not { } s) return;
        H83Studio.Core.Lighting.LayerStateInfo? live = null;
        try { live = s.ReadLayerState(); }
        catch (Exception) { } // the connection timer deals with a lost keyboard; log with the last known state

        int baseLayer = (live ?? _mode)?.BaseLayer ?? 0;
        int mask = live is { } st ? st.Active | st.Default | (1 << baseLayer) : 1 << baseLayer;
        int top = Math.Min(s.LayerCount - 1, live?.TopLayer ?? baseLayer);
        // Transparent keys fall through to the next active layer below, as in the firmware.
        int layer = baseLayer;
        ushort code = s.Keymap[baseLayer, k.Row, k.Col];
        for (int l = top; l >= 0; l--)
        {
            if ((mask >> l & 1) == 0) continue;
            var v = s.Keymap[l, k.Row, k.Col];
            if (_catalog.ToCode(v) == "KC_TRNS" && l > 0) continue;
            (layer, code) = (l, v);
            break;
        }

        string layerName = layer < 4
            ? $"{L.T("Capa", "Layer")} {layer} · {(layer >= 2 ? "Mac" : "Win")} {(layer % 2 == 0 ? L.T("base", "base") : "Fn")}"
            : $"{L.T("Capa", "Layer")} {layer}";
        var what = _catalog.Explain(code);
        var label = Label(code).Replace('\n', ' ');

        var mono = new System.Windows.Media.FontFamily("Consolas");
        var line = new TextBlock { TextWrapping = TextWrapping.Wrap };
        line.Inlines.Add(new System.Windows.Documents.Run(label.Length == 0 ? "∅" : label) { FontWeight = FontWeights.SemiBold });
        line.Inlines.Add(new System.Windows.Documents.Run($"   {_catalog.ToCode(code)}") { FontFamily = mono });
        if (what is not null) line.Inlines.Add(new System.Windows.Documents.Run($"  —  {what}"));
        var detail = new TextBlock
        {
            Text = $"{DateTime.Now:HH:mm:ss}  ·  {layerName}  ·  {L.T("matriz", "matrix")} {k.Row},{k.Col}",
            Opacity = 0.6, FontSize = 11.5, FontFamily = mono,
        };
        var entry = new StackPanel();
        entry.Children.Add(line);
        entry.Children.Add(detail);
        AddTesterLog(new ListBoxItem { Content = entry, Focusable = false, Padding = new Thickness(4, 3, 4, 3) });
    }

    private void ResetTester_Click(object sender, RoutedEventArgs e)
    {
        _testRun.Reset();
        foreach (var k in _def.Keys) PaintTesterKey((k.Row, k.Col));
        TesterLog.Items.Clear();
        UpdateTesterProgress();
    }

    private void ClearTesterLog_Click(object sender, RoutedEventArgs e)
    {
        TesterLog.Items.Clear();
        UpdateTesterProgress();
    }

    /// <summary>While the key tester is open, physical key presses must not drive the UI (e.g. Space clicking a button).</summary>
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool testing = (Tabs.IsVisible && Tabs.SelectedItem == TesterTab) || (Ak992Tabs.IsVisible && Ak992Tabs.SelectedItem == Ak992TesterTab);
        if (!testing) return;
        if (e.Key == Key.System && e.SystemKey == Key.F4) return; // keep Alt+F4
        e.Handled = true;
    }
}
