using System.Globalization;
using System.Text;

namespace H83Studio.Core.Diagnostics;

public enum TraceKind { Transaction, Connect, Disconnect, Flash, Error, Info }

public enum TraceResult { Ok, Error, Unhandled }

/// <summary>
/// One line of the diagnostics log and of the live trace: a device transaction (summary only) or an event
/// (connect, disconnect, flash, exception). <see cref="Bytes"/> is only filled when the detailed log is on.
/// </summary>
public sealed record TraceEntry(
    DateTime Time, string Keyboard, TraceKind Kind, string Command, int PayloadLength = 0,
    TraceResult Result = TraceResult.Ok, double DurationMs = 0, int Retries = 0, string? Detail = null,
    string? Bytes = null, bool IsPoll = false)
{
    /// <summary>
    /// The line as written to the log, e.g.
    /// <c>2026-12-08 14:03:22.123  H83    tx       GetProtocolVersion  len 1  ok  2 ms</c>.
    /// </summary>
    public string Format()
    {
        var sb = new StringBuilder();
        sb.Append(Time.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)).Append("  ");
        sb.Append(Keyboard.PadRight(6)).Append(' ');
        sb.Append(KindTag(Kind).PadRight(9));
        if (Kind == TraceKind.Transaction)
        {
            sb.Append(Command.PadRight(28)).Append(' ');
            sb.Append(CultureInfo.InvariantCulture, $"len {PayloadLength,-3} ");
            sb.Append(ResultTag(Result).PadRight(9));
            sb.Append(CultureInfo.InvariantCulture, $"{DurationMs,5:0} ms");
            if (Retries > 0) sb.Append(CultureInfo.InvariantCulture, $"  retries {Retries}");
            if (Detail is not null) sb.Append("  ").Append(Detail);
        }
        else
        {
            sb.Append(Command);
            if (Detail is not null) sb.Append("  ").Append(Detail);
        }
        if (Bytes is not null) sb.Append("  ").Append(DetailedMark).Append(' ').Append(Bytes);
        return sb.ToString();
    }

    /// <summary>Marks the payload bytes written only when the detailed log is on, so they are easy to spot (and remove).</summary>
    public static string DetailedMark => L.T("[DETALLADO]", "[DETAILED]");

    public static string KindTag(TraceKind kind) => kind switch
    {
        TraceKind.Transaction => "tx",
        TraceKind.Connect => "connect",
        TraceKind.Disconnect => "disconn",
        TraceKind.Flash => "flash",
        TraceKind.Error => "ERROR",
        _ => "info",
    };

    public static string ResultTag(TraceResult result) => result switch
    {
        TraceResult.Ok => "ok",
        TraceResult.Unhandled => "unhandled",
        _ => "ERROR",
    };
}
