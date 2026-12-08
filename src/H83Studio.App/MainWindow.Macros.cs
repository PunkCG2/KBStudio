using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using H83Studio.Core;
using H83Studio.Core.Lighting;
using H83Studio.Core.Hid;
using H83Studio.Core.Keycodes;
using H83Studio.Core.Layout;
using Microsoft.Win32;

namespace H83Studio.App;

public partial class MainWindow
{
    // ───────────────────────── Macros ─────────────────────────

    private void PopulateMacros()
    {
        var s = _session!;
        MacroEditorView.Load(_catalog, s.Macros, s.MacroBufferSize, s.MacroBytesFor);
    }

    private void SaveMacros(List<string> macros)
    {
        if (_session is not { } session) return;
        string[] before = [.. session.Macros];
        if (!Device(s => s.SaveMacros(macros), L.T("Macros guardadas en el teclado.", "Macros saved to the keyboard."))) return;
        MacroEditorView.MarkSaved();
        RecordH83(L.T("guardar macros", "save macros"), new H83MacrosState(before), new H83MacrosState([.. session.Macros]));
    }
}
