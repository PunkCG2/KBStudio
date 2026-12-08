using System.Diagnostics;
using H83Studio.Core.Ajazz;
using H83Studio.Core.Lighting;
using H83Studio.Core.Via;

namespace H83Studio.Core.Diagnostics;

/// <summary>
/// Where device transactions and app events are reported. The single choke points call it: RawHidDevice.Transact
/// (every VIA command of the H83) and Ak992Device.Transact (every AK992 command). The rotating log and the live trace
/// window subscribe to <see cref="Entry"/>. With no subscriber nothing is built, so the hooks cost nothing.
/// Privacy: entries never carry macro text, the key matrix or payload bytes unless <see cref="Detailed"/> is on.
/// </summary>
public static class HidTrace
{
    /// <summary>"Registro detallado": payload bytes are added to each transaction, marked with <see cref="TraceEntry.DetailedMark"/>.</summary>
    public static bool Detailed { get; set; }

    /// <summary>Raised on the thread that did the work (often a worker thread): subscribers must marshal to the UI themselves.</summary>
    public static event Action<TraceEntry>? Entry;

    public static bool Enabled => Entry is not null;

    /// <summary>A VIA transaction of the H83. <paramref name="reply"/> is null when it failed with <paramref name="error"/>.</summary>
    public static void Via(string keyboard, ReadOnlySpan<byte> payload, byte[]? reply, int retries, long startTimestamp, Exception? error)
    {
        if (!Enabled || payload.IsEmpty) return;
        var (name, poll) = DescribeVia(payload);
        var result = error is not null ? TraceResult.Error : reply is { Length: > 0 } && reply[0] == (byte)ViaCommand.Unhandled ? TraceResult.Unhandled : TraceResult.Ok;
        string? bytes = Detailed ? $"→ {PrivacyFilter.Hex(payload)}  ← {(reply is null ? "-" : PrivacyFilter.Hex(reply))}" : null;
        Raise(new TraceEntry(DateTime.Now, keyboard, TraceKind.Transaction, name, payload.Length, result,
            Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds, retries, ErrorDetail(error), bytes, poll));
    }

    /// <summary>An AK992 transaction. <paramref name="reply"/> is the whole report, or null when it failed.</summary>
    public static void Ak992(byte command, int offset, int length, ReadOnlySpan<byte> packet, byte[]? reply, int retries, long startTimestamp, Exception? error)
    {
        if (!Enabled) return;
        string name = $"{Ak992Protocol.CommandName(command)} @0x{offset:X4}";
        string? bytes = Detailed ? $"→ {PrivacyFilter.Hex(packet)}  ← {(reply is null ? "-" : PrivacyFilter.Hex(reply))}" : null;
        Raise(new TraceEntry(DateTime.Now, "AK992", TraceKind.Transaction, name, length, error is null ? TraceResult.Ok : TraceResult.Error,
            Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds, retries, ErrorDetail(error), bytes));
    }

    /// <summary>Connect, disconnect, flash or other event; <paramref name="text"/> is written as is (it must not hold private data).</summary>
    public static void Event(string keyboard, TraceKind kind, string text)
    {
        if (!Enabled) return;
        Raise(new TraceEntry(DateTime.Now, keyboard, kind, text));
    }

    /// <summary>An exception (type and first line of the message; quoted text is hidden unless the detailed log is on).</summary>
    public static void Exception(Exception ex, string keyboard = "app")
    {
        if (!Enabled) return;
        Raise(new TraceEntry(DateTime.Now, keyboard, TraceKind.Error, ErrorDetail(ex)!));
    }

    private static string? ErrorDetail(Exception? ex)
    {
        if (ex is null) return null;
        if (ex is AggregateException { InnerException: { } inner }) ex = inner;
        var message = ex.Message.Split('\n')[0].Trim();
        if (!Detailed) message = PrivacyFilter.RedactQuoted(message);
        if (message.Length > 300) message = message[..300] + "…";
        return $"{ex.GetType().Name}: {message}";
    }

    /// <summary>
    /// Readable name of a VIA command, with the sub-command when there is one (value id, custom channel/id). The
    /// second value is true for the commands the app polls (key tester matrix, live layer state): the log only
    /// keeps a periodic count of those, the trace window shows them all.
    /// </summary>
    public static (string Name, bool Poll) DescribeVia(ReadOnlySpan<byte> payload)
    {
        byte cmd = payload[0];
        string name = Enum.IsDefined((ViaCommand)cmd) ? ((ViaCommand)cmd).ToString() : $"0x{cmd:X2}";
        switch ((ViaCommand)cmd)
        {
            case ViaCommand.GetKeyboardValue or ViaCommand.SetKeyboardValue when payload.Length > 1:
            {
                var id = (KeyboardValueId)payload[1];
                name += "/" + (Enum.IsDefined(id) ? id.ToString() : $"0x{payload[1]:X2}");
                return (name, cmd == (byte)ViaCommand.GetKeyboardValue && id == KeyboardValueId.SwitchMatrixState);
            }
            case ViaCommand.CustomGetValue or ViaCommand.CustomSetValue when payload.Length > 2:
                return ($"{name} ch{payload[1]}/0x{payload[2]:X2}",
                    cmd == (byte)ViaCommand.CustomGetValue && payload[1] == PerKeyValue.Channel && payload[2] == PerKeyValue.State);
            case ViaCommand.CustomSave when payload.Length > 1:
                return ($"{name} ch{payload[1]}", false);
            default:
                return (name, false);
        }
    }

    private static void Raise(TraceEntry entry)
    {
        var handlers = Entry;
        if (handlers is null) return;
        // A failing subscriber (a full disk, a closed window) must never break the device I/O that reports to it.
        foreach (Action<TraceEntry> h in handlers.GetInvocationList())
        {
            try { h(entry); }
            catch (Exception) { }
        }
    }
}

/// <summary>What the diagnostics may show: payload bytes only on request, and no quoted user text in error messages.</summary>
public static class PrivacyFilter
{
    /// <summary>Hex dump with trailing zero bytes cut ("01 00 0C …+29×00"), so detailed lines stay readable.</summary>
    public static string Hex(ReadOnlySpan<byte> data)
    {
        int used = data.Length;
        while (used > 0 && data[used - 1] == 0) used--;
        var hex = Convert.ToHexString(data[..used]);
        var spaced = string.Join(' ', Enumerable.Range(0, used).Select(i => hex.Substring(i * 2, 2)));
        int zeros = data.Length - used;
        return zeros == 0 ? spaced : $"{spaced} …+{zeros}×00".TrimStart();
    }

    /// <summary>
    /// Hides text between quotes («…», "…", '…', “…”): error messages quote what the user typed (macro text, key
    /// names, file names). The quotes stay so the message keeps its shape.
    /// </summary>
    public static string RedactQuoted(string text)
    {
        var sb = new System.Text.StringBuilder(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            char open = text[i];
            char close = open switch { '«' => '»', '"' => '"', '\'' => '\'', '“' => '”', _ => '\0' };
            // An apostrophe inside a word ("doesn't") is not an opening quote.
            if (open == '\'' && i > 0 && char.IsLetterOrDigit(text[i - 1])) close = '\0';
            int end = close == '\0' ? -1 : text.IndexOf(close, i + 1);
            if (end < 0)
            {
                sb.Append(open);
                i++;
                continue;
            }
            sb.Append(open).Append('…').Append(close);
            i = end + 1;
        }
        return sb.ToString();
    }
}
