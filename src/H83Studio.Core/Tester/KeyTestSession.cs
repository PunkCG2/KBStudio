namespace H83Studio.Core.Tester;

/// <summary>What one press did, as seen by <see cref="KeyTestSession{TKey}"/>.</summary>
/// <param name="Ignored">True when the input was already held (auto-repeat): nothing was counted.</param>
/// <param name="NewlyTested">Keys pressed for the first time since the session started or was reset.</param>
/// <param name="Chatter">The press came less than the chatter threshold after the key's previous release (or press).</param>
/// <param name="GapMs">Time since the key's previous release (or press, when the release was not seen); null on its first press.</param>
/// <param name="ChatterCount">The key's chatter count after this press (the highest one when several keys were pressed).</param>
public readonly record struct KeyPressResult(bool Ignored, int NewlyTested, bool Chatter, double? GapMs, int ChatterCount);

/// <summary>
/// The counters of a key tester run: which keys were tested (coverage), chatter (a key that registers a new press very
/// soon after its previous release), and rollover (how many inputs are held now and the most held at once).
/// <para>
/// Keys are whatever the tester draws (matrix positions, keymap slots). One press can light several keys when the
/// tester cannot tell them apart (the AK992 only reports what a key sends): <see cref="Press(IReadOnlyCollection{TKey}, double)"/>
/// takes them as one input, so rollover counts it once. Timestamps are milliseconds from any fixed origin (a
/// <see cref="System.Diagnostics.Stopwatch"/>); the chatter check is only as good as they are.
/// </para>
/// </summary>
public sealed class KeyTestSession<TKey> where TKey : notnull
{
    public const int MinChatterMs = 5, MaxChatterMs = 100, DefaultChatterMs = 30;

    private readonly HashSet<TKey> _testable;
    private readonly HashSet<TKey> _tested = [];
    private readonly HashSet<TKey> _held = [];
    private readonly Dictionary<TKey, double> _lastPress = [];
    private readonly Dictionary<TKey, double> _lastRelease = [];
    private readonly Dictionary<TKey, int> _chatter = [];
    private int _anonymousHeld; // held inputs that map to no key (the tester could not identify them)
    private int _chatterMs = DefaultChatterMs;

    /// <param name="testable">The keys that count for coverage ("Probadas X de Y").</param>
    public KeyTestSession(IEnumerable<TKey> testable) => _testable = [.. testable];

    /// <summary>A new press less than this many ms after the key's previous release counts as chatter (clamped to 5-100).</summary>
    public int ChatterThresholdMs
    {
        get => _chatterMs;
        set => _chatterMs = Math.Clamp(value, MinChatterMs, MaxChatterMs);
    }

    /// <summary>Replaces the keys that count for coverage (the keymap changed). Keys already tested stay tested.</summary>
    public void SetTestable(IEnumerable<TKey> testable)
    {
        _testable.Clear();
        _testable.UnionWith(testable);
    }

    public bool IsTestable(TKey key) => _testable.Contains(key);
    public bool IsTested(TKey key) => _tested.Contains(key);
    public bool IsHeld(TKey key) => _held.Contains(key);

    /// <summary>Testable keys pressed at least once.</summary>
    public int TestedCount => _tested.Count(_testable.Contains);
    public int TestableCount => _testable.Count;

    /// <summary>Testable keys never pressed since the start or the last reset.</summary>
    public IEnumerable<TKey> Untested => _testable.Where(k => !_tested.Contains(k));

    /// <summary>Inputs held right now.</summary>
    public int HeldCount { get; private set; }
    /// <summary>The most inputs held at once since the start or the last reset.</summary>
    public int MaxHeld { get; private set; }

    public int ChatterCount(TKey key) => _chatter.GetValueOrDefault(key);
    public int TotalChatter => _chatter.Values.Sum();
    /// <summary>Keys that chattered at least once.</summary>
    public IReadOnlyCollection<TKey> ChatteringKeys => _chatter.Keys;

    public KeyPressResult Press(TKey key, double timestampMs) => Press([key], timestampMs);

    /// <summary>One input went down, lighting <paramref name="keys"/> (empty = an input the tester could not identify).</summary>
    public KeyPressResult Press(IReadOnlyCollection<TKey> keys, double timestampMs)
    {
        if (keys.Count > 0 && keys.Any(_held.Contains)) return new KeyPressResult(true, 0, false, null, 0);

        HeldCount++;
        MaxHeld = Math.Max(MaxHeld, HeldCount);
        if (keys.Count == 0)
        {
            _anonymousHeld++;
            return new KeyPressResult(false, 0, false, null, 0);
        }

        int newly = 0, count = 0;
        bool chatter = false;
        double? gap = null;
        foreach (var k in keys)
        {
            _held.Add(k);
            if (_tested.Add(k) && _testable.Contains(k)) newly++;
            // Measured from the release when it was seen, else from the previous press.
            double? since = _lastRelease.TryGetValue(k, out var r) ? r : _lastPress.TryGetValue(k, out var p) ? p : null;
            _lastPress[k] = timestampMs;
            _lastRelease.Remove(k);
            if (since is not double s) continue;
            double g = Math.Max(0, timestampMs - s);
            gap = gap is double old ? Math.Min(old, g) : g;
            if (g < _chatterMs)
            {
                chatter = true;
                count = Math.Max(count, _chatter[k] = _chatter.GetValueOrDefault(k) + 1);
            }
        }
        return new KeyPressResult(false, newly, chatter, gap, count);
    }

    public void Release(TKey key, double timestampMs) => Release([key], timestampMs);

    /// <summary>The input that lit <paramref name="keys"/> went up.</summary>
    public void Release(IReadOnlyCollection<TKey> keys, double timestampMs)
    {
        if (keys.Count == 0)
        {
            if (_anonymousHeld == 0) return;
            _anonymousHeld--;
            HeldCount--;
            return;
        }
        bool wasHeld = false;
        foreach (var k in keys)
        {
            if (!_held.Remove(k)) continue;
            wasHeld = true;
            _lastRelease[k] = timestampMs;
        }
        if (wasHeld) HeldCount--;
    }

    /// <summary>
    /// Forgets the held inputs without a release time (e.g. the window lost the focus, so releases never arrive). The
    /// next press of those keys is then measured from their previous press.
    /// </summary>
    public void ReleaseAll()
    {
        _held.Clear();
        _anonymousHeld = 0;
        HeldCount = 0;
    }

    /// <summary>Starts over: coverage, chatter counts, timing and the rollover maximum. Keeps the threshold.</summary>
    public void Reset()
    {
        ReleaseAll();
        _tested.Clear();
        _lastPress.Clear();
        _lastRelease.Clear();
        _chatter.Clear();
        MaxHeld = 0;
    }
}
