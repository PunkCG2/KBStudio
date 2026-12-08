using System.IO;
using System.Text.Json;
using H83Studio.Core.Ajazz;

namespace H83Studio.App;

/// <summary>
/// The AK992 cannot report its current keymap (command 0x07 always returns the factory one), so the app keeps a copy
/// of what it last wrote in %AppData%\H83Studio\ak992-keymap.json.
/// </summary>
public static class Ak992Store
{
    private sealed record Data(string Keymap, DateTime Saved);

    private static string FilePath => AppFiles.In("ak992-keymap.json");

    public static Ak992Keymap? LoadKeymap(int slots)
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var d = JsonSerializer.Deserialize<Data>(File.ReadAllText(FilePath));
            if (d is null) return null;
            var km = Ak992Keymap.FromHex(d.Keymap);
            return km.Count == slots ? km : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or FormatException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void SaveKeymap(Ak992Keymap keymap)
    {
        Directory.CreateDirectory(AppFiles.Root);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(new Data(keymap.ToHex(), DateTime.Now)));
        File.Move(tmp, FilePath, overwrite: true);
    }

    /// <summary>Forget the copy (the keyboard was reset to factory keys).</summary>
    public static void Clear()
    {
        try { File.Delete(FilePath); } catch (IOException) { }
    }
}
