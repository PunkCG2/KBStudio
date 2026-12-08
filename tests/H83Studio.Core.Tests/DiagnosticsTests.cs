using H83Studio.Core.Ajazz;
using H83Studio.Core.Diagnostics;
using H83Studio.Core.Hid;
using H83Studio.Core.Lighting;

namespace H83Studio.Core.Tests;

public sealed class RotatingLogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kbstudio-log-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public void RotatesWhenFullAndKeepsOnlyTheNewestFiles()
    {
        var log = new RotatingLog(_dir, "t", maxBytes: 100, keepFiles: 3);
        for (int i = 0; i < 20; i++) log.Append($"line {i:00} " + new string('x', 30)); // 39 bytes each: 2 lines per file

        Assert.Equal(3, log.Files().Count);
        Assert.False(File.Exists(Path.Combine(_dir, "t.3.log")));
        foreach (var f in log.Files()) Assert.True(new FileInfo(f).Length <= 100);
        // The current file holds the newest lines; the oldest kept file holds the lines just before.
        Assert.StartsWith("line 18", File.ReadAllLines(log.CurrentPath)[0]);
        Assert.StartsWith("line 14", File.ReadAllLines(log.PathOf(2))[0]);
    }

    [Fact]
    public void TailReadsAcrossFilesInOrder()
    {
        var log = new RotatingLog(_dir, "t", maxBytes: 100, keepFiles: 5);
        for (int i = 0; i < 9; i++) log.Append($"line {i} " + new string('x', 30));

        var tail = log.Tail(5);
        Assert.Equal(Enumerable.Range(4, 5).Select(i => $"line {i} "), tail.Select(l => l[..7]));
        Assert.Equal(9, log.Tail(100).Count);
    }

    [Fact]
    public void ALineLongerThanTheLimitStillGetsWritten()
    {
        var log = new RotatingLog(_dir, "t", maxBytes: 10, keepFiles: 2);
        log.Append(new string('a', 50));
        log.Append(new string('b', 50));
        Assert.Equal(new string('b', 50), File.ReadAllText(log.CurrentPath).TrimEnd());
        Assert.Equal(new string('a', 50), File.ReadAllText(log.PathOf(1)).TrimEnd());
    }

    [Fact]
    public void TextTailSkipsThePartialFirstLine()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "e.log");
        File.WriteAllText(path, string.Concat(Enumerable.Range(0, 100).Select(i => $"row {i:000}\n")));
        var last = TextTail.ReadLastLines(path, 1000, maxBytes: 25);
        Assert.Equal(["row 097", "row 098", "row 099"], last);
        Assert.Equal(["b", "c"], TextTail.LastLines("a\r\nb\r\nc\r\n", 2));
    }
}

public class TraceFormatTests
{
    private static readonly DateTime T = new(2026, 12, 8, 14, 3, 22, 123);

    [Fact]
    public void TransactionLineHasTheSummaryFields()
    {
        var line = new TraceEntry(T, "H83", TraceKind.Transaction, "GetProtocolVersion", 1, TraceResult.Ok, 2.4, 1).Format();
        Assert.StartsWith("2026-12-08 14:03:22.123  H83", line);
        Assert.Contains("GetProtocolVersion", line);
        Assert.Contains("len 1 ", line);
        Assert.Contains(" ok ", line);
        Assert.Contains("2 ms", line);
        Assert.Contains("retries 1", line);
        Assert.DoesNotContain(TraceEntry.DetailedMark, line);
    }

    [Fact]
    public void ErrorAndUnhandledAreVisible()
    {
        Assert.Contains("ERROR", new TraceEntry(T, "AK992", TraceKind.Transaction, "Info @0x0000", 34, TraceResult.Error, 1000, 0, "TimeoutException: x").Format());
        Assert.Contains("unhandled", new TraceEntry(T, "H83", TraceKind.Transaction, "0x55", 1, TraceResult.Unhandled).Format());
        Assert.DoesNotContain("retries", new TraceEntry(T, "H83", TraceKind.Transaction, "x").Format());
    }

    [Fact]
    public void DetailedBytesAreMarked()
    {
        var line = new TraceEntry(T, "H83", TraceKind.Transaction, "x", 1, Bytes: "→ 01").Format();
        Assert.Contains(TraceEntry.DetailedMark + " → 01", line);
    }

