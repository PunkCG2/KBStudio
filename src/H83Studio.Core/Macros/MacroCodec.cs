using System.Text;
using H83Studio.Core.Keycodes;

namespace H83Studio.Core.Macros;

/// <summary>
/// Converts between VIA macro text and the QMK macro buffer (VIA protocol 11+ format).
/// Text syntax (same as VIA): plain text is typed as-is; {KC_A} taps a key;
/// {KC_LCTL,KC_C} presses keys in order and releases in reverse; {+KC_LSFT} press; {-KC_LSFT} release;
/// {250} waits 250 ms; \{ and \} type literal braces.
/// Buffer: each macro ends with 0x00; 0x01 0x01 kc = tap, 0x01 0x02 kc = down, 0x01 0x03 kc = up,
/// 0x01 0x04 "digits" '|' = delay. Only basic keycodes (0x00-0xFF) are allowed in actions.
/// </summary>
public sealed class MacroCodec(KeycodeCatalog catalog)
{
    private const byte Prefix = 0x01, Tap = 0x01, Down = 0x02, Up = 0x03, Delay = 0x04, DelayEnd = (byte)'|';

    public byte[] Encode(IReadOnlyList<string> macros)
    {
        var bytes = new List<byte>();
        for (int i = 0; i < macros.Count; i++)
        {
            try { EncodeOne(macros[i], bytes); }
            catch (FormatException ex) { throw new FormatException(L.T($"Macro M{i}: {ex.Message}", $"Macro M{i}: {ex.Message}"), ex); }
            bytes.Add(0x00);
        }
        return bytes.ToArray();
    }

    public List<string> Decode(byte[] buffer, int count)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        int i = 0;
        while (i < buffer.Length && result.Count < count)
        {
            byte b = buffer[i];
            if (b == 0x00)
            {
                result.Add(sb.ToString());
                sb.Clear();
            }
            else if (b == Prefix && i + 1 < buffer.Length)
            {
                byte action = buffer[++i];
                bool hasKey = i + 1 < buffer.Length; // a truncated buffer must not read past its end
                switch (action)
                {
                    case Tap when hasKey: sb.Append('{').Append(KeyName(buffer[++i])).Append('}'); break;
                    case Down when hasKey: sb.Append("{+").Append(KeyName(buffer[++i])).Append('}'); break;
                    case Up when hasKey: sb.Append("{-").Append(KeyName(buffer[++i])).Append('}'); break;
                    case Tap or Down or Up: break;
                    case Delay:
                        var digits = new StringBuilder();
                        while (++i < buffer.Length && buffer[i] != DelayEnd) digits.Append((char)buffer[i]);
                        sb.Append('{').Append(digits).Append('}');
                        break;
                    default: sb.Append($"{{?0x{action:X2}}}"); break;
                }
            }
            else
            {
                char c = (char)b;
                if (c is '{' or '}' or '\\') sb.Append('\\');
                sb.Append(c);
            }
            i++;
        }
        while (result.Count < count) result.Add(string.Empty);
        return result;
    }

    private string KeyName(byte kc) => catalog.ToCode(kc);

    private void EncodeOne(string text, List<byte> bytes)
    {
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '\\' && i + 1 < text.Length) { AddChar(text[i + 1], bytes); i += 2; continue; }
            if (c == '}') throw new FormatException(L.T("'}' sin '{' de apertura (usa \\} para escribirlo).", "'}' without an opening '{' (use \\} to type it)."));
            if (c != '{') { AddChar(c, bytes); i++; continue; }

            int end = text.IndexOf('}', i);
            if (end < 0) throw new FormatException(L.T("Falta '}' de cierre.", "Missing closing '}'."));
            var expr = text[(i + 1)..end].Replace(" ", "");
            i = end + 1;
            if (expr.Length == 0) throw new FormatException(L.T("Expresión vacía '{}'.", "Empty expression '{}'."));

            if (expr.TrimStart('+', '-').StartsWith(MacroMouse.Prefix))
                throw new FormatException(L.T("Las macros del H83 no pueden usar el ratón: los bloques «Ratón» solo funcionan en el AK992.",
                    "H83 macros cannot use the mouse: \"Mouse\" blocks only work on the AK992."));

            if (int.TryParse(expr, out var ms))
            {
                if (ms < 0) throw new FormatException(L.T("El retardo debe ser positivo.", "The delay must be positive."));
                bytes.Add(Prefix); bytes.Add(Delay);
                bytes.AddRange(Encoding.ASCII.GetBytes(ms.ToString()));
                bytes.Add(DelayEnd);
            }
            else if (expr[0] is '+' or '-')
            {
                bytes.Add(Prefix); bytes.Add(expr[0] == '+' ? Down : Up); bytes.Add(Basic(expr[1..]));
            }
            else
            {
                var keys = expr.Split(',').Select(Basic).ToList();
                if (keys.Count == 1) { bytes.Add(Prefix); bytes.Add(Tap); bytes.Add(keys[0]); }
                else
                {
                    foreach (var k in keys) { bytes.Add(Prefix); bytes.Add(Down); bytes.Add(k); }
                    for (int k = keys.Count - 1; k >= 0; k--) { bytes.Add(Prefix); bytes.Add(Up); bytes.Add(keys[k]); }
                }
            }
        }
    }

    private byte Basic(string name)
    {
        if (!catalog.TryParse(name, out var v)) throw new FormatException(L.T($"Tecla desconocida '{name}'.", $"Unknown key '{name}'."));
        if (v > 0xFF) throw new FormatException(L.T($"'{name}' no es una tecla básica; las macros solo admiten teclas básicas.", $"'{name}' is not a basic key; macros only support basic keys."));
        return (byte)v;
    }

    private static void AddChar(char c, List<byte> bytes)
    {
        if (c is < (char)0x20 or > (char)0x7E && c is not '\n' and not '\t')
            throw new FormatException(L.T($"El carácter '{c}' no es ASCII imprimible; usa {{KC_...}}.", $"The character '{c}' is not printable ASCII; use {{KC_...}}."));
        bytes.Add((byte)c);
    }
}
