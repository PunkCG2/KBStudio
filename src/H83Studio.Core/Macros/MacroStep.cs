using System.Text;

namespace H83Studio.Core.Macros;

public enum MacroStepKind { Text, Tap, Combo, Down, Up, Delay, Mouse }

/// <summary>What a <see cref="MacroStepKind.Mouse"/> block does with its button.</summary>
public enum MacroMouseAction { Click, Down, Up }

/// <summary>
/// One block of a macro. Keys are keycode names (e.g. "KC_LCTL"); Text is typed literally; DelayMs waits.
/// Tap/Down/Up use exactly one key; Combo uses two or more (pressed in order, released in reverse).
/// Mouse uses one button name from <see cref="MacroMouse.Buttons"/> in Keys and <see cref="Mouse"/> for the action;
/// only keyboards that can send mouse events in macros (the AK992) accept it.
/// </summary>
public sealed record MacroStep(MacroStepKind Kind, string Text = "", IReadOnlyList<string>? Keys = null, int DelayMs = 0,
    MacroMouseAction Mouse = MacroMouseAction.Click)
{
    public IReadOnlyList<string> KeyList => Keys ?? [];

    public static MacroStep TextStep(string text) => new(MacroStepKind.Text, Text: text);
    public static MacroStep TapStep(string key) => new(MacroStepKind.Tap, Keys: [key]);
    public static MacroStep ComboStep(params string[] keys) => new(MacroStepKind.Combo, Keys: keys);
    public static MacroStep DownStep(string key) => new(MacroStepKind.Down, Keys: [key]);
    public static MacroStep UpStep(string key) => new(MacroStepKind.Up, Keys: [key]);
    public static MacroStep DelayStep(int ms) => new(MacroStepKind.Delay, DelayMs: ms);
    public static MacroStep MouseStep(string button, MacroMouseAction action = MacroMouseAction.Click) =>
        new(MacroStepKind.Mouse, Keys: [button], Mouse: action);
}

/// <summary>
/// Mouse buttons a macro can use. In the text syntax a button is written with '@': {@LEFT} clicks,
/// {+@LEFT} presses and {-@LEFT} releases.
/// </summary>
public static class MacroMouse
{
    public const char Prefix = '@';

    /// <summary>Button names in display order, with the bit each one has in a mouse button mask.</summary>
    public static readonly IReadOnlyList<(string Name, byte Mask)> Buttons =
    [
        ("LEFT", 0x01), ("RIGHT", 0x02), ("MIDDLE", 0x04), ("BACK", 0x08), ("FORWARD", 0x10),
    ];

    public static bool TryMask(string name, out byte mask)
    {
        foreach (var (n, m) in Buttons)
            if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) { mask = m; return true; }
        mask = 0;
        return false;
    }

    /// <summary>The button name in the interface language.</summary>
    public static string Label(string name) => name.ToUpperInvariant() switch
    {
        "LEFT" => L.T("Izquierdo", "Left"),
        "RIGHT" => L.T("Derecho", "Right"),
        "MIDDLE" => L.T("Central", "Middle"),
        "BACK" => L.T("Atrás", "Back"),
        "FORWARD" => L.T("Adelante", "Forward"),
        _ => name,
    };

    /// <summary>True when the macro text has any mouse block.</summary>
    public static bool Uses(string text)
    {
        try { return MacroSteps.Parse(text).Any(s => s.Kind == MacroStepKind.Mouse); }
        catch (FormatException) { return false; }
    }
}

/// <summary>Converts between the macro text syntax used by <see cref="MacroCodec"/> and a list of blocks.</summary>
public static class MacroSteps
{
    /// <summary>Parses macro text into blocks. Throws FormatException on unbalanced braces.</summary>
    public static List<MacroStep> Parse(string text)
    {
        var steps = new List<MacroStep>();
        var literal = new StringBuilder();
        void FlushText()
        {
            if (literal.Length == 0) return;
            steps.Add(MacroStep.TextStep(literal.ToString()));
            literal.Clear();
        }

        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '\\' && i + 1 < text.Length) { literal.Append(text[i + 1]); i += 2; continue; }
            if (c == '}') throw new FormatException(L.T("'}' sin '{' de apertura.", "'}' without an opening '{'."));
            if (c != '{') { literal.Append(c); i++; continue; }

