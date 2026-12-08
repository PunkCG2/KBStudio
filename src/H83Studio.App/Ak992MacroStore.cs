using System.IO;
using System.Text.Json;
using H83Studio.Core.Ajazz;

namespace H83Studio.App;

/// <summary>
/// The AK992 has no command to read its macros back, so the app keeps the text of what it last uploaded in
/// %AppData%\H83Studio\ak992-macros.json (one entry per slot, M0..M15).
/// </summary>
public static class Ak992MacroStore
{
    private static string FilePath => AppFiles.In("ak992-macros.json");

    public static List<string> Load()
    {
        List<string>? list = null;
        try
        {
            if (File.Exists(FilePath)) list = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FilePath));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        list ??= [];
        while (list.Count < Ak992Macros.SlotCount) list.Add("");
        return list.Take(Ak992Macros.SlotCount).ToList();
    }

    public static void Save(IReadOnlyList<string> macros)
    {
        Directory.CreateDirectory(AppFiles.Root);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(macros));
        File.Move(tmp, FilePath, overwrite: true);
    }
}
