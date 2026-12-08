using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using H83Studio.Core;
using H83Studio.Core.Ajazz;
using H83Studio.Core.Hid;
using H83Studio.Core.Keycodes;
using H83Studio.Core.Layout;
using H83Studio.Core.Tester;

namespace H83Studio.App.Controls;

/// <summary>
/// Key tester for the AJAZZ AK992. The keyboard has no command to read its pressed keys, so the panel listens to what
/// it sends to Windows (Raw Input) and finds the keys in the keymap the app last wrote (<see cref="Ak992KeyFinder"/>).
/// </summary>
public partial class Ak992TesterPanel : UserControl
{
    private const int LogLimit = 200;

    private readonly KeycodeCatalog _catalog = KeycodeCatalog.Default;
    // Coverage, chatter and rollover; the testable slots follow the keymap (Fn and keys with no function are left out).
    private readonly KeyTestSession<int> _run = new(Ak992Layout.Slots);
    private readonly Dictionary<byte, IReadOnlyList<int>> _heldKeys = [];  // usage → slots lit by it
    private IReadOnlyList<int> _heldConsumer = [];
    private ushort _consumerUsage; // the Consumer usage held now (0 = none)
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
        Stats.RolloverNote = L.T(
            "Cuenta lo que el AK992 envía a Windows: con 6KRO no pasa de 6 teclas normales (más los modificadores); con NKRO sigue subiendo.",
            "Counts what the AK992 sends to Windows: with 6KRO it stops at 6 regular keys (plus modifiers); with NKRO it keeps going.");
        Stats.ChatterNote = L.T(
            "Tiempos tomados al llegar cada evento a la app (Raw Input, precisión de ~1 ms). Si la app está ocupada, los eventos pueden llegar juntos y parecer más seguidos de lo que fueron. Solo se ve lo que el teclado deja pasar a Windows.",
            "Times taken when each event reaches the app (Raw Input, ~1 ms precision). If the app is busy, events may arrive together and look closer than they were. Only what the keyboard lets through to Windows is seen.");
        Stats.ThresholdChanged += ms => _run.ChatterThresholdMs = ms;
        foreach (var s in Ak992Layout.Slots) Paint(s);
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
        double now = TesterStats.NowMs; // when the event reached the app (Raw Input has no device time stamp)
        if (Ak992KeyFinder.UsageOfScanCode(make, e0) is not byte usage || GetKeymap?.Invoke() is not { } km) return;
        if (!down)
        {
            if (_heldKeys.Remove(usage, out var lit))
            {
                _run.Release(lit, now);
                Paint(lit);
                UpdateProgress();
            }
            return;
        }
        if (_heldKeys.ContainsKey(usage)) return; // auto-repeat
        var slots = Ak992KeyFinder.SlotsForUsage(km, Ak992Layout.Slots, usage);
        _heldKeys[usage] = slots;
        Press(slots, _catalog.ToLabel(usage), $"0x{usage:X2}", now);
    }

    private void OnConsumer(ushort usage)
    {
        double now = TesterStats.NowMs;
        if (GetKeymap?.Invoke() is not { } km || usage == _consumerUsage) return; // a repeated report changes nothing
        var released = _heldConsumer;
        if (_consumerUsage != 0) _run.Release(released, now);
        _heldConsumer = [];
        _consumerUsage = usage;
        Paint(released);
        if (usage == 0) { UpdateProgress(); return; }
        _heldConsumer = Ak992KeyFinder.SlotsForConsumer(km, Ak992Layout.Slots, usage);
        var name = Ak992Action.Consumer(usage).Label(_catalog);
        Press(_heldConsumer, name, $"Consumer 0x{usage:X4}", now);
    }

    private void Press(IReadOnlyList<int> slots, string sent, string code, double now)
    {
        var press = _run.Press(slots, now);
        Paint(slots);
        AddLog(slots, sent, code);
        if (press.Chatter) AddLogItem(TesterStats.ChatterLogEntry(KeyNames(slots), press, _run.ChatterThresholdMs));
        UpdateProgress();
    }

    private static string KeyNames(IEnumerable<int> slots) => string.Join(" / ", slots.Select(Ak992Layout.PhysicalName));

    /// <summary>
    /// Repaints keys: pressed while any held input lights them, else tested, else still to test (keys that cannot be
    /// tested keep the plain keycap), plus the chatter ring.
    /// </summary>
    private void Paint(IEnumerable<int> slots)
    {
        foreach (var s in slots) Paint(s);
    }

    private void Paint(int s)
    {
        bool held = _heldKeys.Values.Any(l => l.Contains(s)) || _heldConsumer.Contains(s);
        Keyboard.HighlightKeyResource(0, s, held ? "PressedBrush" : _run.IsTested(s) ? "TestedBrush" : _run.IsTestable(s) ? "UntestedBrush" : null);
        TesterStats.MarkChatter(Keyboard.KeyButton(0, s), _run.ChatterCount(s), KeyToolTip(s));
    }

    private string KeyToolTip(int s) => _run.IsTestable(s)
        ? Ak992Layout.PhysicalName(s)
        // Mouse buttons and system controls do reach the PC, but not as keyboard input this tab listens to.
        : GetKeymap?.Invoke()?[s].Type is Ak992Action.TypeMouse or Ak992Action.TypeSystem
        ? L.T($"{Ak992Layout.PhysicalName(s)}: envía un clic de ratón o una orden de sistema, que esta prueba no capta",
              $"{Ak992Layout.PhysicalName(s)}: sends a mouse click or a system command, which this test does not capture")
        : L.T($"{Ak992Layout.PhysicalName(s)}: no envía nada al PC por sí sola, no se puede probar aquí",
              $"{Ak992Layout.PhysicalName(s)}: sends nothing to the PC on its own, cannot be tested here");

    private void ReleaseAll()
    {
        var lit = _heldKeys.Values.SelectMany(l => l).Concat(_heldConsumer).ToList();
        _heldKeys.Clear();
        _heldConsumer = [];
        _consumerUsage = 0;
        _run.ReleaseAll();
        Paint(lit);
        UpdateProgress();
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
        AddLogItem(new ListBoxItem { Content = entry, Focusable = false, Padding = new Thickness(4, 3, 4, 3) });
    }

    private void AddLogItem(ListBoxItem item)
    {
        Log.Items.Insert(0, item);
        while (Log.Items.Count > LogLimit) Log.Items.RemoveAt(Log.Items.Count - 1);
    }

    private void UpdateProgress()
    {
        int total = _run.TestableCount, done = _run.TestedCount;
        ProgressText.Text = L.T($"Probadas {done} de {total}", $"Tested {done} of {total}");
        Progress.Value = total == 0 ? 0 : (double)done / total;
        Stats.Show(_run, Ak992Layout.PhysicalName);
        LogEmpty.Visibility = Log.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Starts over (also after a new keyboard is connected).</summary>
    public void Reset()
    {
        ReleaseAll();
        _run.Reset();
        Log.Items.Clear();
        MarkUntestable();
        UpdateProgress();
    }

    /// <summary>Fades the keys that cannot be tested with the keymap now in the keyboard and leaves them out of the count.</summary>
    private void MarkUntestable()
    {
        // Keys that send nothing on their own (Fn, keys set to no function) cannot be tested: shown faded.
        _run.SetTestable(GetKeymap?.Invoke() is { } km ? TestableSlots(km) : Ak992Layout.Slots);
        foreach (var s in Ak992Layout.Slots)
        {
            if (Keyboard.KeyButton(0, s) is not { } b) continue;
            b.Opacity = _run.IsTestable(s) ? 1 : 0.35;
            Paint(s);
        }
    }

    private void Reset_Click(object sender, RoutedEventArgs e) => Reset();

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        Log.Items.Clear();
        UpdateProgress();
    }
}
