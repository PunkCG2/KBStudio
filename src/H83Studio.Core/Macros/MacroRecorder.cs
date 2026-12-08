using H83Studio.Core.Keycodes;

namespace H83Studio.Core.Macros;

/// <summary>A recorded key event: HID usage (= QMK basic keycode), press or release, time in ms.</summary>
public readonly record struct KeyEvent(bool Down, byte Key, long TimeMs);

/// <summary>
/// Turns recorded key events into macro blocks:
/// letters, digits and space become Text (Shift+letter = uppercase); modifiers + a key become a Combo;
/// a lone modifier tap becomes a Tap; anything else becomes Down/Up. Optional pauses become Delay blocks.
/// Symbols stay as keys because what they print depends on the computer's keyboard layout.
/// </summary>
public sealed class MacroRecorder(KeycodeCatalog catalog)
{
    public const int MinDelayMs = 100;

    private static bool IsModifier(byte k) => k is >= 0xE0 and <= 0xE7;
    private static bool IsShift(byte k) => k is 0xE1 or 0xE5;

    /// <summary>The character a key types with no modifiers or with Shift, or null when it must stay a key.</summary>
    private static char? TextChar(byte k, bool shift) => k switch
    {
        >= 0x04 and <= 0x1D => (char)((shift ? 'A' : 'a') + (k - 0x04)),
        >= 0x1E and <= 0x26 when !shift => (char)('1' + (k - 0x1E)),
        0x27 when !shift => '0',
        0x2C when !shift => ' ',
        _ => null,
    };

    public List<MacroStep> ToSteps(IReadOnlyList<KeyEvent> events, bool includeDelays)
    {
        var steps = new List<MacroStep>();
        var held = new HashSet<byte>();
        var pendingMods = new List<byte>(); // modifiers held but not yet written as Down
        var usedMods = new HashSet<byte>(); // pending modifiers consumed by a Combo or Shift text
        var emittedDown = new HashSet<byte>();
        long? lastTime = null;
        bool lastWasText = false;

        void Emit(MacroStep step, long time)
        {
            if (includeDelays && lastTime is long t && time - t >= MinDelayMs)
            {
                steps.Add(MacroStep.DelayStep((int)Math.Round((time - t) / 10.0) * 10));
                lastWasText = false;
            }
            if (step.Kind == MacroStepKind.Text && lastWasText && steps.Count > 0)
                steps[^1] = MacroStep.TextStep(steps[^1].Text + step.Text);
            else
                steps.Add(step);
            lastWasText = step.Kind == MacroStepKind.Text;
            lastTime = time;
        }

        void FlushPendingAsDown(long time)
        {
            foreach (var m in pendingMods.Where(m => !usedMods.Contains(m)).ToList())
            {
                Emit(MacroStep.DownStep(Name(m)), time);
                emittedDown.Add(m);
                pendingMods.Remove(m);
            }
        }

        for (int i = 0; i < events.Count; i++)
        {
            var e = events[i];
            if (e.Down)
            {
                if (!held.Add(e.Key)) continue; // auto-repeat
                if (IsModifier(e.Key)) { pendingMods.Add(e.Key); continue; }

                // A tap is a press immediately followed by its own release.
                bool isTap = i + 1 < events.Count && !events[i + 1].Down && events[i + 1].Key == e.Key;
                if (!isTap)
                {
                    FlushPendingAsDown(e.TimeMs);
                    Emit(MacroStep.DownStep(Name(e.Key)), e.TimeMs);
                    emittedDown.Add(e.Key);
                    continue;
                }

                var mods = pendingMods.ToList();
                bool shiftOnly = mods.Count > 0 && mods.All(IsShift);
                char? ch = mods.Count == 0 ? TextChar(e.Key, false) : shiftOnly ? TextChar(e.Key, true) : null;
                if (ch is char c)
                    Emit(MacroStep.TextStep(c.ToString()), e.TimeMs);
                else if (mods.Count > 0)
                    Emit(MacroStep.ComboStep([.. mods.Select(Name), Name(e.Key)]), e.TimeMs);
                else
                    Emit(MacroStep.TapStep(Name(e.Key)), e.TimeMs);
                foreach (var m in mods) usedMods.Add(m);

                held.Remove(e.Key);
                i++; // skip the release
            }
            else
            {
                if (!held.Remove(e.Key)) continue; // release of a key pressed before recording started
                if (emittedDown.Remove(e.Key))
                    Emit(MacroStep.UpStep(Name(e.Key)), e.TimeMs);
                else if (pendingMods.Remove(e.Key) && !usedMods.Remove(e.Key))
                    Emit(MacroStep.TapStep(Name(e.Key)), e.TimeMs); // modifier pressed alone
                else
                    usedMods.Remove(e.Key);
            }
        }

        // Keys still held when recording stopped: release them so the macro never leaves keys stuck.
        foreach (var k in emittedDown.ToList()) steps.Add(MacroStep.UpStep(Name(k)));
        return steps;
    }

    private string Name(byte k) => catalog.ToCode(k);
}
