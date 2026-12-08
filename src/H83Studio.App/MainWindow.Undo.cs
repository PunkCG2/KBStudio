using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using H83Studio.Core;
using H83Studio.Core.Ajazz;
using H83Studio.Core.Lighting;
using H83Studio.Core.Undo;

namespace H83Studio.App;

/// <summary>
/// Undo / redo / revert all, for keys, per-key colours and saved macros.
/// <para>
/// Design: one <see cref="UndoStack{T}"/> per keyboard (H83 and AK992), with labelled steps from every area, so Ctrl+Z
/// always undoes the last change the user made on the keyboard in front of them. A step holds whole snapshots of one
/// area (keymap + knob, all per-key colours, or the saved macro set) before and after the change; undo writes the
/// "before" snapshot back through the same write paths as a normal edit (Device()/KeyboardSession on the H83, the
/// panels' own writers and Ak992Device on the AK992, so the command whitelist and the app's copies apply), writing only
/// what differs. A step leaves the history only once its write succeeded.
/// </para>
/// <para>
/// "Revert all" writes the snapshot taken when the keyboard connected (all three areas) and is itself one undoable step.
/// The "unreverted changes" marker compares the current snapshot with that one.
/// The history is cleared on disconnect, reload (H83) and backup restore, because the keyboard then holds something the
/// steps were not recorded against; the connect snapshot is kept, so "revert all" can still go back past a restore.
/// </para>
/// </summary>
public partial class MainWindow
{
    // ───────────────────────── Snapshots ─────────────────────────

    private abstract record UndoState;
    private sealed record H83KeysState(ushort[,,] Keymap, ushort[,,] Encoders) : UndoState;
    private sealed record H83ColorsState(Hsv[] Colors) : UndoState;
    private sealed record H83MacrosState(string[] Texts) : UndoState;
    private sealed record AkKeysState(Ak992Keymap Keymap) : UndoState;
    private sealed record AkColorsState(Ak992CustomColors[] Groups) : UndoState;
    private sealed record AkMacrosState(string[] Texts) : UndoState;
    /// <summary>Several areas at once ("revert all").</summary>
    private sealed record AllState(UndoState[] Parts) : UndoState;

    private static bool Same(UndoState a, UndoState b) => (a, b) switch
    {
        (H83KeysState x, H83KeysState y) => UndoDiff.Same(x.Keymap, y.Keymap) && UndoDiff.Same(x.Encoders, y.Encoders),
        (H83ColorsState x, H83ColorsState y) => x.Colors.AsSpan().SequenceEqual(y.Colors),
        (H83MacrosState x, H83MacrosState y) => UndoDiff.SameTexts(x.Texts, y.Texts),
        (AkKeysState x, AkKeysState y) => x.Keymap.Count == y.Keymap.Count && !x.Keymap.DiffersFrom(y.Keymap).Any(),
        (AkColorsState x, AkColorsState y) => x.Groups.Length == y.Groups.Length &&
                                              x.Groups.Zip(y.Groups).All(p => p.First.ToBytes().AsSpan().SequenceEqual(p.Second.ToBytes())),
        (AkMacrosState x, AkMacrosState y) => UndoDiff.SameTexts(x.Texts, y.Texts),
        (AllState x, AllState y) => x.Parts.Length == y.Parts.Length && x.Parts.Zip(y.Parts).All(p => Same(p.First, p.Second)),
        _ => false,
    };

    private sealed class StateComparer : IEqualityComparer<UndoState>
    {
        public bool Equals(UndoState? x, UndoState? y) => x is not null && y is not null && Same(x, y);
        public int GetHashCode(UndoState obj) => obj.GetType().GetHashCode();
    }

    private readonly UndoStack<UndoState> _h83Undo = new(comparer: new StateComparer());
    private readonly UndoStack<UndoState> _akUndo = new(comparer: new StateComparer());
    /// <summary>What each keyboard held when it connected (for "revert all" and the marker); null when not connected.</summary>
    private AllState? _h83Baseline, _akBaseline;
    private bool _undoRunning;

    /// <summary>History of the keyboard on screen, or null when none can be edited (none connected, bootloader).</summary>
    private UndoStack<UndoState>? ActiveUndo => _session is not null ? _h83Undo : _ak is not null ? _akUndo : null;
    private AllState? ActiveBaseline => _session is not null ? _h83Baseline : _ak is not null ? _akBaseline : null;
    private AllState? ActiveNow() => _session is not null ? H83Now() : _ak is not null ? AkNow() : null;

    private H83KeysState H83Keys(KeyboardSession s) => new((ushort[,,])s.Keymap.Clone(), (ushort[,,])s.Encoders.Clone());

