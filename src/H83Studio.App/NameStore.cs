using System.IO;
using System.Text.Json;

namespace H83Studio.App;

/// <summary>
/// User-chosen names keyed by index (RGB effects, macros), stored as JSON in %AppData%\H83Studio.
/// The keyboard has no place for names, so they live on this PC.
/// </summary>
public sealed class NameStore
{
    private readonly string FilePath;
    private readonly Dictionary<int, string> _names;

    private NameStore(string path, Dictionary<int, string> names) { FilePath = path; _names = names; }

    public static NameStore Effects { get; } = Load("effect-names.json");
    public static NameStore Macros { get; } = Load("macro-names.json");
    public static NameStore Ak992Macros { get; } = Load("ak992-macro-names.json");

    private static NameStore Load(string fileName)
    {
        var path = AppFiles.In(fileName);
        try
        {
            if (File.Exists(path))
                return new NameStore(path, JsonSerializer.Deserialize<Dictionary<int, string>>(File.ReadAllText(path)) ?? []);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return new NameStore(path, []);
    }

    public IReadOnlyDictionary<int, string> All => _names;

    /// <summary>Replaces every name (used when restoring a backup).</summary>
    public void ReplaceAll(IReadOnlyDictionary<int, string> names)
    {
        _names.Clear();
        foreach (var (k, v) in names)
            if (!string.IsNullOrWhiteSpace(v)) _names[k] = v.Trim();
        Save();
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        DurableFile.WriteAllText(FilePath, JsonSerializer.Serialize(_names, new JsonSerializerOptions { WriteIndented = true }));
    }

    public string? Get(int index) => _names.TryGetValue(index, out var n) ? n : null;

    public void Set(int index, string? name)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) { if (!_names.Remove(index)) return; }
        else if (_names.TryGetValue(index, out var old) && old == name) return;
        else _names[index] = name;
        Save();
    }
}