    [Theory]
    [InlineData(new byte[] { 0x01 }, "GetProtocolVersion", false)]
    [InlineData(new byte[] { 0x02, 0x03, 0x00 }, "GetKeyboardValue/SwitchMatrixState", true)]
    [InlineData(new byte[] { 0x02, 0x01 }, "GetKeyboardValue/Uptime", false)]
    [InlineData(new byte[] { 0x08, 0x00, 0x08 }, "CustomGetValue ch0/0x08", true)]
    [InlineData(new byte[] { 0x07, 0x00, 0x08 }, "CustomSetValue ch0/0x08", false)]
    [InlineData(new byte[] { 0x08, 0x03, 0x01 }, "CustomGetValue ch3/0x01", false)]
    [InlineData(new byte[] { 0x09, 0x03 }, "CustomSave ch3", false)]
    [InlineData(new byte[] { 0x0F, 0x00, 0x1C, 0x1C }, "MacroSetBuffer", false)]
    [InlineData(new byte[] { 0x55 }, "0x55", false)]
    public void ViaCommandNames(byte[] payload, string name, bool poll) => Assert.Equal((name, poll), HidTrace.DescribeVia(payload));

    [Fact]
    public void Ak992CommandNames()
    {
        Assert.Equal("ReadLighting", Ak992Protocol.CommandName(Ak992Protocol.CmdReadLighting));
        Assert.Equal("0x0D", Ak992Protocol.CommandName(0x0D));
    }
}

/// <summary>HidTrace is static: these tests share it, so they run one at a time.</summary>
[Collection(nameof(HidTraceCollection))]
public class PrivacyTests
{
    [Fact]
    public void HexCutsTrailingZeros()
    {
        Assert.Equal("01 00 0C …+2×00", PrivacyFilter.Hex([1, 0, 0x0C, 0, 0]));
        Assert.Equal("…+3×00", PrivacyFilter.Hex([0, 0, 0]));
        Assert.Equal("FF", PrivacyFilter.Hex([0xFF]));
    }

    [Theory]
    [InlineData("Unknown key 'secret'.", "Unknown key '…'.")]
    [InlineData("Tecla desconocida «hola mundo».", "Tecla desconocida «…».")]
    [InlineData("The AK992 cannot type \"ñ\" in a macro", "The AK992 cannot type \"…\" in a macro")]
    [InlineData("It doesn't handle it", "It doesn't handle it")]
    [InlineData("Missing closing '}'.", "Missing closing '…'.")]
    [InlineData("no quotes", "no quotes")]
    [InlineData("unclosed «abc", "unclosed «abc")]
    public void RedactsQuotedText(string input, string expected) => Assert.Equal(expected, PrivacyFilter.RedactQuoted(input));

    [Fact]
    public void TransactionsCarryNoBytesUnlessDetailed()
    {
        // Other test classes may drive an Ak992Device meanwhile: keep only this test's entries.
        var seen = new List<TraceEntry>();
        void Handler(TraceEntry e) { if (e.Keyboard != "AK992") lock (seen) seen.Add(e); }
        HidTrace.Entry += Handler;
        try
        {
            long t = System.Diagnostics.Stopwatch.GetTimestamp();
            byte[] reply = [0x02, 0x03, 0x00, 0x00, 0x10]; // key matrix state: private
            HidTrace.Detailed = false;
            HidTrace.Via("H83", [0x02, 0x03, 0x00], reply, 0, t, null);
            HidTrace.Exception(new FormatException("Macro M0: Unknown key 'mypassword'."));
            HidTrace.Detailed = true;
            HidTrace.Via("H83", [0x02, 0x03, 0x00], reply, 0, t, null);
        }
        finally
        {
            HidTrace.Detailed = false;
            HidTrace.Entry -= Handler;
        }

        Assert.Equal(3, seen.Count);
        Assert.Null(seen[0].Bytes);
        Assert.True(seen[0].IsPoll);
        Assert.DoesNotContain("←", seen[0].Format());
        Assert.DoesNotContain("mypassword", seen[1].Format());
        Assert.Contains("FormatException", seen[1].Format());
        Assert.Equal("→ 02 03 …+1×00  ← 02 03 00 00 10", seen[2].Bytes);
        Assert.Contains(TraceEntry.DetailedMark, seen[2].Format());
    }

    [Fact]
    public void AFailingSubscriberDoesNotBreakTheCaller()
    {
        void Bad(TraceEntry e) => throw new InvalidOperationException();
        HidTrace.Entry += Bad;
        try { HidTrace.Event("H83", TraceKind.Connect, "x"); }
        finally { HidTrace.Entry -= Bad; }
    }

    [Fact]
    public void UnhandledReplyIsReported()
    {
        TraceEntry? got = null;
        void Handler(TraceEntry e) { if (e.Keyboard == "H83") got = e; }
        HidTrace.Entry += Handler;
        try { HidTrace.Via("H83", [0x55], [0xFF, 0, 0], 2, System.Diagnostics.Stopwatch.GetTimestamp(), null); }
        finally { HidTrace.Entry -= Handler; }
        Assert.Equal(TraceResult.Unhandled, got!.Result);
        Assert.Equal(2, got.Retries);
    }
}