    private AllState? H83Now()
    {
        if (_session is not { } s) return null;
        var parts = new List<UndoState> { H83Keys(s) };
        if (s.PerKey is not null) parts.Add(new H83ColorsState((Hsv[])s.PerKeyColors.Clone()));
        parts.Add(new H83MacrosState([.. s.Macros]));
        return new AllState([.. parts]);
    }

    private AllState? AkNow()
    {
        if (_ak is null || Ak992Keys.Current is not { } keys || Ak992Colors.Snapshot() is not { } colors) return null;
        return new AllState([new AkKeysState(keys), new AkColorsState(colors), new AkMacrosState([.. _akMacrosSaved])]);
    }

    // ───────────────────────── Set-up and recording ─────────────────────────

    private void InitUndo()
    {
        _h83Undo.Changed += UpdateUndoUi;
        _akUndo.Changed += UpdateUndoUi;
        PerKeyView.Painted += (label, before, after) => RecordH83(label, new H83ColorsState(before), new H83ColorsState(after));
        Ak992Keys.Changed += (label, before, after) => RecordAk992(label, new AkKeysState(before), new AkKeysState(after));
        Ak992Colors.Painted += (label, before, after, mergeKey) => RecordAk992(label, new AkColorsState(before), new AkColorsState(after), mergeKey);
    }

    /// <summary>The H83 just connected: empty history, and remember what it holds.</summary>
    private void StartH83Undo()
    {
        _h83Undo.Clear();
        _h83Baseline = H83Now();
        UpdateUndoUi();
    }

    private void StopH83Undo()
    {
        _h83Undo.Clear();
        _h83Baseline = null;
        UpdateUndoUi();
    }

    private void StartAk992Undo()
    {
        _akUndo.Clear();
        _akBaseline = AkNow();
        UpdateUndoUi();
    }

    private void StopAk992Undo()
    {
        _akUndo.Clear();
        _akBaseline = null;
        UpdateUndoUi();
    }

    private void RecordH83(string label, UndoState before, UndoState after, string? mergeKey = null)
    {
        _h83Undo.Record(label, before, after, mergeKey);
        UpdateUndoUi();
    }

    private void RecordAk992(string label, UndoState before, UndoState after, string? mergeKey = null)
    {
        _akUndo.Record(label, before, after, mergeKey);
        UpdateUndoUi();
    }

    private static string OneLine(string label) => label.Length == 0 ? "∅" : label.Replace('\n', ' ');

    // ───────────────────────── Buttons and shortcuts ─────────────────────────

    private string? _revertTip;
    /// <summary>The Revert all tooltip from the XAML (read once, before the first update extends it).</summary>
    private string RevertTip => _revertTip ??= RevertButton.ToolTip as string ?? "";

