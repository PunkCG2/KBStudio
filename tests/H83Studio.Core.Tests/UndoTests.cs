using H83Studio.Core.Lighting;
using H83Studio.Core.Undo;

namespace H83Studio.Core.Tests;

/// <summary>Undo/redo history (labels, coalescing, capacity) and the diffs undo writes.</summary>
public class UndoTests
{
    private static readonly DateTime T0 = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

    // ───────────── UndoStack ─────────────

    [Fact]
    public void Undo_and_redo_walk_the_history_only_when_completed()
    {
        var s = new UndoStack<int>();
        Assert.False(s.CanUndo);
        s.Record("a", 0, 1, now: T0);
        s.Record("b", 1, 2, now: T0.AddSeconds(5));
        Assert.Equal("b", s.NextUndo!.Label);
        Assert.Equal(1, s.NextUndo.Before);

        // Peeking alone changes nothing (a failed write leaves the history as it was).
        _ = s.NextUndo;
        Assert.Equal(2, s.UndoCount);

        s.CompleteUndo();
        Assert.Equal("a", s.NextUndo!.Label);
        Assert.Equal("b", s.NextRedo!.Label);
        Assert.Equal(2, s.NextRedo.After);

        s.CompleteRedo();
        Assert.Equal("b", s.NextUndo!.Label);
        Assert.False(s.CanRedo);
    }

    [Fact]
    public void A_new_record_clears_redo()
    {
        var s = new UndoStack<int>();
        s.Record("a", 0, 1, now: T0);
        s.CompleteUndo();
        Assert.True(s.CanRedo);
        s.Record("c", 0, 5, now: T0.AddSeconds(1));
        Assert.False(s.CanRedo);
        Assert.Equal("c", s.NextUndo!.Label);
    }

    [Fact]
    public void No_op_changes_are_not_recorded()
    {
        var s = new UndoStack<int>();
        Assert.False(s.Record("same", 3, 3));
        Assert.False(s.CanUndo);
    }

    [Fact]
    public void Same_key_edits_within_the_window_merge_into_one_step()
    {
        var s = new UndoStack<int>(mergeWindow: TimeSpan.FromSeconds(2));
        s.Record("color 1", 0, 10, "group0", T0);
        s.Record("color 2", 10, 20, "group0", T0.AddSeconds(1.5));
        s.Record("color 3", 20, 30, "group0", T0.AddSeconds(3)); // sliding window: 1.5 s after the last merge
        Assert.Equal(1, s.UndoCount);
        var step = s.NextUndo!;
        Assert.Equal(0, step.Before);
        Assert.Equal(30, step.After);
        Assert.Equal("color 3", step.Label);
    }

    [Fact]
    public void Edits_do_not_merge_across_keys_time_or_an_undo()
    {
        var s = new UndoStack<int>(mergeWindow: TimeSpan.FromSeconds(2));
        s.Record("a", 0, 1, "k", T0);
        s.Record("b", 1, 2, "other", T0.AddSeconds(0.5));
        Assert.Equal(2, s.UndoCount);
        s.Record("c", 2, 3, "other", T0.AddSeconds(5)); // too late
        Assert.Equal(3, s.UndoCount);
        s.Record("d", 3, 4, null, T0.AddSeconds(5.1)); // no key: never merges
        s.Record("e", 4, 5, null, T0.AddSeconds(5.2));
        Assert.Equal(5, s.UndoCount);

        s.Record("f", 5, 6, "k", T0.AddSeconds(6));
        s.CompleteUndo();
        s.CompleteRedo();
        s.Record("g", 6, 7, "k", T0.AddSeconds(6.5)); // after undo/redo the next edit is a new step
        Assert.Equal(7, s.UndoCount);
    }

    [Fact]
    public void Seal_starts_a_new_step()
    {
        var s = new UndoStack<int>();
        s.Record("a", 0, 1, "k", T0);
        s.Seal();
        s.Record("b", 1, 2, "k", T0.AddSeconds(0.1));
        Assert.Equal(2, s.UndoCount);
    }

