using H83Studio.Core.Tester;

namespace H83Studio.Core.Tests;

public class KeyTestSessionTests
{
    private static KeyTestSession<int> Session(params int[] keys) => new(keys.Length == 0 ? [1, 2, 3, 4] : keys);

    [Fact]
    public void Threshold_defaults_to_30_and_is_clamped()
    {
        var s = Session();
        Assert.Equal(30, s.ChatterThresholdMs);
        s.ChatterThresholdMs = 1;
        Assert.Equal(5, s.ChatterThresholdMs);
        s.ChatterThresholdMs = 500;
        Assert.Equal(100, s.ChatterThresholdMs);
    }

    [Fact]
    public void Press_soon_after_release_is_chatter()
    {
        var s = Session();
        Assert.False(s.Press(1, 0).Chatter);
        s.Release(1, 50);
        var r = s.Press(1, 62);
        Assert.True(r.Chatter);
        Assert.Equal(12, r.GapMs);
        Assert.Equal(1, r.ChatterCount);
        Assert.Equal(1, s.ChatterCount(1));
        Assert.Equal(0, s.ChatterCount(2));
    }

    [Fact]
    public void Press_at_or_after_threshold_is_not_chatter()
    {
        var s = Session();
        s.Press(1, 0);
        s.Release(1, 50);
        var r = s.Press(1, 80);
        Assert.False(r.Chatter);
        Assert.Equal(30, r.GapMs);
        Assert.Equal(0, s.TotalChatter);
    }

    [Fact]
    public void Threshold_change_applies_to_next_press()
    {
        var s = Session();
        s.ChatterThresholdMs = 10;
        s.Press(1, 0);
        s.Release(1, 50);
        Assert.False(s.Press(1, 65).Chatter);
    }

    [Fact]
    public void Chatter_counts_accumulate_per_key()
    {
        var s = Session();
        s.Press(2, 0);
        for (int i = 1; i <= 3; i++)
        {
            s.Release(2, i * 100);
            Assert.Equal(i, s.Press(2, i * 100 + 5).ChatterCount);
        }
        Assert.Equal(3, s.ChatterCount(2));
        Assert.Equal(3, s.TotalChatter);
        Assert.Equal([2], s.ChatteringKeys);
    }

    [Fact]
    public void Without_a_release_the_gap_is_measured_from_the_previous_press()
    {
        var s = Session();
        s.Press(1, 0);
        s.ReleaseAll(); // e.g. the window lost the focus
        var r = s.Press(1, 20);
        Assert.True(r.Chatter);
        Assert.Equal(20, r.GapMs);
    }

    [Fact]
    public void First_press_has_no_gap()
    {
        var r = Session().Press(3, 1000);
        Assert.Null(r.GapMs);
        Assert.False(r.Chatter);
        Assert.Equal(1, r.NewlyTested);
    }

    [Fact]
    public void Auto_repeat_is_ignored()
    {
        var s = Session();
        s.Press(1, 0);
        var r = s.Press(1, 5);
        Assert.True(r.Ignored);
        Assert.False(r.Chatter);
        Assert.Equal(1, s.HeldCount);
    }

    [Fact]
    public void Coverage_counts_testable_keys_once()
    {
        var s = Session(1, 2, 3);
        Assert.Equal(0, s.TestedCount);
        Assert.Equal(3, s.TestableCount);
        Assert.Equal(1, s.Press(1, 0).NewlyTested);
        s.Release(1, 10);
        Assert.Equal(0, s.Press(1, 500).NewlyTested);
        s.Press(9, 600); // not testable (e.g. Fn on the AK992): pressed but not counted
        Assert.Equal(1, s.TestedCount);
        Assert.Equal([2, 3], s.Untested.Order());
        Assert.True(s.IsTested(9));
    }

    [Fact]
    public void Changing_the_testable_keys_keeps_what_was_tested()
    {
        var s = Session(1, 2);
        s.Press(1, 0);
        s.SetTestable([1, 2, 3]);
        Assert.Equal(1, s.TestedCount);
        Assert.Equal(3, s.TestableCount);
        s.SetTestable([2, 3]);
        Assert.Equal(0, s.TestedCount);
    }

    [Fact]
    public void Rollover_tracks_current_and_maximum()
    {
        var s = Session();
        s.Press(1, 0);
        s.Press(2, 1);
        s.Press(3, 2);
        Assert.Equal(3, s.HeldCount);
        s.Release(2, 10);
        Assert.Equal(2, s.HeldCount);
        s.Press(4, 11);
        s.Release(1, 20);
        s.Release(3, 20);
        s.Release(4, 20);
        Assert.Equal(0, s.HeldCount);
        Assert.Equal(3, s.MaxHeld);
    }

    [Fact]
    public void Release_of_a_key_not_held_changes_nothing()
    {
        var s = Session();
        s.Release(1, 0);
        Assert.Equal(0, s.HeldCount);
    }

    [Fact]
    public void One_input_lighting_several_keys_counts_once_for_rollover()
    {
        var s = Session();
        var r = s.Press([1, 2], 0);
        Assert.Equal(2, r.NewlyTested);
        Assert.Equal(1, s.HeldCount);
        Assert.True(s.IsHeld(1) && s.IsHeld(2));
        s.Release([1, 2], 10);
        Assert.Equal(0, s.HeldCount);
        Assert.True(s.Press([1, 2], 15).Chatter);
    }

    [Fact]
    public void Unidentified_inputs_count_for_rollover_only()
    {
        var s = Session();
        s.Press([], 0);
        s.Press(1, 1);
        Assert.Equal(2, s.HeldCount);
        Assert.Equal(1, s.TestedCount);
        s.Release([], 5);
        s.Release([], 6); // unmatched: ignored
        Assert.Equal(1, s.HeldCount);
        Assert.Equal(2, s.MaxHeld);
    }

    [Fact]
    public void Reset_clears_everything_but_the_threshold()
    {
        var s = Session();
        s.ChatterThresholdMs = 50;
        s.Press(1, 0);
        s.Release(1, 10);
        s.Press(1, 20);
        s.Press(2, 21);
        s.Reset();
        Assert.Equal(0, s.TestedCount);
        Assert.Equal(0, s.TotalChatter);
        Assert.Equal(0, s.HeldCount);
        Assert.Equal(0, s.MaxHeld);
        Assert.Equal(50, s.ChatterThresholdMs);
        Assert.Null(s.Press(1, 25).GapMs); // timing forgotten too
    }
}
