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
using H83Studio.Core.Ajazz;
using H83Studio.Core.Diagnostics;
using H83Studio.Core.Lighting;
using H83Studio.Core.Hid;
using H83Studio.Core.Keycodes;
using H83Studio.Core.Layout;
using Microsoft.Win32;

using H83Studio.App.Controls;

namespace H83Studio.App;

public partial class MainWindow : Window
{
    // Firmware effect indices only count effects compiled in, so QMK's names don't line up.
    // Show "Efecto N" and let the user name them; names are kept in %AppData%\H83Studio.
    private const int FallbackEffectCount = 45;

    // Effects compiled into the H83 Pro (Inland V83P) firmware, in QMK enum order: SOLID_COLOR plus the 16 enabled in
    // keyboard.json. Confirmed in the factory firmware (mode 14 = typing heatmap; 16 = solid reactive).
    private static readonly string[] H83EffectNames =
    [
        L.T("Apagado", "Off"),
        L.T("Color sólido", "Solid color"),
        L.T("Respiración", "Breathing"),
        L.T("Arcoíris completo (todo el teclado cambia de color)", "Full rainbow (whole keyboard changes color)"),
        L.T("Arcoíris de izquierda a derecha", "Rainbow, left to right"),
        L.T("Arcoíris de arriba a abajo", "Rainbow, top to bottom"),
        L.T("Chevron arcoíris en movimiento", "Moving rainbow chevron"),
        L.T("Arcoíris de fuera hacia dentro", "Rainbow, outside in"),
        L.T("Arcoíris de fuera hacia dentro (doble)", "Rainbow, outside in (dual)"),
        L.T("Molinete arcoíris", "Rainbow pinwheel"),
        L.T("Espiral arcoíris", "Rainbow spiral"),
        L.T("Faro doble", "Dual beacon"),
        L.T("Faro arcoíris", "Rainbow beacon"),
        L.T("Gotas de lluvia", "Raindrops"),
        L.T("Mapa de calor al teclear", "Typing heatmap"),
        L.T("Reactivo simple (la tecla se ilumina al pulsar)", "Simple reactive (key lights up when pressed)"),
        L.T("Reactivo (arcoíris al pulsar)", "Reactive (rainbow on press)"),
        L.T("Salpicadura múltiple al pulsar", "Multi-splash on press"),
    ];
    private readonly NameStore _effectNames = NameStore.Effects;