    [Fact]
    public void A_merge_that_returns_to_the_start_drops_the_step()
    {
        var s = new UndoStack<int>();
        s.Record("a", 0, 1, "k", T0);
        Assert.False(s.Record("b", 1, 0, "k", T0.AddSeconds(1)));
        Assert.False(s.CanUndo);
    }

    [Fact]
    public void Capacity_drops_the_oldest_steps()
    {
        var s = new UndoStack<int>(capacity: 3);
        for (int i = 0; i < 5; i++) s.Record($"s{i}", i, i + 1, now: T0.AddSeconds(i));
        Assert.Equal(3, s.UndoCount);
        s.CompleteUndo(); s.CompleteUndo(); s.CompleteUndo();
        Assert.False(s.CanUndo);
        Assert.Equal("s2", s.NextRedo!.Label);
    }

    [Fact]
    public void Clear_empties_both_histories_and_reports_it()
    {
        var s = new UndoStack<int>();
        int changes = 0;
        s.Changed += () => changes++;
        s.Record("a", 0, 1);
        s.Record("b", 1, 2);
        s.CompleteUndo();
        s.Clear();
        Assert.False(s.CanUndo);
        Assert.False(s.CanRedo);
        Assert.Equal(4, changes);
        Assert.Throws<InvalidOperationException>(() => s.CompleteUndo());
        Assert.Throws<InvalidOperationException>(() => s.CompleteRedo());
    }

    [Fact]
    public void A_custom_comparer_decides_what_counts_as_no_change()
    {
        var s = new UndoStack<int[]>(comparer: new ArrayComparer());
        Assert.False(s.Record("same", [1, 2], [1, 2]));
        Assert.True(s.Record("diff", [1, 2], [1, 3]));
    }

    private sealed class ArrayComparer : IEqualityComparer<int[]>
    {
        public bool Equals(int[]? x, int[]? y) => x!.SequenceEqual(y!);
        public int GetHashCode(int[] obj) => obj.Length;
    }

    // ───────────── Diffs ─────────────

    [Fact]
    public void Cells_lists_only_the_changed_positions()
    {
        var a = new ushort[2, 2, 3];
        var b = (ushort[,,])a.Clone();
        b[1, 0, 2] = 0x1D;
        b[0, 1, 1] = 0x04;
        Assert.Equal([(0, 1, 1), (1, 0, 2)], UndoDiff.Cells(a, b));
        Assert.False(UndoDiff.Same(a, b));
        Assert.True(UndoDiff.Same(a, (ushort[,,])a.Clone()));
        Assert.False(UndoDiff.Same(a, new ushort[2, 2, 2]));
        Assert.Throws<ArgumentException>(() => UndoDiff.Cells(a, new ushort[2, 2, 2]));
    }

    [Fact]
    public void ColorGroups_writes_each_target_colour_once()
    {
        var red = new Hsv(0, 255, 255);
        var blue = new Hsv(170, 255, 255);
        var off = new Hsv(0, 0, 0);
        Hsv[] now = [red, red, red, off, off];
        Hsv[] target = [blue, red, off, blue, off];
        var groups = UndoDiff.ColorGroups(now, target);
        Assert.Equal(2, groups.Count);
        Assert.Equal(blue, groups[0].Color);
        Assert.Equal([0, 3], groups[0].Leds);
        Assert.Equal(off, groups[1].Color);
        Assert.Equal([2], groups[1].Leds);
        Assert.Empty(UndoDiff.ColorGroups(now, now));
    }

    [Fact]
    public void SameTexts_is_ordinal_and_length_aware()
    {
        Assert.True(UndoDiff.SameTexts(["a", "b"], ["a", "b"]));
        Assert.False(UndoDiff.SameTexts(["a", "b"], ["a", "B"]));
        Assert.False(UndoDiff.SameTexts(["a"], ["a", ""]));
    }
}