[CollectionDefinition(nameof(HidTraceCollection), DisableParallelization = true)]
public class HidTraceCollection;

public sealed class TraceLogWriterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kbstudio-writer-tests-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTime T = new(2026, 12, 8, 10, 0, 0);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private static TraceEntry Poll(DateTime t, TraceResult r = TraceResult.Ok) =>
        new(t, "H83", TraceKind.Transaction, "GetKeyboardValue/SwitchMatrixState", 3, r, 2, IsPoll: true);

    [Fact]
    public void PollsAreSummarisedButFailuresAndOtherLinesAreWritten()
    {
        var log = new RotatingLog(_dir);
        var writer = new TraceLogWriter(log, TimeSpan.FromSeconds(10));
        writer.Write(new TraceEntry(T, "H83", TraceKind.Connect, "connected"));
        for (int i = 0; i < 100; i++) writer.Write(Poll(T.AddMilliseconds(40 * i)));
        writer.Write(Poll(T.AddSeconds(5), TraceResult.Error));
        Assert.Equal(2, log.Tail(100).Count); // the connect line and the failed poll

        writer.Write(Poll(T.AddSeconds(11))); // the window is over: summary
        var lines = log.Tail(100);
        Assert.Equal(3, lines.Count);
        Assert.Contains("101× ok", lines[2]);

        writer.Write(Poll(T.AddSeconds(12)));
        writer.Dispose(); // flushes the pending count
        Assert.Contains("1× ok", log.Tail(1)[0]);
    }
}

public class KeyboardLockTests
{
    [Fact]
    public void NamesAreKeyedByVidPid()
    {
        Assert.Equal(@"Local\KBStudio.Device.FFFE-001B", KeyboardLock.NameFor(SupportedKeyboard.H83Pro));
        Assert.Equal(@"Local\KBStudio.Device.320F-50C2", KeyboardLock.NameFor(SupportedKeyboard.Ak992));
    }

    [Fact]
    public void ASecondHolderIsRefusedUntilTheFirstReleases()
    {
        // A unique name: never the real keyboard locks (a running KBStudio may hold them).
        var name = @"Local\KBStudio.Test." + Guid.NewGuid().ToString("N");
        var other = @"Local\KBStudio.Test." + Guid.NewGuid().ToString("N");
        using var first = KeyboardLock.TryTake(name);
        Assert.NotNull(first);

        // Another thread stands for another instance (a mutex is per thread).
        KeyboardLock? Elsewhere(string n)
        {
            KeyboardLock? got = null;
            var t = new Thread(() => { got = KeyboardLock.TryTake(n); got?.Dispose(); });
            t.Start();
            t.Join();
            return got;
        }
        Assert.Null(Elsewhere(name));
        Assert.NotNull(Elsewhere(other)); // the other keyboard stays free

        first!.Dispose();
        Assert.NotNull(Elsewhere(name));
    }

    [Fact]
    public void AnAbandonedLockCanBeTaken()
    {
        var name = @"Local\KBStudio.Test." + Guid.NewGuid().ToString("N");
        var t = new Thread(() => KeyboardLock.TryTake(name)); // taken and never released: the thread ends holding it
        t.Start();
        t.Join();
        using var taken = KeyboardLock.TryTake(name);
        Assert.NotNull(taken);
    }
}

public class DiagnosticsReportTests
{
    [Fact]
    public void ReportHasSectionsAndDeviceFacts()
    {
        var text = new DiagnosticsReport(new DateTime(2026, 12, 8))
            .Section("H83", DiagnosticsReport.H83Lines(SupportedKeyboard.H83Pro, 12, 8, new PerKeyInfo(3, 83, true, 'F', 1024, 0x03)))
            .Section("AK992", DiagnosticsReport.Ak992Lines([0, 0, 0, 0, 0, 99, 8], "cache"))
            .Section("Empty", [])
            .ToString();
        Assert.Contains("== H83 ==", text);
        Assert.Contains("FFFE:001B", text);
        Assert.Contains("0x03", text);
        Assert.Contains("1024", text);
        Assert.Contains("'F'", text);
        Assert.Contains("320F:50C2", text);
        Assert.Contains("00000000006308", text);
        Assert.Contains("99", text);
        Assert.Contains("1024", text); // 8 × 128 macro bytes
        Assert.Contains(L.T("(nada)", "(nothing)"), text);
    }

    [Fact]
    public void H83WithoutAddOnAndAk992WithoutInfo()
    {
        Assert.Contains("INFO", string.Join("\n", DiagnosticsReport.H83Lines(SupportedKeyboard.H83Pro, 12, 8, null)));
        Assert.Equal(3, DiagnosticsReport.Ak992Lines(null, "x").Count());
    }
}