            int end = text.IndexOf('}', i);
            if (end < 0) throw new FormatException(L.T("Falta '}' de cierre.", "Missing closing '}'."));
            var expr = text[(i + 1)..end].Replace(" ", "");
            i = end + 1;
            if (expr.Length == 0) continue;
            FlushText();

            if (int.TryParse(expr, out var ms)) steps.Add(MacroStep.DelayStep(ms));
            else if (expr[0] == MacroMouse.Prefix) steps.Add(MacroStep.MouseStep(expr[1..].ToUpperInvariant()));
            else if (expr[0] is '+' or '-' && expr.Length > 1 && expr[1] == MacroMouse.Prefix)
                steps.Add(MacroStep.MouseStep(expr[2..].ToUpperInvariant(), expr[0] == '+' ? MacroMouseAction.Down : MacroMouseAction.Up));
            else if (expr[0] == '+') steps.Add(MacroStep.DownStep(expr[1..]));
            else if (expr[0] == '-') steps.Add(MacroStep.UpStep(expr[1..]));
            else
            {
                var keys = expr.Split(',', StringSplitOptions.RemoveEmptyEntries);
                steps.Add(keys.Length == 1 ? MacroStep.TapStep(keys[0]) : MacroStep.ComboStep(keys));
            }
        }
        FlushText();
        return MergeCombos(steps);
    }

    /// <summary>
    /// The keyboard stores a combination as presses then releases in reverse, which reads back as
    /// {+A}{+B}{-B}{-A}. Turn such runs (2+ keys) into one Combo block.
    /// </summary>
    private static List<MacroStep> MergeCombos(List<MacroStep> steps)
    {
        var result = new List<MacroStep>();
        int i = 0;
        while (i < steps.Count)
        {
            int n = 0;
            while (i + n < steps.Count && steps[i + n].Kind == MacroStepKind.Down) n++;
            if (n >= 2 && i + 2 * n <= steps.Count)
            {
                var downs = steps.GetRange(i, n).Select(s => s.KeyList[0]).ToList();
                bool match = true;
                for (int k = 0; k < n; k++)
                {
                    var up = steps[i + n + k];
                    if (up.Kind != MacroStepKind.Up || !string.Equals(up.KeyList[0], downs[n - 1 - k], StringComparison.OrdinalIgnoreCase))
                    { match = false; break; }
                }
                if (match)
                {
                    result.Add(MacroStep.ComboStep([.. downs]));
                    i += 2 * n;
                    continue;
                }
            }
            result.Add(steps[i]);
            i++;
        }
        return result;
    }

    /// <summary>Writes blocks back as macro text.</summary>
    public static string ToText(IEnumerable<MacroStep> steps)
    {
        var sb = new StringBuilder();
        foreach (var s in steps)
        {
            switch (s.Kind)
            {
                case MacroStepKind.Text:
                    foreach (char c in s.Text)
                    {
                        if (c is '{' or '}' or '\\') sb.Append('\\');
                        sb.Append(c);
                    }
                    break;
                case MacroStepKind.Tap: if (s.KeyList.Count > 0) sb.Append('{').Append(s.KeyList[0]).Append('}'); break;
                case MacroStepKind.Combo: if (s.KeyList.Count > 0) sb.Append('{').Append(string.Join(",", s.KeyList)).Append('}'); break;
                case MacroStepKind.Down: if (s.KeyList.Count > 0) sb.Append("{+").Append(s.KeyList[0]).Append('}'); break;
                case MacroStepKind.Up: if (s.KeyList.Count > 0) sb.Append("{-").Append(s.KeyList[0]).Append('}'); break;
                case MacroStepKind.Delay: sb.Append('{').Append(Math.Max(0, s.DelayMs)).Append('}'); break;
                case MacroStepKind.Mouse when s.KeyList.Count > 0:
                    sb.Append('{').Append(s.Mouse switch { MacroMouseAction.Down => "+", MacroMouseAction.Up => "-", _ => "" })
                      .Append(MacroMouse.Prefix).Append(s.KeyList[0]).Append('}');
                    break;
            }
        }
        return sb.ToString();
    }
}
