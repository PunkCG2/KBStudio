using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using H83Studio.Core;
using H83Studio.Core.Ajazz;
using H83Studio.Core.Hid;
using H83Studio.Core.Keycodes;
using H83Studio.Core.Layout;

namespace H83Studio.App.Controls;

/// <summary>
/// Key tester for the AJAZZ AK992. The keyboard has no command to read its pressed keys, so the panel listens to what
/// it sends to Windows (Raw Input) and finds the keys in the keymap the app last wrote (<see cref="Ak992KeyFinder"/>).
/// </summary>
public partial class Ak992TesterPanel : UserControl
{
    private const int LogLimit = 200;

    private readonly KeycodeCatalog _catalog = KeycodeCatalog.Default;
    private readonly HashSet<int> _tested = [];
    private readonly Dictionary<byte, IReadOnlyList<int>> _heldKeys = [];  // usage → slots lit by it
    private IReadOnlyList<int> _heldConsumer = [];
    private RawInputWatcher? _watcher;
    private bool _active;

    /// <summary>The keymap now in the keyboard (the app's copy, or factory).</summary>
    public Func<Ak992Keymap?>? GetKeymap { get; set; }

    public Ak992TesterPanel()
    {
        InitializeComponent();
        Keyboard.Groups = KeyboardArt.Ak992Groups;
        Keyboard.Knob = Ak992Layout.Knob;
        Keyboard.KnobToolTip = L.T("Perilla de volumen: no envía teclas que se puedan probar aquí", "Volume knob: sends no keys that can be tested here");
        Keyboard.Build(Ak992Layout.Definition);
        foreach (var slot in Ak992Layout.Slots) Keyboard.SetKeyLabel(0, slot, "", Ak992Layout.PhysicalName(slot));
        MainWindow.BuildLegend(Legend);
        Unloaded += (_, _) => Active = false;
        UpdateProgress();
    }

    /// <summary>Listens to the keyboard while true (the tab is open).</summary>
    public bool Active
    {
        get => _active;
        set
        {
            if (value == _active) return;
            if (value && _watcher is null)
            {
                // The main window's handle: this panel may not be in the visual tree yet when its tab is being selected.
                if (Application.Current.MainWindow is not { } window ||
                    HwndSource.FromHwnd(new WindowInteropHelper(window).EnsureHandle()) is not { } source) return;
                _watcher = new RawInputWatcher(source, $"VID_{SupportedKeyboard.Ak992.VendorId:X4}&PID_{SupportedKeyboard.Ak992.ProductId:X4}");
                _watcher.Key += OnKey;
                _watcher.Consumer += OnConsumer;
                window.Deactivated += (_, _) => ReleaseAll(); // releases made while behind other windows never arrive
            }
            if (_watcher is null) return;
            try { _watcher.Enabled = value; }
            catch (InvalidOperationException ex) { App.Log(ex); return; }
            _active = value;
            if (value) { MarkUntestable(); UpdateProgress(); } // the keymap may have changed since
            if (!value) ReleaseAll();
        }
    }

    private IEnumerable<int> TestableSlots(Ak992Keymap km) =>
        Ak992Layout.Slots.Where(s => km[s] is var a && (a.IsKey && (a.Usage != 0 || a.Mods != 0) || a.Type == Ak992Action.TypeConsumer));

    private void OnKey(ushort make, bool e0, bool down)
    {
        if (Ak992KeyFinder.UsageOfScanCode(make, e0) is not byte usage || GetKeymap?.Invoke() is not { } km) return;
        if (!down)
        {
            if (_heldKeys.Remove(usage, out var lit)) Paint(lit);
            return;
        }
        if (_heldKeys.ContainsKey(usage)) return; // auto-repeat
        var slots = Ak992KeyFinder.SlotsForUsage(km, Ak992Layout.Slots, usage);
        _heldKeys[usage] = slots;
        Press(slots, _catalog.ToLabel(usage), $"0x{usage:X2}");
    }

    private void OnConsumer(ushort usage)
    {
        if (GetKeymap?.Invoke() is not { } km) return;
        var released = _heldConsumer;
        _heldConsumer = [];
        Paint(released);
        if (usage == 0) return;
        _heldConsumer = Ak992KeyFinder.SlotsForConsumer(km, Ak992Layout.Slots, usage);
        var name = Ak992Action.Consumer(usage).Label(_catalog);
        Press(_heldConsumer, name, $"Consumer 0x{usage:X4}");
    }

    private void Press(IReadOnlyList<int> slots, string sent, string code)
    {
        _tested.UnionWith(slots);
        Paint(slots);
        AddLog(slots, sent, code);
        UpdateProgress();
    }

