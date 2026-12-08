using H83Studio.Core.Lighting;

namespace H83Studio.Core.Undo;

/// <summary>
/// What must be written to go from the keyboard's current state to a snapshot. Undo writes only the differences, so
/// undoing one key change sends one key write, not the whole keymap.
/// </summary>
public static class UndoDiff
{
    /// <summary>Indices (i, j, k) where the two arrays differ. Both must have the same shape.</summary>
    public static List<(int I, int J, int K)> Cells<T>(T[,,] current, T[,,] target)
    {
        CheckShape(current, target);
        var cmp = EqualityComparer<T>.Default;
        var cells = new List<(int, int, int)>();
        for (int i = 0; i < current.GetLength(0); i++)
            for (int j = 0; j < current.GetLength(1); j++)
                for (int k = 0; k < current.GetLength(2); k++)
                    if (!cmp.Equals(current[i, j, k], target[i, j, k])) cells.Add((i, j, k));
        return cells;
    }

    /// <summary>True when both arrays have the same shape and contents.</summary>
    public static bool Same<T>(T[,,] a, T[,,] b)
    {
        for (int d = 0; d < 3; d++)
            if (a.GetLength(d) != b.GetLength(d)) return false;
        return Cells(a, b).Count == 0;
    }

    /// <summary>
    /// The LEDs to repaint to reach <paramref name="target"/>, grouped by their target colour (one write per colour),
    /// in order of the first LED of each group. LEDs beyond the shorter array are ignored.
    /// </summary>
    public static List<(Hsv Color, List<int> Leds)> ColorGroups(IReadOnlyList<Hsv> current, IReadOnlyList<Hsv> target)
    {
        var groups = new List<(Hsv Color, List<int> Leds)>();
        var index = new Dictionary<Hsv, int>();
        int n = Math.Min(current.Count, target.Count);
        for (int led = 0; led < n; led++)
        {
            if (current[led] == target[led]) continue;
            if (!index.TryGetValue(target[led], out var g))
            {
                g = groups.Count;
                index[target[led]] = g;
                groups.Add((target[led], []));
            }
            groups[g].Leds.Add(led);
        }
        return groups;
    }

    /// <summary>Ordinal equality of two text lists (saved macro sets).</summary>
    public static bool SameTexts(IReadOnlyList<string> a, IReadOnlyList<string> b) =>
        a.Count == b.Count && a.Zip(b).All(p => string.Equals(p.First, p.Second, StringComparison.Ordinal));

    private static void CheckShape<T>(T[,,] a, T[,,] b)
    {
        for (int d = 0; d < 3; d++)
            if (a.GetLength(d) != b.GetLength(d)) throw new ArgumentException(L.T("Las tablas tienen formas distintas.", "The arrays have different shapes."));
    }
}