    private void UpdateUndoUi()
    {
        var stack = ActiveUndo;
        UndoBar.Visibility = stack is null ? Visibility.Collapsed : Visibility.Visible;
        if (stack is null) return;
        bool idle = !_undoRunning;
        UndoButton.IsEnabled = idle && stack.CanUndo;
        RedoButton.IsEnabled = idle && stack.CanRedo;
        UndoButton.ToolTip = stack.NextUndo is { } u ? L.T($"Deshacer: {u.Label} (Ctrl+Z)", $"Undo: {u.Label} (Ctrl+Z)") : L.T("Nada que deshacer (Ctrl+Z)", "Nothing to undo (Ctrl+Z)");
        RedoButton.ToolTip = stack.NextRedo is { } r ? L.T($"Rehacer: {r.Label} (Ctrl+Y)", $"Redo: {r.Label} (Ctrl+Y)") : L.T("Nada que rehacer (Ctrl+Y)", "Nothing to redo (Ctrl+Y)");
        bool differs = ActiveBaseline is { } baseline && ActiveNow() is { } now && !Same(now, baseline);
        RevertButton.IsEnabled = idle && differs;
        // Unreverted changes are marked by an accent outline on the button (a separate label overlapped the tabs).
        if (differs)
        {
            RevertButton.SetResourceReference(Control.BorderBrushProperty, "AccentBrush");
            RevertButton.BorderThickness = new Thickness(2);
        }
        else
        {
            RevertButton.ClearValue(Control.BorderBrushProperty);
            RevertButton.ClearValue(Control.BorderThicknessProperty);
        }
        RevertButton.ToolTip = differs ? RevertTip + L.T("\n\nHay cambios desde que se conectó el teclado.", "\n\nThere are changes since the keyboard connected.") : RevertTip;
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => _ = Step(undo: true);
    private void Redo_Click(object sender, RoutedEventArgs e) => _ = Step(undo: false);

    /// <summary>Ctrl+Z, Ctrl+Y and Ctrl+Shift+Z. Text boxes keep their own undo; the key tester and the macro recorder swallow keys before this.</summary>
    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || System.Windows.Input.Keyboard.FocusedElement is TextBoxBase) return;
        var mods = System.Windows.Input.Keyboard.Modifiers;
        bool undo = e.Key == Key.Z && mods == ModifierKeys.Control;
        bool redo = (e.Key == Key.Y && mods == ModifierKeys.Control) || (e.Key == Key.Z && mods == (ModifierKeys.Control | ModifierKeys.Shift));
        if (!undo && !redo) return;
        e.Handled = true;
        _ = Step(undo);
    }

    /// <summary>
    /// While an undo writes, the AK992 tabs are disabled (its writes are asynchronous) so no new edit lands in the middle
    /// of it. H83 writes run on the UI thread, so nothing can interleave there.
    /// </summary>
    private void SetUndoRunning(bool running)
    {
        _undoRunning = running;
        if (_session is null && _ak is not null) Ak992Tabs.IsEnabled = !running;
        else if (!running) Ak992Tabs.IsEnabled = true; // the AK992 was dropped meanwhile
    }

    private bool CanRunUndo =>!_undoRunning && !_connecting && !FirmwareView.IsBusy && (_ak is null || Ak992Tabs.IsEnabled);

    private async Task Step(bool undo)
    {
        if (ActiveUndo is not { } stack || !CanRunUndo) return;
        var step = undo ? stack.NextUndo : stack.NextRedo;
        if (step is null)
        {
            Message(undo ? L.T("No hay nada que deshacer.", "Nothing to undo.") : L.T("No hay nada que rehacer.", "Nothing to redo."));
            return;
        }
        var target = undo ? step.Before : step.After;
        if (!ConfirmMacroEditorDiscard(target)) return;
        SetUndoRunning(true);
        UpdateUndoUi();
        try
        {
            if (!await Apply(target))
            {
                Message(undo ? L.T($"No se pudo deshacer: {step.Label}.", $"Could not undo: {step.Label}.") : L.T($"No se pudo rehacer: {step.Label}.", $"Could not redo: {step.Label}."));
                return;
            }
            // The history may have been cleared meanwhile (the keyboard was lost): only move the step if it is still there.
            if (undo && ReferenceEquals(stack.NextUndo, step)) stack.CompleteUndo();
            else if (!undo && ReferenceEquals(stack.NextRedo, step)) stack.CompleteRedo();
            Message(undo ? L.T($"Deshecho: {step.Label}.", $"Undone: {step.Label}.") : L.T($"Rehecho: {step.Label}.", $"Redone: {step.Label}."));
        }
        finally
        {
            SetUndoRunning(false);
            UpdateUndoUi();
        }
    }

    private async void RevertAll_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveUndo is not { } stack || !CanRunUndo || ActiveBaseline is not { } baseline || ActiveNow() is not { } now) return;
        if (Same(now, baseline)) { Message(L.T("No hay cambios desde que se conectó el teclado.", "No changes since the keyboard connected.")); return; }
        bool h83 = _session is not null;
        var text = L.T("Se volverán a escribir en el teclado las teclas, la perilla, los colores por tecla y las macros tal como estaban al conectarlo (volver a como estaba al abrir). ",
                       "The keys, knob, per-key colors and macros will be written back to the keyboard as they were when it connected (back to how it was when opened). ") +
                   L.T("La iluminación general y los ajustes no cambian. Se puede deshacer con Ctrl+Z.", "General lighting and settings do not change. It can be undone with Ctrl+Z.") +
                   (h83 && now.Parts.OfType<H83ColorsState>().Any() ? L.T("\n\nLos colores por tecla quedan sin guardar hasta que pulses «Guardar en el teclado».", "\n\nPer-key colors stay unsaved until you press “Save to keyboard”.") : "") +
                   L.T("\n\n¿Continuar?", "\n\nContinue?");
        if (MessageBox.Show(this, text, L.T("Revertir todo", "Revert all"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (!ConfirmMacroEditorDiscard(baseline)) return;

        SetUndoRunning(true);
        UpdateUndoUi();
        bool ok;
        try { ok = await Apply(baseline); }
        finally { SetUndoRunning(false); }
        // Record what was actually written, even if only part of it was (the history is gone if the keyboard was lost).
        if (ActiveUndo == stack && ActiveNow() is { } after)
        {
            stack.Record(ok ? L.T("revertir todo", "revert all") : L.T("revertir todo (parcial)", "revert all (partial)"), now, after);
            stack.Seal();
        }
        Message(ok ? L.T("Todo vuelve a estar como al conectar el teclado.", "Everything is back to how it was when the keyboard connected.")
                   : L.T("No se pudo revertir todo; lo escrito se puede deshacer con Ctrl+Z.", "Could not revert everything; what was written can be undone with Ctrl+Z."));
        UpdateUndoUi();
    }

    /// <summary>
    /// Writing a macro set reloads the macro editor: when that would drop edits the user has not saved, ask first.
    /// </summary>
    private bool ConfirmMacroEditorDiscard(UndoState target)
    {
        bool touchesMacros = Parts(target).Any(p => p switch
        {
            H83MacrosState m => _session is { } s && !UndoDiff.SameTexts(m.Texts, s.Macros),
            AkMacrosState m => !UndoDiff.SameTexts(m.Texts, _akMacrosSaved),
            _ => false,
        });
        if (!touchesMacros) return true;
        var editor = _session is not null ? MacroEditorView : Ak992MacroEditor;
        if (!editor.HasUnsavedChanges) return true;
        return MessageBox.Show(this,
            L.T("El editor de macros tiene cambios sin guardar. Este paso cambia las macros guardadas y esos cambios se perderán.\n\n¿Continuar?",
                "The macro editor has unsaved changes. This step changes the saved macros and those changes will be lost.\n\nContinue?"),
            "Macros", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    private static IEnumerable<UndoState> Parts(UndoState s) => s is AllState all ? all.Parts.SelectMany(Parts) : [s];

    // ───────────────────────── Writing a snapshot ─────────────────────────

    /// <summary>Writes a snapshot through the normal write paths, only where it differs from the keyboard now.</summary>
    private async Task<bool> Apply(UndoState target)
    {
        switch (target)
        {
            case AllState all:
                foreach (var part in all.Parts)
                    if (!await Apply(part)) return false;
                return true;

            case H83KeysState keys:
                return ApplyH83Keys(keys);

            case H83ColorsState colors:
            {
                if (_session is not { PerKey: not null } s) return false;
                var groups = UndoDiff.ColorGroups(s.PerKeyColors, colors.Colors);
                if (groups.Count == 0) return true;
                if (!Device(kb => { foreach (var (color, leds) in groups) kb.SetPerKeyColor(leds, color); })) return false;
                PerKeyView.ColorsChangedElsewhere();
                return true;
            }

            case H83MacrosState macros:
            {
                if (_session is not { } s) return false;
                if (UndoDiff.SameTexts(s.Macros, macros.Texts)) return true;
                if (!Device(kb => kb.SaveMacros(macros.Texts))) return false;
                PopulateMacros(); // the editor shows the macro set now on the keyboard
                return true;
            }

            case AkKeysState keys:
                if (Ak992Keys.Current is not { } current || Ak992Keys.Busy) return false;
                if (Same(new AkKeysState(current), keys)) return true;
                return await Ak992Keys.WriteKeymap(keys.Keymap);

            case AkColorsState colors:
                if (Ak992Colors.Busy) return false;
                return await Ak992Colors.WriteGroups(colors.Groups);

            case AkMacrosState macros:
                if (UndoDiff.SameTexts(_akMacrosSaved, macros.Texts)) return true;
                if (!await WriteAk992Macros(macros.Texts, size => L.T($"Macros escritas en el teclado ({size} de {_akMacroBytes} bytes).", $"Macros written to the keyboard ({size} of {_akMacroBytes} bytes)."))) return false;
                Ak992MacroEditor.Load(_catalog, macros.Texts, _akMacroBytes, Ak992MacroBytes);
                return true;

            default:
                return false;
        }
    }

    private bool ApplyH83Keys(H83KeysState target)
    {
        if (_session is not { } s) return false;
        static bool SameShape(Array a, Array b) => a.Rank == b.Rank && Enumerable.Range(0, a.Rank).All(d => a.GetLength(d) == b.GetLength(d));
        if (!SameShape(s.Keymap, target.Keymap) || !SameShape(s.Encoders, target.Encoders))
        {
            Message(L.T("El teclado tiene otra forma de keymap que la guardada para deshacer.", "The keyboard's keymap has a different shape than the one saved for undo."));
            return false;
        }
        var cells = UndoDiff.Cells(s.Keymap, target.Keymap);
        var knob = UndoDiff.Cells(s.Encoders, target.Encoders);
        if (cells.Count == 0 && knob.Count == 0) return true;
        bool ok = Device(kb =>
        {
            foreach (var (layer, row, col) in cells) kb.SetKey(layer, row, col, target.Keymap[layer, row, col]);
            foreach (var (layer, encoder, dir) in knob) kb.SetEncoder(layer, encoder, dir == 1, target.Encoders[layer, encoder, dir]);
        });
        if (_session is null) return false; // lost during the write
        _keymapVersion++;
        // Show the layer the change was on when it was all on one other layer.
        var layers = cells.Select(c => c.I).Concat(knob.Select(k => k.I)).Distinct().ToList();
        if (layers.Count == 1 && layers[0] != _layer && layers[0] < _session.LayerCount)
        {
            _layer = layers[0];
            BuildLayerButtons();
        }
        RefreshKeymap();
        return ok;
    }
}
