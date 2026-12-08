using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Markup;
using H83Studio.Core;

namespace H83Studio.App;

public enum AppTheme { System, Light, Dark }

/// <summary>Interface preferences (language, theme) and app options, kept in %AppData%\KBStudio\settings.json.</summary>
public sealed class AppSettings
{
    /// <summary>"es" or "en"; null = follow the Windows display language.</summary>
    public string? Language { get; set; }
    public AppTheme Theme { get; set; } = AppTheme.Dark;
    /// <summary>"Registro detallado": the diagnostics log and the HID trace also show payload bytes (off by default).</summary>
    public bool DetailedLog { get; set; }

    /// <summary>AK992 macros: minimum pause after each event, 1-255 ms (clamp with Ak992Macros.ClampGap when used).</summary>
    public int Ak992MacroGapMs { get; set; } = H83Studio.Core.Ajazz.Ak992Macros.DefaultGapMs;

    private static string FilePath => AppFiles.In("settings.json");

    public static AppSettings Current { get; private set; } = new();

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
                Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { Current = new(); }
        L.English = (Current.Language ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) != "es";
    }

    /// <summary>Saves the settings; a failure only costs the preference, so it is reported and otherwise ignored.</summary>
    public static string? Save()
    {
        try
        {
            DurableFile.WriteAllText(FilePath, JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; }
    }
}

/// <summary>
/// Text in the interface language, for XAML: <c>Text="{l:Tr Teclas, Keys}"</c>, or with commas inside:
/// <c>{l:Tr 'Hola, mundo', 'Hello, world'}</c>. The language is fixed at startup, so the value is read once.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TrExtension : MarkupExtension
{
    public TrExtension() { }
    public TrExtension(string es, string en) { Es = es; En = en; }

    [ConstructorArgument("es")] public string Es { get; set; } = "";
    [ConstructorArgument("en")] public string En { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Es, En);
}
