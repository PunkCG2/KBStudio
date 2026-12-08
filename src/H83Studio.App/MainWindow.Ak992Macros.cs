using System.Windows.Controls;
using H83Studio.Core;
using H83Studio.Core.Ajazz;

namespace H83Studio.App;

public partial class MainWindow
{
    // ───────────────────────── AK992 macro options ─────────────────────────

    /// <summary>The gap the AK992 macros were last saved with (null = unknown); a different setting marks them unsaved.</summary>
    private int? _akSavedGap;
    private bool _loadingGap;

    /// <summary>Minimum pause after each AK992 macro event, from settings.json (1-255 ms).</summary>
    private static int Ak992GapMs => Ak992Macros.ClampGap(AppSettings.Current.Ak992MacroGapMs);

    private void InitAk992MacroOptions()
    {
        Ak992MacroEditor.SupportsMouse = true; // only the AK992 can send mouse buttons from a macro
        Ak992MacroEditor.Message += Message;
        _loadingGap = true;
        Ak992GapBox.Text = Ak992GapMs.ToString();
        _loadingGap = false;
    }

    private void Ak992GapBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loadingGap) return;
        bool valid = int.TryParse(Ak992GapBox.Text.Trim(), out var ms) && ms is >= Ak992Macros.MinGapMs and <= Ak992Macros.MaxGapMs;
        if (!valid)
        {
            Ak992GapBox.BorderBrush = System.Windows.Media.Brushes.OrangeRed;
            Ak992GapNote.Text = L.T("Escribe un número de 1 a 255.", "Enter a number from 1 to 255.");
            return;
        }
        Ak992GapBox.ClearValue(Control.BorderBrushProperty);
        Ak992GapNote.Text = L.T("(1-255; se aplica al guardar en el teclado)", "(1-255; applied when saving to the keyboard)");
        if (ms == AppSettings.Current.Ak992MacroGapMs) return;
        AppSettings.Current.Ak992MacroGapMs = ms;
        if (AppSettings.Save() is { } error) Message(L.T($"No se pudo guardar la preferencia: {error}", $"Could not save the preference: {error}"));
        if (_akSavedGap is int saved && saved != ms) Ak992MacroEditor.MarkUnsaved();
    }
}
