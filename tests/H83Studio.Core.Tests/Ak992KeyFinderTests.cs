using H83Studio.Core.Ajazz;
using Xunit;

namespace H83Studio.Core.Tests;

public class Ak992KeyFinderTests
{
    [Theory]
    [InlineData(0x1E, false, 0x04)] // A
    [InlineData(0x02, false, 0x1E)] // 1
    [InlineData(0x0B, false, 0x27)] // 0
    [InlineData(0x3B, false, 0x3A)] // F1
    [InlineData(0x58, false, 0x45)] // F12
    [InlineData(0x1D, false, 0xE0)] // left Ctrl
    [InlineData(0x1D, true, 0xE4)]  // right Ctrl
    [InlineData(0x1C, true, 0x58)]  // keypad Enter
    [InlineData(0x53, true, 0x4C)]  // Delete
    [InlineData(0x53, false, 0x63)] // keypad .
    [InlineData(0x48, true, 0x52)]  // Up
    [InlineData(0x37, true, 0x46)]  // Print Screen
    public void Scan_codes_map_to_hid_usages(int make, bool e0, int usage) =>
        Assert.Equal((byte)usage, Ak992KeyFinder.UsageOfScanCode((ushort)make, e0));

    [Fact]
    public void Fake_shift_around_print_screen_is_ignored() => Assert.Null(Ak992KeyFinder.UsageOfScanCode(0x2A, true));

    private static Ak992Keymap Keymap(params (int Slot, Ak992Action Action)[] set)
    {
        var km = Ak992Keymap.FromBytes(new byte[128 * 3]);
        foreach (var (slot, action) in set) km = km.With(slot, action);
        return km;
    }

    [Fact]
    public void Finds_every_key_that_sends_a_usage()
    {
        var km = Keymap((5, Ak992Action.Key(0x04)), (9, Ak992Action.Key(0x04, 0x01)), (10, Ak992Action.Key(0x05)));
        Assert.Equal([5, 9], Ak992KeyFinder.SlotsForUsage(km, Enumerable.Range(0, 128), 0x04));
    }

    [Fact]
    public void A_modifier_matches_only_keys_assigned_to_it_alone()
    {
        var km = Keymap((70, new Ak992Action(Ak992Action.TypeKey, 0x01, 0)), (9, Ak992Action.Key(0x06, 0x01)));
        Assert.Equal([70], Ak992KeyFinder.SlotsForUsage(km, Enumerable.Range(0, 128), 0xE0));
    }

    [Fact]
    public void Finds_media_keys_by_consumer_usage()
    {
        var km = Keymap((3, Ak992Action.Consumer(0x00E9)));
        Assert.Equal([3], Ak992KeyFinder.SlotsForConsumer(km, Enumerable.Range(0, 128), 0x00E9));
    }
}
