using System.IO;
using System.Text.Json;
using H83Studio.Core;
using H83Studio.Core.Ajazz;

namespace H83Studio.App;

/// <summary>AK992 snapshots kept as JSON files in %AppData%\KBStudio\ak992-backups, newest first (same rules as <see cref="BackupStore"/>).</summary>
public static class Ak992BackupStore
{
    public static string Folder { get; } = AppFiles.In("ak992-backups");

    public static IReadOnlyList<BackupInfo> List()
    {
        if (!Directory.Exists(Folder)) return [];
        var list = new List<BackupInfo>();
        foreach (var file in Directory.EnumerateFiles(Folder, "*.json"))
        {
            try
            {
                var b = TryRead(file);
                if (b is null) continue; // unreadable or malformed: never let one file break the list
                var created = b.CreatedAt ?? File.GetLastWriteTime(file);
                list.Add(new BackupInfo(file, b.Name ?? Path.GetFileNameWithoutExtension(file), created, Summarize(b)));
            }
            catch (Exception ex) { App.Log(ex); }
        }
        return list.OrderByDescending(i => i.CreatedAt).ToList();
    }

    /// <summary>Reads a snapshot, or null when the file cannot be read or is malformed (see <see cref="Ak992Backup.Problem"/>).</summary>
    public static Ak992Backup? TryRead(string file)
    {
        try
        {
            if (new FileInfo(file).Length > KbsFile.MaxBytes) return null;
            var b = JsonSerializer.Deserialize<Ak992Backup>(File.ReadAllText(file), KeyboardSession.JsonOptions);
            return b is not null && b.Problem() is null ? b : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }

    /// <summary>Saves a snapshot under a unique file name and returns its path.</summary>
    public static string Save(Ak992Backup backup)
    {
        Directory.CreateDirectory(Folder);
        backup.CreatedAt ??= DateTime.Now;
        var path = Path.Combine(Folder, $"{backup.CreatedAt:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}.json");
        DurableFile.WriteAllText(path, JsonSerializer.Serialize(backup, KeyboardSession.JsonOptions));
        return path;
    }

    public static void Rename(string path, string name)
    {
        var b = TryRead(path) ?? throw new InvalidDataException(L.T("No se pudo leer el respaldo.", "Could not read the backup."));
        b.Name = name;
        DurableFile.WriteAllText(path, JsonSerializer.Serialize(b, KeyboardSession.JsonOptions));
    }

    private static string Summarize(Ak992Backup b)
    {
        int macros = b.Macros.Count(m => m.Length > 0);
        var parts = new List<string> { macros == 1 ? "1 macro" : $"{macros} macros" };
        try
        {
            var light = Ak992Lighting.FromBytes(Convert.FromHexString(b.Lighting));
            parts.Add(light.Brightness == 0 ? L.T("luces apagadas", "lights off") : Ak992Lighting.EffectName(light.Mode));
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException) { }
        if (b.Imported == true) parts.Add(L.T("importado", "imported"));
        return string.Join(" · ", parts);
    }
}
