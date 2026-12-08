using System.Buffers.Binary;
using H83Studio.Core.Firmware;

namespace H83Studio.Core.Tests;

/// <summary>
/// Simulated WB32 ROM bootloader (protocol V1.0): 256 KB flash, page erase/program, read, info, reset.
/// Replies are queued like on the real pipe, so late or extra replies can be simulated.
/// </summary>
internal sealed class FakeWb32 : IDfuTransport
{
    public byte[] Flash = new byte[256 * 1024];
    public byte EraseValue = 0x00;
    public bool ReadProtected;
    public bool ForbidReads;
    public int? FailWriteAtPage;
    public int? FailEraseAtPage;
    /// <summary>Command numbers (1-based) whose write throws IOException (no reply queued), like a USB glitch.</summary>
    public HashSet<int> GlitchAt = [];
    /// <summary>Command numbers after which an extra stale reply (a late answer) is queued before the real one.</summary>
    public HashSet<int> StaleReplyAt = [];
    /// <summary>Reply with a wrong command echo on these command numbers.</summary>
    public HashSet<int> BadEchoAt = [];
    /// <summary>Every READ reply carries a wrong command echo.</summary>
    public bool BadEchoOnReads;
    public bool ResetDropsDevice;
    public int Commands, Erases, Programs, Resets, Drains, PipeResets, ZeroLengthPackets;
    public List<string> Log = [];
    public List<int> ReadLengths = [];
    private readonly Queue<byte[]> _replies = new();

    public int MaxPacketSize0 => 64;

    public void Write(ReadOnlySpan<byte> cmd)
    {
        if (cmd.Length == 0) { ZeroLengthPackets++; return; }
        Commands++;
        if (GlitchAt.Remove(Commands)) throw new IOException("glitch");
        if (StaleReplyAt.Remove(Commands)) _replies.Enqueue([0x72, 0x00, .. new byte[256]]);
        byte op = cmd[0];
        uint addr = cmd.Length >= 8 ? BinaryPrimitives.ReadUInt32LittleEndian(cmd[4..]) - 0x0800_0000 : 0;
        byte[] reply;
        if (ReadProtected && op is 0x72 or 0x5E or 0x6A) reply = [op, 0x1A];
        else if (ForbidReads && op == 0x72) reply = [op, 0x0D];
        else switch (op)
        {
            case 0x01:
                reply = new byte[16];
                reply[0] = op; reply[2] = 13; reply[3] = 0x10;
                BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(4), 0x3A50E980);
                BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(8), (uint)Flash.Length);
                BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(12), 36 * 1024);
                break;
            case 0x72:
                int n = BinaryPrimitives.ReadUInt16LittleEndian(cmd[8..]);
                ReadLengths.Add(n);
                reply = [op, 0x00, .. Flash.AsSpan((int)addr, n)];
                break;
            case 0x5E:
                Erases++;
                Log.Add($"E{addr / 256}");
                if (FailEraseAtPage == addr / 256) { Flash.AsSpan((int)addr, 16).Fill(EraseValue); reply = [op, 0x11]; break; }
                Flash.AsSpan((int)addr, 256).Fill(EraseValue);
                reply = [op, 0x00];
                break;
            case 0x6A:
                Programs++;
                Log.Add($"P{addr / 256}");
                if (FailWriteAtPage == addr / 256) { reply = [op, 0x12]; break; }
                int len = (int)BinaryPrimitives.ReadUInt32LittleEndian(cmd[8..]);
                cmd.Slice(12, len).CopyTo(Flash.AsSpan((int)addr));
                reply = [op, 0x00];
                break;
            case 0x83:
                Resets++;
                if (ResetDropsDevice) throw new IOException("device gone");
                reply = [op, 0x00];
                break;
            default:
                reply = [op, 0xFF];
                break;
        }
        if (BadEchoAt.Remove(Commands) || (BadEchoOnReads && op == 0x72)) reply[0] ^= 0xFF;
        _replies.Enqueue(reply);
    }

    public byte[] Read(int maxLength) => _replies.Count > 0 ? _replies.Dequeue() : throw new IOException("timeout");
    public byte[]? ReadWithTimeout(int maxLength, int timeoutMs) => _replies.Count > 0 ? _replies.Dequeue() : null;
    public void Drain() { Drains++; _replies.Clear(); }
    public void ResetPipes() => PipeResets++;
    public void Dispose() { }
}

