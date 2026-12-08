namespace H83Studio.Core;

/// <summary>
/// User-interface language. Every visible text is written in both languages where it is used:
/// <c>L.T("Teclas", "Keys")</c>. The language is chosen once at startup (changing it restarts the app), so texts
/// built from it never need refreshing. Spanish is the default, which keeps the tests independent of the setting.
/// </summary>
public static class L
{
    private static bool _english;

    // Set only inside In(): lets search code build a text in the other language without touching the app-wide setting.
    [ThreadStatic] private static bool? _forced;

    /// <summary>True when the interface is in English.</summary>
    public static bool English
    {
        get => _forced ?? _english;
        set => _english = value;
    }

    /// <summary>The text in the current language.</summary>
    public static string T(string es, string en) => English ? en : es;

    /// <summary>Runs <paramref name="build"/> as if the interface were in the given language (this thread only).</summary>
    public static TResult In<TResult>(bool english, Func<TResult> build)
    {
        var previous = _forced;
        _forced = english;
        try { return build(); }
        finally { _forced = previous; }
    }

    /// <summary>The same text built in Spanish and in English (for searches that accept either).</summary>
    public static (string Es, string En) Both(Func<string> build) => (In(false, build), In(true, build));
}
