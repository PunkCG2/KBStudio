using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace H83Studio.App;

/// <summary>
/// Light and dark themes. Standard controls follow WPF's Fluent <see cref="Application.ThemeMode"/>; the app's own
/// brushes (keyboard drawing, panels, subtle borders) are swapped in <see cref="Application.Resources"/>, so anything
/// that refers to them with DynamicResource / SetResourceReference updates on the spot.
/// </summary>
public static class Theme
{
    private static readonly Dictionary<string, (uint Dark, uint Light)> Palette = new()
    {
        ["AccentBrush"] = (0xFF4FC3F7, 0xFF0078D4),
        // Keyboard drawing: case, key wells, keycap skirt and top face (the light one is the white keyboard of the manual)
        ["CaseBrush"] = (0xFF2A2D33, 0xFFF1F3F5),
        ["CaseEdgeBrush"] = (0xFF4A505A, 0xFFB9C0C8),
        ["WellBrush"] = (0xFF1B1D21, 0xFFDCE1E6),
        ["WellEdgeBrush"] = (0xFF3C424B, 0xFFB0B8C1),
        ["CapSkirtBrush"] = (0xFF22252A, 0xFFC5CCD4),
        ["CapBrush"] = (0xFF3A3F48, 0xFFFFFFFF),
        ["CapHoverBrush"] = (0xFF4A505A, 0xFFEFF3F7),
        ["CapTextBrush"] = (0xFFE8EAED, 0xFF1F2328),
        ["CapEdgeBrush"] = (0x28FFFFFF, 0x30000000),
        ["SheenBrush"] = (0x22FFFFFF, 0x14000000),
        ["PressedBrush"] = (0xFF43A047, 0xFF43A047),
        ["TestedBrush"] = (0xFF1B5E20, 0xFFA5D6A7),
        // Key tester: keys still to press, and the ring / warning text for chatter
        ["UntestedBrush"] = (0xFF4E4330, 0xFFFFF1CC),
        ["ChatterBrush"] = (0xFFFF7043, 0xFFD84315),
        // AK992 keys that differ from factory
        ["ChangedBrush"] = (0x553D8BFF, 0x553D8BFF),
        // Panels and borders
        ["PanelBrush"] = (0xFF262A30, 0xFFFFFFFF),
        ["PanelDeepBrush"] = (0xFF1A1D21, 0xFFFBFBFC),
        ["BlockBrush"] = (0xFF2B2F36, 0xFFF7F8FA),
        ["SubtleBorderBrush"] = (0x40FFFFFF, 0x40000000),
        ["FaintBorderBrush"] = (0x30FFFFFF, 0x26000000),
        ["BannerBrush"] = (0x22FFFFFF, 0x10000000),
    };

    /// <summary>True when the dark palette is in use.</summary>
    public static bool IsDark { get; private set; } = true;

    public static void Apply(AppTheme theme)
    {
        IsDark = theme switch { AppTheme.Light => false, AppTheme.Dark => true, _ => WindowsUsesDarkApps() };
        var app = Application.Current;
        app.ThemeMode = theme switch { AppTheme.Light => ThemeMode.Light, AppTheme.Dark => ThemeMode.Dark, _ => ThemeMode.System };
        foreach (var (key, (dark, light)) in Palette)
        {
            uint c = IsDark ? dark : light;
            var brush = new SolidColorBrush(Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c));
            brush.Freeze();
            app.Resources[key] = brush;
        }
    }

    private static bool _following;

    /// <summary>Re-applies the "System" theme when the Windows app mode changes.</summary>
    public static void FollowSystemChanges()
    {
        if (_following) return;
        _following = true;
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category != UserPreferenceCategory.General || AppSettings.Current.Theme != AppTheme.System) return;
            Application.Current.Dispatcher.BeginInvoke(() => Apply(AppTheme.System));
        };
    }

    private static bool WindowsUsesDarkApps()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch (Exception) { return true; }
    }

    /// <summary>A theme brush as it is right now (use SetResourceReference instead when the element should follow changes).</summary>
    public static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);
}
