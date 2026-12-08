using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using H83Studio.Core;
using H83Studio.Core.Layout;

namespace H83Studio.App;

public partial class MainWindow
{
    // ───────────────────────── Tester ─────────────────────────

    private const int TesterLogLimit = 200;

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source != Tabs) return;
        if (Tabs.SelectedItem == TesterTab && _session is not null) _testerTimer.Start();
        else _testerTimer.Stop();
    }

    /// <summary>The AK992 tester listens to the keyboard only while its tab is open.</summary>
    private void Ak992Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source != Ak992Tabs) return;
        Ak992Tester.Active = Ak992Tabs.SelectedItem == Ak992TesterTab && _ak is not null;
    }

    private readonly Dictionary<(int, int), int> _testerShown = []; // 0 = untouched, 1 = tested, 2 = pressed

    private void BuildTesterLegend()
    {
        BuildLegend(TesterLegend);
        UpdateTesterProgress();
    }

    /// <summary>The key tester legend: what each key colour means, drawn with the same keycap colours as the drawing.</summary>
    public static void BuildLegend(ItemsControl legend)
    {
        legend.Items.Clear();
        foreach (var (brush, title, text) in new[]
                 {
                     ("CapBrush", L.T("Sin probar", "Not tested"), L.T("Aún no la has pulsado.", "Not pressed yet.")),
                     ("PressedBrush", L.T("Pulsada ahora", "Pressed now"), L.T("El teclado la está enviando en este momento.", "The keyboard is sending it right now.")),
                     ("TestedBrush", L.T("Ya probada", "Tested"), L.T("Funcionó al menos una vez.", "It worked at least once.")),
                 })
        {
            var cap = new Border
            {
                Width = 34, Height = 26, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(3, 2, 3, 4),
                Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            cap.SetResourceReference(Border.BackgroundProperty, brush);
            cap.SetResourceReference(Border.BorderBrushProperty, "CapSkirtBrush");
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
        int total = _def.Keys.Count, done = _tested.Count;
        TesterProgressText.Text = L.T($"Probadas: {done} de {total}", $"Tested: {done} of {total}");
        TesterProgress.Value = total == 0 ? 0 : (double)done / total;
        TesterLogEmpty.Visibility = TesterLog.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PollTester()
    {
        if (_connecting) return;
        bool[,]? state = null;
        if (!Device(s => state = s.ReadPressedKeys())) { _testerTimer.Stop(); return; }
        bool progress = false;
        foreach (var k in _def.Keys)
        {
            var pos = (k.Row, k.Col);
            bool down = state![k.Row, k.Col];
            if (down) progress |= _tested.Add(pos);
            int look = down ? 2 : _tested.Contains(pos) ? 1 : 0;
            if (_testerShown.TryGetValue(pos, out var shown) && shown == look) continue; // only touch keys that changed
            _testerShown[pos] = look;
            TesterKeyboard.HighlightKeyResource(k.Row, k.Col, look == 2 ? "PressedBrush" : look == 1 ? "TestedBrush" : null);
            if (look == 2) LogPress(k);
        }
        if (progress) UpdateTesterProgress();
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
        TesterLog.Items.Insert(0, new ListBoxItem { Content = entry, Focusable = false, Padding = new Thickness(4, 3, 4, 3) });
        while (TesterLog.Items.Count > TesterLogLimit) TesterLog.Items.RemoveAt(TesterLog.Items.Count - 1);
        UpdateTesterProgress();
    }

    private void ResetTester_Click(object sender, RoutedEventArgs e)
    {
        _tested.Clear();
        _testerShown.Clear();
        foreach (var k in _def.Keys) TesterKeyboard.HighlightKeyResource(k.Row, k.Col, null);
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