    /// <summary>Repaints keys: pressed while any held input lights them, else tested or untouched.</summary>
    private void Paint(IEnumerable<int> slots)
    {
        foreach (var s in slots)
        {
            bool held = _heldKeys.Values.Any(l => l.Contains(s)) || _heldConsumer.Contains(s);
            Keyboard.HighlightKeyResource(0, s, held ? "PressedBrush" : _tested.Contains(s) ? "TestedBrush" : null);
        }
    }

    private void ReleaseAll()
    {
        var lit = _heldKeys.Values.SelectMany(l => l).Concat(_heldConsumer).ToList();
        _heldKeys.Clear();
        _heldConsumer = [];
        Paint(lit);
    }

    private void AddLog(IReadOnlyList<int> slots, string sent, string code)
    {
        var line = new TextBlock { TextWrapping = TextWrapping.Wrap };
        if (slots.Count == 0)
            line.Inlines.Add(new System.Windows.Documents.Run(L.T("Tecla no identificada", "Unidentified key")) { FontWeight = FontWeights.SemiBold });
        else
            line.Inlines.Add(new System.Windows.Documents.Run(string.Join(" / ", slots.Select(Ak992Layout.PhysicalName))) { FontWeight = FontWeights.SemiBold });
        line.Inlines.Add(new System.Windows.Documents.Run(L.T($"  —  envía {sent}", $"  —  sends {sent}")));
        string note = slots.Count switch
        {
            0 => L.T("ninguna tecla tiene esto asignado (¿una macro o una combinación?)", "no key is assigned this (a macro or a combination?)"),
            1 => "",
            _ => L.T("varias teclas envían lo mismo", "several keys send the same"),
        };
        var detail = new TextBlock
        {
            Text = $"{DateTime.Now:HH:mm:ss}  ·  {code}" + (note.Length > 0 ? $"  ·  {note}" : ""),
            Opacity = 0.6, FontSize = 11.5, FontFamily = new FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap,
        };
        var entry = new StackPanel();
        entry.Children.Add(line);
        entry.Children.Add(detail);
        Log.Items.Insert(0, new ListBoxItem { Content = entry, Focusable = false, Padding = new Thickness(4, 3, 4, 3) });
        while (Log.Items.Count > LogLimit) Log.Items.RemoveAt(Log.Items.Count - 1);
    }

    private void UpdateProgress()
    {
        var km = GetKeymap?.Invoke();
        int total = km is null ? Ak992Layout.Slots.Count() : TestableSlots(km).Count();
        int done = km is null ? _tested.Count : _tested.Count(s => TestableSlots(km).Contains(s));
        ProgressText.Text = L.T($"Probadas: {done} de {total}", $"Tested: {done} of {total}");
        Progress.Value = total == 0 ? 0 : (double)done / total;
        LogEmpty.Visibility = Log.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Starts over (also after a new keyboard is connected).</summary>
    public void Reset()
    {
        _tested.Clear();
        ReleaseAll();
        foreach (var s in Ak992Layout.Slots) Keyboard.HighlightKeyResource(0, s, null);
        Log.Items.Clear();
        MarkUntestable();
        UpdateProgress();
    }

    /// <summary>Fades the keys that cannot be tested with the keymap now in the keyboard.</summary>
    private void MarkUntestable()
    {
        // Keys that send nothing on their own (Fn, keys set to no function) cannot be tested: shown faded.
        var keymap = GetKeymap?.Invoke();
        var testable = keymap is null ? null : TestableSlots(keymap).ToHashSet();
        foreach (var s in Ak992Layout.Slots)
        {
            if (Keyboard.KeyButton(0, s) is not { } b) continue;
            bool untestable = testable is not null && !testable.Contains(s);
            b.Opacity = untestable ? 0.35 : 1;
            var type = keymap?[s].Type ?? 0;
            b.ToolTip = !untestable ? Ak992Layout.PhysicalName(s)
                // Mouse buttons and system controls do reach the PC, but not as keyboard input this tab listens to.
                : type is Ak992Action.TypeMouse or Ak992Action.TypeSystem
                ? L.T($"{Ak992Layout.PhysicalName(s)}: envía un clic de ratón o una orden de sistema, que esta prueba no capta",
                      $"{Ak992Layout.PhysicalName(s)}: sends a mouse click or a system command, which this test does not capture")
                : L.T($"{Ak992Layout.PhysicalName(s)}: no envía nada al PC por sí sola, no se puede probar aquí",
                      $"{Ak992Layout.PhysicalName(s)}: sends nothing to the PC on its own, cannot be tested here");
        }
    }

    private void Reset_Click(object sender, RoutedEventArgs e) => Reset();

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        Log.Items.Clear();
        UpdateProgress();
    }
}