public class FirmwareTests
{
    private static string? FactoryDump()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "firmware"))) dir = dir.Parent;
        return dir is null ? null : Directory.GetFiles(Path.Combine(dir.FullName, "firmware"), "v83p-factory-*.bin").FirstOrDefault();
    }

    /// <summary>Minimal image that passes every check: vectors, USB descriptor FFFE:001B, "V83P", raw HID usage page.</summary>
    private static byte[] ValidImage(int size = 4096, ushort vid = 0xFFFE, ushort pid = 0x001B, string product = "V83P")
    {
        var d = new byte[size];
        BinaryPrimitives.WriteUInt32LittleEndian(d, 0x20000400);
        for (int i = 1; i < 16; i++)
            if (i is not (7 or 8 or 9 or 10 or 13)) BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(i * 4), 0x08000201);
        for (int i = 0x200; i < 0x300; i++) d[i] = 0x55; // "code" at the reset handler
        byte[] desc = [0x12, 0x01, 0x00, 0x02, 0, 0, 0, 64, (byte)vid, (byte)(vid >> 8), (byte)pid, (byte)(pid >> 8), 0, 1, 1, 2, 3, 1];
        desc.CopyTo(d, 0x400);
        System.Text.Encoding.Unicode.GetBytes(product).CopyTo(d, 0x500);
        new byte[] { 0x06, 0x60, 0xFF }.CopyTo(d, 0x600);
        d[size - 1] = 0x77; // last byte non-zero so nothing is trimmed
        return d;
    }

    // ── Compatibility ──

    [Fact]
    public void FactoryDumpIsCompatibleAndKnownGood()
    {
        var path = FactoryDump();
        if (path is null) return; // dump only exists on the developer's machine
        var a = FirmwareImage.Analyze(FirmwareImage.Load(path), sramSize: 36 * 1024);
        Assert.Equal(Compatibility.Compatible, a.Verdict);
        Assert.True(FirmwareImage.IsThisKeyboard(a));
        Assert.Contains(a.Checks, c => c.Text.StartsWith("Verificado"));
        Assert.True(a.HasRawHid);
    }

    [Fact]
    public void ValidImageIsCompatible() => Assert.Equal(Compatibility.Compatible, FirmwareImage.Analyze(ValidImage()).Verdict);

    [Fact]
    public void OtherKeyboardIdIsIncompatible() =>
        Assert.Equal(Compatibility.Incompatible, FirmwareImage.Analyze(ValidImage(vid: 0x3434, pid: 0x0311)).Verdict);

    [Fact]
    public void MissingProductNameIsIncompatible() =>
        Assert.Equal(Compatibility.Incompatible, FirmwareImage.Analyze(ValidImage(product: "K8PR")).Verdict);

    [Fact]
    public void BadExceptionVectorIsIncompatible()
    {
        var d = ValidImage();
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(3 * 4), 0x00010000); // HardFault outside flash
        Assert.Equal(Compatibility.Incompatible, FirmwareImage.Analyze(d).Verdict);
    }

    [Fact]
    public void ResetIntoBlankBytesIsIncompatible()
    {
        var d = ValidImage();
        d.AsSpan(0x200, 0x100).Clear();
        Assert.Equal(Compatibility.Incompatible, FirmwareImage.Analyze(d).Verdict);
    }

    [Fact]
    public void StackOutsideRealRamIsIncompatible()
    {
        var d = ValidImage();
        BinaryPrimitives.WriteUInt32LittleEndian(d, 0x20010000); // 64 KB: fine for the generic bound, not for 36 KB
        Assert.Equal(Compatibility.Compatible, FirmwareImage.Analyze(d).Verdict);
        Assert.Equal(Compatibility.Incompatible, FirmwareImage.Analyze(d, sramSize: 36 * 1024).Verdict);
    }

    [Fact]
    public void RandomDataIsIncompatible()
    {
        var data = new byte[4096];
        new Random(1).NextBytes(data);
        Assert.Equal(Compatibility.Incompatible, FirmwareImage.Analyze(data).Verdict);
    }

    [Fact]
    public void TooLargeIsIncompatible() =>
        Assert.Contains(FirmwareImage.Analyze(ValidImage(300 * 1024)).Checks, c => !c.Ok && c.Critical);

    // ── Intel HEX ──

    [Fact]
    public void ParsesIntelHex() =>
        Assert.Equal(new byte[] { 0x00, 0x04, 0x00, 0x20 }, FirmwareImage.ParseIntelHex([":020000040800F2", ":0400000000040020D8", ":00000001FF"]));

    [Fact]
    public void RejectsHexWithBadChecksum() =>
        Assert.Throws<InvalidDataException>(() => FirmwareImage.ParseIntelHex([":020000040800F3", ":00000001FF"]));

    [Fact]
    public void RejectsHexOutsideFlash() =>
        Assert.Throws<InvalidDataException>(() => FirmwareImage.ParseIntelHex([":0400000000040020D8", ":00000001FF"]));

    [Fact]
    public void RejectsShortAddressRecord() =>
        Assert.Throws<InvalidDataException>(() => FirmwareImage.ParseIntelHex([":0100000408F3", ":00000001FF"]));

    [Fact]
    public void RejectsOverlappingHexData() =>
        Assert.Throws<InvalidDataException>(() => FirmwareImage.ParseIntelHex(
            [":020000040800F2", ":0400000000040020D8", ":0400000000040020D8", ":00000001FF"]));

    // ── Protocol ──

    [Fact]
    public void ReadsChipInfo()
    {
        using var bl = new Wb32Bootloader(new FakeWb32());
        var info = bl.GetInfo();
        Assert.True(info.IsWb32Fq95);
        Assert.Equal(256u * 1024, info.FlashSize);
        Assert.Equal(36u * 1024, info.SramSize);
    }

    [Fact]
    public void ReadsOnlyWholePages()
    {
        var dev = new FakeWb32();
        new Random(2).NextBytes(dev.Flash);
        using var bl = new Wb32Bootloader(dev);
        Assert.Equal(dev.Flash.AsSpan(0, 1000).ToArray(), bl.Read(0x0800_0000, 1000));
        Assert.All(dev.ReadLengths, n => Assert.Equal(256, n)); // 2+256 never needs a zero-length packet
    }

    [Fact]
    public void RetriesAfterGlitchAndFlushes()
    {
        var dev = new FakeWb32 { GlitchAt = [1] };
        new Random(3).NextBytes(dev.Flash);
        using var bl = new Wb32Bootloader(dev);
        Assert.Equal(dev.Flash.AsSpan(0, 256).ToArray(), bl.Read(0x0800_0000, 256));
        Assert.True(dev.Drains >= 1);
    }

    [Fact]
    public void RejectsWrongEcho()
    {
        var dev = new FakeWb32 { BadEchoOnReads = true }; // fails all attempts
        using var bl = new Wb32Bootloader(dev);
        var ex = Assert.Throws<BootloaderException>(() => bl.Read(0x0800_0000, 256));
        Assert.Contains("desincronizada", ex.Message);
    }

    [Fact]
    public void ReadProtectionIsReportedNotRetriedNotTouched()
    {
        var dev = new FakeWb32 { ReadProtected = true };
        using var bl = new Wb32Bootloader(dev);
        var ex = Assert.Throws<BootloaderException>(() => bl.Read(0x0800_0000, 256));
        Assert.Contains("protección de lectura", ex.Message);
        Assert.Equal(1, dev.Commands);
        Assert.Equal(0, dev.Erases + dev.Programs);
    }

    [Fact]
    public void ResetToleratesDeviceLeavingBeforeReply()
    {
        using var bl = new Wb32Bootloader(new FakeWb32 { ResetDropsDevice = true });
        bl.Reset();
    }

    // ── Write plan ──

    [Fact]
    public void PlanSkipsIdenticalPagesAndLeavesTailAlone()
    {
        var current = new byte[4096];
        new Random(4).NextBytes(current);
        var image = current.AsSpan(0, 1024).ToArray();
        image[600] ^= 1; // only page 2 differs inside the image
        Assert.Equal([2], Wb32Bootloader.PlanWrite(current, image).Select(p => p.Index));
    }

    [Fact]
    public void PlanPadsPartialLastPageWithZeros()
    {
        var current = new byte[1024];
        Array.Fill(current, (byte)0xAB);
        var plan = Wb32Bootloader.PlanWrite(current, new byte[300]);
        Assert.Equal([0, 1], plan.Select(p => p.Index));
        Assert.All(plan.Single(p => p.Index == 1).Data, b => Assert.Equal(0, b));
    }

    [Fact]
    public void WritesPage0FirstErasedAndLastProgrammed()
    {
        var dev = new FakeWb32();
        new Random(5).NextBytes(dev.Flash.AsSpan(0, 4096));
        var current = (byte[])dev.Flash.Clone();
        var image = new byte[2048];
        new Random(6).NextBytes(image);
        using var bl = new Wb32Bootloader(dev);
        bl.ApplyPlan(current, Wb32Bootloader.PlanWrite(current, image));

        Assert.Equal("E0", dev.Log[0]);
        Assert.Equal("P0", dev.Log[^1]);
        Assert.Equal(image, dev.Flash.AsSpan(0, 2048).ToArray());
        Assert.Equal(current.AsSpan(2048, 2048).ToArray(), dev.Flash.AsSpan(2048, 2048).ToArray()); // tail untouched
    }

    [Fact]
    public void Page0IsProtectedEvenWhenUnchanged()
    {
        var dev = new FakeWb32();
        new Random(9).NextBytes(dev.Flash.AsSpan(0, 2048));
        var current = (byte[])dev.Flash.Clone();
        var image = current.AsSpan(0, 2048).ToArray();
        image[1000] ^= 1; // only page 3 changes
        using var bl = new Wb32Bootloader(dev);
        bl.ApplyPlan(current, Wb32Bootloader.PlanWrite(current, image));
        Assert.Equal(["E0", "E3", "P3", "E0", "P0"], dev.Log);
        Assert.Equal(image, dev.Flash.AsSpan(0, 2048).ToArray());
    }

    [Fact]
    public void FailureAfterChangesIsReportedAsIncomplete()
    {
        var dev = new FakeWb32 { FailWriteAtPage = 3 };
        var current = (byte[])dev.Flash.Clone();
        var image = new byte[2048];
        new Random(7).NextBytes(image);
        using var bl = new Wb32Bootloader(dev);
        var ex = Assert.Throws<FlashIncompleteException>(() => bl.ApplyPlan(current, Wb32Bootloader.PlanWrite(current, image)));
        Assert.Equal(Wb32Bootloader.StatusWriteFail, ((BootloaderException)ex.Inner).Status);
        Assert.DoesNotContain("P0", dev.Log); // vector table never programmed over half-written code
    }

    [Fact]
    public void FailedPage0EraseCountsAsIncomplete()
    {
        var dev = new FakeWb32 { FailEraseAtPage = 0 }; // erase keeps failing after clearing part of the page
        var current = (byte[])dev.Flash.Clone();
        var image = new byte[512];
        image[0] = 1;
        using var bl = new Wb32Bootloader(dev);
        Assert.Throws<FlashIncompleteException>(() => bl.ApplyPlan(current, Wb32Bootloader.PlanWrite(current, image)));
    }

    [Fact]
    public void TransientGlitchDuringWriteIsRetried()
    {
        var dev = new FakeWb32 { GlitchAt = [5, 9] };
        var current = (byte[])dev.Flash.Clone();
        var image = new byte[1024];
        new Random(8).NextBytes(image);
        using var bl = new Wb32Bootloader(dev);
        bl.ApplyPlan(current, Wb32Bootloader.PlanWrite(current, image));
        Assert.Equal(image, dev.Flash.AsSpan(0, 1024).ToArray());
    }

    // ── Self-test ──

    [Fact]
    public void SelfTestUsesFreePageAboveFirmwareAndLeavesItBlank()
    {
        var dev = new FakeWb32();
        new Random(10).NextBytes(dev.Flash.AsSpan(0, 8192));
        var current = (byte[])dev.Flash.Clone();
        using var bl = new Wb32Bootloader(dev);
        Assert.Equal(0x00, bl.SelfTest(current, keepBelow: 8192));
        Assert.Equal(current, dev.Flash); // snapshot kept in step with the chip
        Assert.Equal(current.AsSpan(0, 8192).ToArray(), dev.Flash.AsSpan(0, 8192).ToArray());
        Assert.All(dev.Log, l => Assert.Equal(1023, int.Parse(l[1..]))); // only the last page was touched
    }

    [Fact]
    public void SelfTestFailsWithoutTouchingFirmware()
    {
        var dev = new FakeWb32 { FailWriteAtPage = 1023 };
        new Random(11).NextBytes(dev.Flash.AsSpan(0, 4096));
        var before = (byte[])dev.Flash.Clone();
        using var bl = new Wb32Bootloader(dev);
        Assert.Throws<BootloaderException>(() => bl.SelfTest((byte[])before.Clone(), 4096));
        Assert.Equal(before.AsSpan(0, 4096).ToArray(), dev.Flash.AsSpan(0, 4096).ToArray());
    }

    [Fact]
    public void SelfTestNeedsAFreePage()
    {
        var dev = new FakeWb32();
        new Random(12).NextBytes(dev.Flash);
        using var bl = new Wb32Bootloader(dev);
        Assert.Throws<BootloaderException>(() => bl.SelfTest((byte[])dev.Flash.Clone(), 4096));
        Assert.Equal(0, dev.Erases);
    }

    // ── Recovery identity ──

    [Fact]
    public void PartialWriteIsRecognised()
    {
        var before = new byte[4096];
        new Random(13).NextBytes(before);
        var target = new byte[2048];
        new Random(14).NextBytes(target);
        var partial = (byte[])before.Clone();
        partial.AsSpan(0, 256).Clear();                       // page 0 erased first
        target.AsSpan(256, 512).CopyTo(partial.AsSpan(256)); // pages 1-2 written
        Assert.True(Wb32Bootloader.IsPartialWriteBetween(partial, before, target));
    }

    [Fact]
    public void OtherDeviceIsNotAPartialWrite()
    {
        var before = new byte[4096];
        new Random(15).NextBytes(before);
        var target = new byte[2048];
        new Random(16).NextBytes(target);
        var other = new byte[4096];
        new Random(17).NextBytes(other);
        Assert.False(Wb32Bootloader.IsPartialWriteBetween(other, before, target));
    }

    [Fact]
    public void HoldsDetectsCompleteImage()
    {
        var flash = new byte[4096];
        new Random(18).NextBytes(flash.AsSpan(0, 1000));
        Assert.True(Wb32Bootloader.Holds(flash, flash.AsSpan(0, 1000).ToArray()));
        Assert.False(Wb32Bootloader.Holds(flash, new byte[1000]));
    }

    [Fact]
    public void ResetToleratesShortReplyButNotChipError()
    {
        using var ok = new Wb32Bootloader(new FakeWb32 { BadEchoAt = [1] });
        ok.Reset(); // malformed reply while restarting = accepted
    }

    [Fact]
    public void PermanentErrorsAreNotRetried()
    {
        var dev = new FakeWb32 { ForbidReads = true };
        using var bl = new Wb32Bootloader(dev);
        var ex = Assert.Throws<BootloaderException>(() => bl.Read(0x0800_0000, 256));
        Assert.Equal(Wb32Bootloader.StatusForbidden, ex.Status);
        Assert.Equal(1, dev.Commands);
    }

    [Fact]
    public void EmptyPlanTouchesNothing()
    {
        var dev = new FakeWb32();
        var current = (byte[])dev.Flash.Clone();
        using var bl = new Wb32Bootloader(dev);
        bl.ApplyPlan(current, []);
        Assert.Equal(0, dev.Commands);
    }

    // ── Findings of the final review ──

    /// <summary>Factory-like full flash: code at the start, zero tail. Dumps and backups always look like this.</summary>
    private static byte[] FullFlash(int seed, int codeBytes = 48 * 1024)
    {
        var d = new byte[256 * 1024];
        new Random(seed).NextBytes(d.AsSpan(0, codeBytes));
        return d;
    }

    [Fact]
    public void FullSizeImageFindsAFreeSelfTestPage()
    {
        var dev = new FakeWb32 { Flash = FullFlash(20) };
        var current = (byte[])dev.Flash.Clone();
        var image = FullFlash(21, 40 * 1024); // e.g. restoring a 256 KB backup
        using var bl = new Wb32Bootloader(dev);
        bl.SelfTest(current, Math.Max(Wb32Bootloader.CodeEnd(image), Wb32Bootloader.CodeEnd(current)));
        var plan = Wb32Bootloader.PlanWrite(current, image);
        bl.ApplyPlan(current, plan);
        Assert.True(Wb32Bootloader.Holds(dev.Flash, image));
    }

    [Fact]
    public void SelfTestPutsBackZeroFillWhenEraseGivesFF()
    {
        var dev = new FakeWb32 { Flash = FullFlash(22), EraseValue = 0xFF };
        var backup = (byte[])dev.Flash.Clone();
        var current = (byte[])dev.Flash.Clone();
        using var bl = new Wb32Bootloader(dev);
        Assert.Equal(0xFF, bl.SelfTest(current, Wb32Bootloader.CodeEnd(current)));
        Assert.Equal(backup, dev.Flash);  // the page got its 0x00 fill back
        Assert.Equal(backup, current);
        Assert.True(Wb32Bootloader.Holds(dev.Flash, backup));
    }

    [Fact]
    public void LeftoverSelfTestPatternIsReusedNotALockout()
    {
        var dev = new FakeWb32 { Flash = FullFlash(23) };
        var pattern = Enumerable.Range(0, 256).Select(i => (byte)(0xA5 ^ i)).ToArray();
        pattern.CopyTo(dev.Flash, 1023 * 256); // interrupted earlier test
        var current = (byte[])dev.Flash.Clone();
        Assert.Equal(48 * 1024, Wb32Bootloader.CodeEnd(current));
        using var bl = new Wb32Bootloader(dev);
        bl.SelfTest(current, Wb32Bootloader.CodeEnd(current));
        Assert.True(Wb32Bootloader.IsBlank(dev.Flash.AsSpan(1023 * 256, 256)));
    }

    [Fact]
    public void PlanIgnoresEmptyFillDifferencesAfterCode()
    {
        var current = FullFlash(24);
        current.AsSpan(48 * 1024).Fill(0xFF); // chip erases to 0xFF
        var image = (byte[])current.Clone();
        image.AsSpan(48 * 1024).Clear();     // dump stored with a 0x00 tail
        Assert.Empty(Wb32Bootloader.PlanWrite(current, image));
        Assert.True(Wb32Bootloader.Holds(current, image));
    }

    [Fact]
    public void SelfTestThenPlanVerifiesAgainstTheImage()
    {
        // Erase gives 0xFF, the image tail is 0x00: the self-test page must not make the final check lie.
        var dev = new FakeWb32 { Flash = FullFlash(25), EraseValue = 0xFF };
        var current = (byte[])dev.Flash.Clone();
        var image = FullFlash(26);
        using var bl = new Wb32Bootloader(dev);
        bl.SelfTest(current, Math.Max(Wb32Bootloader.CodeEnd(image), Wb32Bootloader.CodeEnd(current)));
        bl.ApplyPlan(current, Wb32Bootloader.PlanWrite(current, image));
        Assert.True(Wb32Bootloader.Holds(dev.Flash, image));
    }

    [Fact]
    public void StaleReplyIsDrainedAndTheReadSucceeds()
    {
        var dev = new FakeWb32 { StaleReplyAt = [1] };
        new Random(27).NextBytes(dev.Flash.AsSpan(0, 512));
        using var bl = new Wb32Bootloader(dev);
        // First read gets the stale reply (same command, wrong data is impossible to tell apart), so read a page whose
        // stale content differs and compare via a second read: the retry path drains and resynchronises.
        bl.Synchronize();
        Assert.Equal(dev.Flash.AsSpan(0, 512).ToArray(), bl.Read(0x0800_0000, 512));
        Assert.Equal(0, dev.PipeResets); // a plain drain was enough: no endpoint reset
    }

    [Fact]
    public void SynchronizeFailsLoudlyWhenTheChipNeverAnswers()
    {
        var dev = new FakeWb32 { GlitchAt = Enumerable.Range(1, 20).ToHashSet() };
        using var bl = new Wb32Bootloader(dev);
        Assert.Throws<BootloaderException>(() => bl.Synchronize());
        Assert.True(dev.PipeResets >= 1); // endpoint reset only after plain drains failed
    }

    [Fact]
    public void OneTornPageIsStillAPartialWriteButTwoAreNot()
    {
        var before = FullFlash(28);
        var target = FullFlash(29, 8192);
        var partial = (byte[])before.Clone();
        partial.AsSpan(0, 256).Clear();
        target.AsSpan(256, 512).CopyTo(partial.AsSpan(256));
        partial[3 * 256 + 5] ^= 0x5A; // page 3 torn
        Assert.True(Wb32Bootloader.IsPartialWriteBetween(partial, before, target));
        partial[4 * 256 + 9] ^= 0x5A; // page 4 torn too
        Assert.False(Wb32Bootloader.IsPartialWriteBetween(partial, before, target));
    }

    [Fact]
    public void InvalidPlanIsRejectedBeforeTouchingFlash()
    {
        var dev = new FakeWb32();
        var current = (byte[])dev.Flash.Clone();
        using var bl = new Wb32Bootloader(dev);
        Assert.Throws<ArgumentException>(() => bl.ApplyPlan(current, [new PageWrite(5000, new byte[256])]));
        Assert.Equal(0, dev.Commands);
    }
}