    private readonly KeyboardDefinition _def = KeyboardDefinition.H83Pro;
    private readonly KeycodeCatalog _catalog = KeycodeCatalog.Default;
    private readonly DispatcherTimer _connectTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private readonly Debouncer _lightingSend;
    private readonly DispatcherTimer _testerTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };

    private KeyboardSession? _session;
    private bool _connecting;
    private bool _suppressLighting;
    private int _layer;
    private KeyPosition? _selectedKey;
    private (int Encoder, bool Clockwise)? _selectedEncoder;

    public MainWindow()
    {
        InitializeComponent();
        _lightingSend = new Debouncer(80, ApplyLighting);

        Keyboard.Build(_def);
        Keyboard.KeyClicked += k => Select(k);
        Keyboard.KeyMenu = KeyMenu;
        Keyboard.EncoderClicked += (e, cw) => SelectEncoder(e, cw);
        TesterKeyboard.Build(_def);
        foreach (var k in _def.Keys) TesterKeyboard.SetKeyLabel(k.Row, k.Col, "", $"{k.Row},{k.Col}");
        BuildTesterLegend();

        SupportedList.ItemsSource = SupportedKeyboard.All;
        BuildPicker();
        BuildColorSwatches();
        MacroEditorView.SaveRequested += SaveMacros;
        MacroEditorView.Message += Message;
        PerKeyView.RunDevice = (action, success) => Device(action, success);
        PerKeyView.GeneralLightingChanged += PopulateLighting;
        PerKeyView.Load(null, _def, (_, _) => "");
        MacroEditorView.MacroRenamed += (_, _) => { BuildPicker(); RefreshKeymap(); };
        RefreshBackups();
        EffectColorPicker.ColorPicked += (_, _) =>
        {
            // The picker's RGB includes brightness: keep the brightness slider in step.
            _syncingBrightness = true;
            BrightnessSlider.Value = EffectColorPicker.Hsv.V;
            _syncingBrightness = false;
            Lighting_Changed(EffectColorPicker, new RoutedEventArgs());
        };

        _connectTimer.Tick += (_, _) => { CheckConnection(); FirmwareView.Refresh(); UpdateShell(); };
        FirmwareView.GetSession = () => _session;
        FirmwareView.Message = Message;
        FirmwareView.CreateConfigBackup = name =>
        {
            if (_session is null) return false;
            try
            {
                var b = NewBackup();
                b.Name = name;
                BackupStore.Save(b);
                RefreshBackups();
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Message(ex.Message); return false; }
        };
        FirmwareView.LeavingNormalMode += () =>
        {
            _firmwareHoldUntil = DateTime.UtcNow.AddSeconds(15);
            Disconnect(L.T("El teclado está entrando en modo de carga.", "The keyboard is entering bootloader mode."));
        };
        // Logoff / shutdown / update restart during a firmware operation would leave the flash incomplete.
        Application.Current.SessionEnding += (_, e) => { if (FirmwareView.IsBusy) e.Cancel = true; };
        Closing += (_, e) =>
        {
            if (!FirmwareView.IsBusy) return;
            MessageBox.Show(this, L.T("Hay una operación de firmware en curso. Espera a que termine antes de cerrar.", "A firmware operation is in progress. Wait for it to finish before closing."), "KBStudio",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            e.Cancel = true;
        };
        _testerTimer.Tick += (_, _) => PollTester();
        _modeTimer.Tick += (_, _) => PollLayerState();
        _connectTimer.Start();
        _modeTimer.Start();
        SourceInitialized += (_, _) => System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(this).Handle)?.AddHook(WndProc);
        Loaded += (_, _) => CheckConnection();
        void Ak992Failed(Exception ex)
        {
            DropAk992(L.T("Se perdió la comunicación con el AK992.", "Lost communication with the AK992."));
            Message(ex.Message);
            _devicesChanged = true;
            UpdateShell();
        }
        Ak992Keys.Message += Message;
        Ak992Tester.GetKeymap = () => Ak992Keys.Current;
        Ak992Keys.DeviceFailed += Ak992Failed;
        Ak992Light.Message += Message;
        Ak992Light.DeviceFailed += Ak992Failed;
        Ak992Colors.Message += Message;
        Ak992Colors.DeviceFailed += Ak992Failed;
        Ak992Colors.ShowGroupRequested += g => Ak992Light.ShowCustomGroup(g);
        Ak992MacroEditor.Names = NameStore.Ak992Macros;
        Ak992MacroEditor.SaveRequested += SaveAk992Macros;
        Ak992MacroEditor.MacroRenamed += (_, _) => Ak992Keys.RefreshMacroNames();
        InitAk992MacroOptions();
        Ak992Colors.RestoreRequested += () => Ak992Light.RestorePreviousEffect();
        SetUpAk992Backup();
        Ak992Light.ModeChanged += () => Ak992Colors.SetKeyboardState(Ak992Light.ShowsCustomColors, Ak992Light.CustomGroup,
            H83Studio.Core.Ajazz.Ak992Lighting.EffectName(Ak992Light.ShowsCustomColors ? Ak992Light.PreviousMode : Ak992Light.CurrentMode));
        InitAk992Status();
        InitUndo();
        Closed += (_, _) =>
        {
            _session?.Dispose();
            _ak?.Dispose();
            ReleaseLock(ref _h83Lock);
            ReleaseLock(ref _akLock);
        };
    }

    // ───────────────────────── Connection ─────────────────────────

    private async void CheckConnection()
    {
        if (_connecting) return;
        if (_session is not null)
        {
            // Enumerating every HID device is slow and runs here on the UI thread: only do it after Windows reports
            // a device change (a failed transaction also drops the session, see Device()).
            if (!_devicesChanged) return;
            _devicesChanged = false;
            if (RawHidDevice.Find(_def.VendorId, _def.ProductId) is null) Disconnect(L.T("Teclado desconectado.", "Keyboard disconnected."));
            return;
        }

        // An AK992 is already shown: enumerate again only after Windows reports a device change. With nothing found the
        // search repeats every tick, as a keyboard can need a moment after plugging in before it answers.
        if (_ak is not null && !_devicesChanged) return;
        _devicesChanged = false;

        _connecting = true;
        _busyElsewhere = null;
        try
        {
            // One KBStudio per keyboard: its lock is taken before the device is opened and kept while the session lives
            // (released in the finally below when nothing was opened). A keyboard held by another window is skipped.
            // The lock is only asked for once the keyboard is there, so two windows that are just searching never see
            // each other's lock.
            bool h83Present = await Task.Run(() => RawHidDevice.Find(_def.VendorId, _def.ProductId)) is not null;
            var session = h83Present && TakeLock(SupportedKeyboard.H83Pro, ref _h83Lock) ? await Task.Run(() => KeyboardSession.TryConnect(_def, _catalog)) : null;
            _connectError = null;
            if (session is not null)
            {
                DropAk992(null); // both connected: the H83 wins
                _session = session;
                PopulateFromSession();
                StartH83Undo();
                HidTrace.Event("H83", TraceKind.Connect, L.T($"Conectado · VIA protocolo {session.ProtocolVersion}", $"Connected · VIA protocol {session.ProtocolVersion}"));
                Message(L.T("Configuración leída del teclado.", "Settings read from the keyboard."));
                return;
            }

            var akPath = await Task.Run(SupportedKeyboard.Ak992.Find);
            if (akPath is null)
            {
                if (_ak is not null) DropAk992(L.T($"{SupportedKeyboard.Ak992.Name} desconectado.", $"{SupportedKeyboard.Ak992.Name} disconnected."));
            }
            else if (_ak is null && TakeLock(SupportedKeyboard.Ak992, ref _akLock))
            {
                var (dev, info, factory, light, colors) = await Task.Run(() =>
                {
                    var d = Ak992Device.Open(akPath);
                    try
                    {
                        var info = d.ReadInfo();
                        if (info.KeySlots != Ak992Layout.SlotCount)
                            throw new IOException(L.T($"El AK992 informa {info.KeySlots} teclas; la app espera {Ak992Layout.SlotCount}.", $"The AK992 reports {info.KeySlots} keys; the app expects {Ak992Layout.SlotCount}."));
                        return (d, info, d.ReadFactoryKeymap(info.KeySlots), Ak992LightingPanel.ReadFrom(d), Ak992ColorsPanel.ReadFrom(d));
                    }
                    catch { d.Dispose(); throw; }
                });
                _ak = dev;
                _akMacroBytes = Ak992Macros.MacroSpace(info.MacroBytes);
                RememberAk992Info(info);
                HidTrace.Event("AK992", TraceKind.Connect, L.T("Conectado", "Connected"));
                Ak992Keys.Load(dev, factory, Ak992Store.LoadKeymap(Ak992Layout.SlotCount));
                Ak992Tester.Reset();
                Ak992Tester.Active = Ak992Tabs.SelectedItem == Ak992TesterTab;
                Ak992Colors.Load(dev, colors, light.Lighting.CustomGroup);
                Ak992Light.Load(dev, light.Profile, light.Lighting); // raises ModeChanged, which updates the colours tab
                var akMacros = Ak992MacroStore.Load();
                Ak992MacroEditor.Load(_catalog, akMacros, _akMacroBytes, Ak992MacroBytes);
                _akMacrosSaved = [.. akMacros];
                _akSavedGap = Ak992GapMs; // assume the macros on the keyboard were compiled with the current setting
                Message(L.T($"{SupportedKeyboard.Ak992.Name} conectado.", $"{SupportedKeyboard.Ak992.Name} connected."));
                StartAk992Status();
                StartAk992Undo();
            }
        }
        catch (Exception ex)
        {
            _connectError = ex.Message;
            HidTrace.Exception(ex, "connect");
            Message(ex.Message);
        }
        finally
        {
            if (_session is null) ReleaseLock(ref _h83Lock);
            if (_ak is null) ReleaseLock(ref _akLock);
            _connecting = false;
            ReportBusyElsewhere();
            UpdateShell();
        }
    }

    // ───────────────────────── One instance per keyboard ─────────────────────────

    private KeyboardLock? _h83Lock, _akLock;
    /// <summary>Keyboard found locked by another KBStudio window during the current connection pass.</summary>
    private SupportedKeyboard? _busyElsewhere;
    /// <summary>The same, as of the last finished pass (what the window shows; it only changes between passes).</summary>
    private SupportedKeyboard? _busyShown;

    /// <summary>Takes (or keeps) the lock of <paramref name="keyboard"/>. False when another KBStudio window holds it.</summary>
    private bool TakeLock(SupportedKeyboard keyboard, ref KeyboardLock? held)
    {
        held ??= KeyboardLock.TryTake(keyboard);
        if (held is null) _busyElsewhere ??= keyboard;
        return held is not null;
    }

    private static void ReleaseLock(ref KeyboardLock? held)
    {
        held?.Dispose();
        held = null;
    }

    /// <summary>
    /// When a keyboard becomes locked by another window: say so once, and bring that window to the front if the user is
    /// looking at this one (a window in the background must not jump the other one forward on its own).
    /// </summary>
    private void ReportBusyElsewhere()
    {
        if (_busyElsewhere == _busyShown) return;
        _busyShown = _busyElsewhere;
        if (_busyShown is not { } kb) return;
        HidTrace.Event(kb.Model == KeyboardModel.H83Pro ? "H83" : "AK992", TraceKind.Info, L.T("Abierto en otra ventana de KBStudio: no se abre aquí", "Open in another KBStudio window: not opened here"));
        Message(L.T($"{kb.Name} ya está abierto en otra ventana de KBStudio.", $"{kb.Name} is already open in another KBStudio window."));
        if (IsActive) OtherInstance.BringToFront();
    }

    private bool _devicesChanged = true;
    private Ak992Device? _ak;
    private int _akMacroBytes;

    /// <summary>Space the AK992 macros would take; throws FormatException naming a macro that cannot be compiled.</summary>
    private int Ak992MacroBytes(IReadOnlyList<string> texts) => Ak992Macros.BlobSizeFor(texts, _catalog);

    private async void SaveAk992Macros(List<string> texts)
    {
        var before = _akMacrosSaved;
        if (!await WriteAk992Macros(texts, size => L.T($"Macros guardadas en el teclado ({size} de {_akMacroBytes} bytes). Asígnalas a una tecla en la pestaña Teclas › Macros.", $"Macros saved to the keyboard ({size} of {_akMacroBytes} bytes). Assign them to a key in the Keys › Macros tab."))) return;
        Ak992MacroEditor.MarkSaved();
        RecordAk992(L.T("guardar macros", "save macros"), new AkMacrosState(before), new AkMacrosState([.. texts]));
    }

    /// <summary>The AK992 macro texts last written to the keyboard (what undo of macros works on).</summary>
    private string[] _akMacrosSaved = [];

    /// <summary>
    /// Compiles and uploads a macro set (user save, undo, redo, revert all) and keeps the app's copy in step. Shows
    /// <paramref name="done"/> on success (before any local-copy warning). False when the set cannot be compiled, does not
    /// fit, or the keyboard stopped answering.
    /// </summary>
    private async Task<bool> WriteAk992Macros(IReadOnlyList<string> texts, Func<int, string> done)
    {
        if (_ak is not { } dev) return false;
        var compiled = new List<IReadOnlyList<Ak992MacroEvent>>();
        int gap = Ak992GapMs;
        for (int i = 0; i < texts.Count; i++)
        {
            try { compiled.Add(Ak992Macros.Compile(texts[i], _catalog, gap)); }
            catch (FormatException ex)
            {
                Message($"Macro M{i}: {ex.Message}");
                MessageBox.Show(this, L.T($"La macro M{i} no se puede guardar en el AK992:\n\n{ex.Message}", $"Macro M{i} cannot be saved to the AK992:\n\n{ex.Message}"), "Macros",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }
        var blob = Ak992Macros.Build(compiled);
        if (blob.Length > _akMacroBytes)
        {
            Message(L.T($"Las macros ocupan {blob.Length} bytes y el AK992 solo tiene {_akMacroBytes}.", $"The macros take {blob.Length} bytes and the AK992 only has {_akMacroBytes}."));
            return false;
        }
        try
        {
            await Task.Run(() => dev.WriteMacros(blob));
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or ObjectDisposedException or AggregateException)
        {
            DropAk992(L.T("Se perdió la comunicación con el AK992.", "Lost communication with the AK992."));
            Message(ex.Message);
            _devicesChanged = true;
            UpdateShell();
            return false;
        }
        _akSavedGap = gap;
        Message(done(blob.Length));
        _akMacrosSaved = [.. texts];
        try { Ak992MacroStore.Save(texts); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message(L.T($"Macros guardadas en el teclado, pero no se pudo guardar la copia local: {ex.Message}", $"Macros saved to the keyboard, but the local copy could not be saved: {ex.Message}"));
        }
        return true;
    }

    private void DropAk992(string? reason)
    {
        if (_ak is null) return;
        Ak992Tester.Active = false;
        StopAk992Status();
        Ak992Keys.Unload();
        Ak992Light.Unload();
        Ak992Colors.Unload();
        _ak.Dispose();
        _ak = null;
        StopAk992Undo();
        ReleaseLock(ref _akLock);
        HidTrace.Event("AK992", TraceKind.Disconnect, reason ?? L.T("Cerrado", "Closed"));
        if (reason is not null) Message(reason);
    }
    private string? _connectError;
    // Entering bootloader mode drops the VIA session a moment before the firmware panel reports the bootloader:
    // keep the Firmware tab up meanwhile instead of flashing the "connect a keyboard" screen.
    private DateTime _firmwareHoldUntil;

    /// <summary>WM_DEVICECHANGE (sent to every top-level window when a device arrives or leaves).</summary>
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0219) _devicesChanged = true;
        return IntPtr.Zero;
    }

    private void Disconnect(string reason)
    {
        _session?.Dispose();
        _session = null;
        StopH83Undo();
        ReleaseLock(ref _h83Lock);
        HidTrace.Event("H83", TraceKind.Disconnect, reason);
        _testerTimer.Stop();
        Message(reason);
        FirmwareView.Refresh();
        UpdateShell();
    }

    /// <summary>
    /// Fits the window to what is connected: the H83 in normal mode gets every tab; the H83 in bootloader mode (or with
    /// a firmware write pending) gets only the Firmware tab; an AK992 gets its own panel; nothing connected hides the
    /// tabs behind a "connect a compatible keyboard" screen.
    /// </summary>
    private void UpdateShell()
    {
        bool h83 = _session is not null;
        // Bootloader/firmware state wins over anything else: that panel must never vanish while it matters.
        bool firmware = !h83 && (FirmwareView.NeedsAttention || DateTime.UtcNow < _firmwareHoldUntil);
        bool ak992 = !h83 && !firmware && _ak is not null;
        bool none = !h83 && !firmware && !ak992;

        Tabs.Visibility = h83 || firmware ? Visibility.Visible : Visibility.Collapsed;
        foreach (TabItem tab in Tabs.Items)
            tab.Visibility = h83 || tab == FirmwareTab ? Visibility.Visible : Visibility.Collapsed;
        if (firmware && Tabs.SelectedItem != FirmwareTab) Tabs.SelectedItem = FirmwareTab;
        Ak992Tabs.Visibility = ak992 ? Visibility.Visible : Visibility.Collapsed;
        NoKeyboardPanel.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
        NoKeyboardTitle.Text = _busyShown is not null ? L.T("Este teclado ya está abierto en otra ventana de KBStudio", "This keyboard is already open in another KBStudio window")
            : _connectError is null ? L.T("Conecta un teclado compatible", "Connect a supported keyboard") : L.T("No se pudo leer el teclado", "Could not read the keyboard");
        NoKeyboardText.Text = _busyShown is { } busy
            ? L.T($"{busy.Name}: ciérralo en la otra ventana (o cierra esa ventana) para usarlo aquí. Dos ventanas a la vez estropean las respuestas del teclado. Esta ventana lo abrirá sola cuando quede libre.",
                  $"{busy.Name}: close it in the other window (or close that window) to use it here. Two windows at once corrupt the keyboard's replies. This window opens it by itself once it is free.")
            : _connectError ?? L.T("Conéctalo con el cable USB. La app lo detecta sola en cuanto aparece.", "Plug it in with the USB cable. The app detects it automatically as soon as it appears.");

        var h83Name = SupportedKeyboard.H83Pro.Name;
        (StatusText.Text, StatusDot.Fill, Title) =
            h83 ? (L.T($"{h83Name} · VIA protocolo {_session!.ProtocolVersion}", $"{h83Name} · VIA protocol {_session!.ProtocolVersion}"), (Brush)FindResource("PressedBrush"), $"KBStudio · {h83Name}")
            : firmware ? (L.T($"{h83Name} · modo de carga", $"{h83Name} · bootloader mode"), Brushes.Orange, $"KBStudio · {h83Name}")
            : ak992 ? (L.T($"{SupportedKeyboard.Ak992.Name} · por cable", $"{SupportedKeyboard.Ak992.Name} · wired"), (Brush)FindResource("PressedBrush"), $"KBStudio · {SupportedKeyboard.Ak992.Name}")
            : _busyShown is { } held ? (L.T($"{held.Name} · en otra ventana", $"{held.Name} · in another window"), Brushes.Gray, "KBStudio")
            : (L.T("Sin teclado", "No keyboard"), Brushes.Gray, "KBStudio");
        ReloadButton.Visibility = h83 ? Visibility.Visible : Visibility.Collapsed;
        ReloadButton.IsEnabled = h83 && !_connecting;
        UpdateUndoUi();
    }

    private void Message(string text) => MessageText.Text = $"{DateTime.Now:HH:mm:ss}  {text}";

    /// <summary>Runs a device action; on I/O failure drops the session so the timer reconnects.</summary>
    private bool Device(Action<KeyboardSession> action, string? success = null)
    {
        if (_session is null) return false;
        try
        {
            action(_session);
            if (success is not null) Message(success);
            return true;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or ObjectDisposedException or AggregateException)
        {
            Disconnect(L.T("Se perdió la comunicación con el teclado.", "Lost communication with the keyboard."));
            Message(ex.Message);
        }
        catch (Exception ex)
        {
            Message(ex.Message);
        }
        return false;
    }

    private async void Reload_Click(object sender, RoutedEventArgs e)
    {
        if (_session is not { } s || _connecting) return;
        // Load is ~100 round trips: run it off the UI thread, with the UI and the pollers paused meanwhile.
        _connecting = true;
        _testerTimer.Stop();
        Tabs.IsEnabled = ReloadButton.IsEnabled = false;
        Message(L.T("Recargando…", "Reloading…"));
        try
        {
            await Task.Run(s.Load);
            PopulateFromSession();
            Message(L.T("Configuración recargada.", "Settings reloaded."));
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or ObjectDisposedException or AggregateException)
        {
            Disconnect(L.T("Se perdió la comunicación con el teclado.", "Lost communication with the keyboard."));
            Message(ex.Message);
        }
        catch (Exception ex) { Message(ex.Message); }
        finally
        {
            _connecting = false;
            Tabs.IsEnabled = true;
            ReloadButton.IsEnabled = _session is not null;
            if (Tabs.SelectedItem == TesterTab && _session is not null) _testerTimer.Start();
        }
    }
}
