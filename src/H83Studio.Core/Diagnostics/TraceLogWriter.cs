using System.Globalization;

namespace H83Studio.Core.Diagnostics;

/// <summary>
/// Writes <see cref="HidTrace"/> entries to a <see cref="RotatingLog"/>. Successful polling transactions (the key
/// tester reads the matrix every 40 ms, the layer state is read every second) would fill the log in minutes, so they
/// are counted and written as one summary line per command every <see cref="PollSummaryEvery"/>; failed polls are
/// written at once like everything else.
/// </summary>
public sealed class TraceLogWriter : IDisposable
{
    private readonly RotatingLog _log;
    private readonly Lock _lock = new();
    private readonly Dictionary<(string Keyboard, string Command), (int Count, double TotalMs, int Retries)> _polls = [];
    private DateTime _pollWindowStart = DateTime.MinValue;
    private bool _subscribed;

    public TimeSpan PollSummaryEvery { get; }

    public TraceLogWriter(RotatingLog log, TimeSpan? pollSummaryEvery = null)
    {
        _log = log;
        PollSummaryEvery = pollSummaryEvery ?? TimeSpan.FromMinutes(1);
    }

    public RotatingLog Log => _log;

    /// <summary>Starts receiving <see cref="HidTrace.Entry"/>.</summary>
    public void Subscribe()
    {
        if (_subscribed) return;
        _subscribed = true;
        HidTrace.Entry += Write;
    }

    public void Write(TraceEntry entry)
    {
        var lines = new List<string>(2);
        lock (_lock)
        {
            if (entry.IsPoll && entry.Result == TraceResult.Ok)
            {
                if (_polls.Count == 0) _pollWindowStart = entry.Time;
                var key = (entry.Keyboard, entry.Command);
                _polls.TryGetValue(key, out var acc);
                _polls[key] = (acc.Count + 1, acc.TotalMs + entry.DurationMs, acc.Retries + entry.Retries);
                if (entry.Time - _pollWindowStart >= PollSummaryEvery) TakeSummaries(entry.Time, lines);
            }
            else
            {
                // Bytes stay out of the summary line; only a detailed entry carries them.
                lines.Add(entry.Format());
                if (_polls.Count > 0 && entry.Time - _pollWindowStart >= PollSummaryEvery) TakeSummaries(entry.Time, lines);
            }
        }
        _log.AppendLines(lines);
    }

    /// <summary>Writes the pending poll counts now (on exit, or before the log is read for a diagnostics report).</summary>
    public void Flush()
    {
        var lines = new List<string>();
        lock (_lock) TakeSummaries(DateTime.Now, lines);
        _log.AppendLines(lines);
    }

    private void TakeSummaries(DateTime now, List<string> lines)
    {
        foreach (var ((keyboard, command), (count, totalMs, retries)) in _polls)
        {
            var text = string.Create(CultureInfo.InvariantCulture,
                $"poll {command}: {count}× ok, {totalMs / count:0.0} ms avg{(retries > 0 ? $", {retries} retries" : "")} ({_pollWindowStart:HH:mm:ss}–{now:HH:mm:ss})");
            lines.Add(new TraceEntry(now, keyboard, TraceKind.Info, text).Format());
        }
        _polls.Clear();
    }

    public void Dispose()
    {
        if (_subscribed) HidTrace.Entry -= Write;
        _subscribed = false;
        Flush();
    }
}
