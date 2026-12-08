using System.Globalization;
using System.Text;
using H83Studio.Core.Ajazz;
using H83Studio.Core.Hid;
using H83Studio.Core.Lighting;

namespace H83Studio.Core.Diagnostics;

/// <summary>
/// The text of "Guardar diagnóstico…" / "Copiar diagnóstico": titled sections of plain lines. The app gathers the
/// facts (only what it already has in memory or on disk: building a report never talks to a keyboard).
/// </summary>
public sealed class DiagnosticsReport
{
    private readonly StringBuilder _sb = new();

    public DiagnosticsReport(DateTime now)
    {
        _sb.Append(L.T("KBStudio · diagnóstico", "KBStudio · diagnostics")).Append('\n');
        _sb.Append(L.T("Generado: ", "Generated: ")).Append(now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)).Append('\n');
    }

    public DiagnosticsReport Section(string title, IEnumerable<string> lines)
    {
        _sb.Append('\n').Append("== ").Append(title).Append(" ==").Append('\n');
        bool any = false;
        foreach (var line in lines)
        {
            _sb.Append(line).Append('\n');
            any = true;
        }
        if (!any) _sb.Append(L.T("(nada)", "(nothing)")).Append('\n');
        return this;
    }

    public override string ToString() => _sb.ToString();

    /// <summary>The H83 as the open session knows it: IDs, VIA protocol and the add-on INFO block.</summary>
    public static IEnumerable<string> H83Lines(SupportedKeyboard keyboard, int protocolVersion, int layerCount, PerKeyInfo? perKey)
    {
        yield return L.T($"Modelo: {keyboard.Name}", $"Model: {keyboard.Name}");
        yield return $"VID/PID: {keyboard.VendorId:X4}:{keyboard.ProductId:X4}";
        yield return L.T($"Protocolo VIA: {protocolVersion}", $"VIA protocol: {protocolVersion}");
        yield return L.T($"Capas: {layerCount}", $"Layers: {layerCount}");
        if (perKey is null)
        {
            yield return L.T("Add-on: no responde a INFO (firmware sin add-on)", "Add-on: no answer to INFO (firmware without the add-on)");
            yield break;
        }
        yield return L.T($"Add-on INFO: versión {perKey.Version}, tipo '{perKey.Kind}', LEDs {perKey.LedCount}, color por tecla {(perKey.Enabled ? "activado" : "desactivado")}",
                         $"Add-on INFO: version {perKey.Version}, kind '{perKey.Kind}', LEDs {perKey.LedCount}, per-key color {(perKey.Enabled ? "on" : "off")}");
        yield return L.T($"Add-on: bytes de macros {(perKey.MacroBytes?.ToString(CultureInfo.InvariantCulture) ?? "-")}, features 0x{perKey.Features:X2}",
                         $"Add-on: macro bytes {(perKey.MacroBytes?.ToString(CultureInfo.InvariantCulture) ?? "-")}, features 0x{perKey.Features:X2}");
    }

    /// <summary>The AK992 info block (command 0x03): raw bytes and what the app reads from them.</summary>
    public static IEnumerable<string> Ak992Lines(byte[]? raw, string source)
    {
        var kb = SupportedKeyboard.Ak992;
        yield return L.T($"Modelo: {kb.Name}", $"Model: {kb.Name}");
        yield return $"VID/PID: {kb.VendorId:X4}:{kb.ProductId:X4}";
        if (raw is null)
        {
            yield return L.T("Info (comando 03): no disponible", "Info (command 03): not available");
            yield break;
        }
        yield return L.T($"Info (comando 03, {source}): {Convert.ToHexString(raw)}", $"Info (command 03, {source}): {Convert.ToHexString(raw)}");
        if (raw.Length >= 7)
        {
            var info = Ak992Info.Parse(raw);
            yield return L.T($"Teclas: {info.KeySlots}, bytes de macros: {info.MacroBytes}", $"Keys: {info.KeySlots}, macro bytes: {info.MacroBytes}");
        }
    }
}
