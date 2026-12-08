namespace H83Studio.Core;

/// <summary>
/// User-interface language. Every visible text is written in both languages where it is used:
/// <c>L.T("Teclas", "Keys")</c>. The language is chosen once at startup (changing it restarts the app), so texts
/// built from it never need refreshing. Spanish is the default, which keeps the tests independent of the setting.
/// </summary>
public static class L
{
    /// <summary>True when the interface is in English.</summary>
    public static bool English { get; set; }

    /// <summary>The text in the current language.</summary>
    public static string T(string es, string en) => English ? en : es;
}
