using System.IO;
using System.Text.Json;
using H83Studio.Core;

namespace H83Studio.App;

/// <summary>A saved backup as shown in the list.</summary>
public sealed record BackupInfo(string Path, string Name, DateTime CreatedAt, string Summary)
{
    public string When => CreatedAt.ToString("dd/MM/yyyy HH:mm");
}

/// <summary>Backups kept as JSON files in %AppData%\H83Studio\backups, newest first.</summary>
public static class BackupStore
{
    public static string Folder { get; } = AppFiles.In("backups");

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
                list.Add(new BackupInfo(file, b.Name ?? System.IO.Path.GetFileNameWithoutExtension(file), created, Summarize(b)));
            }
            catch (Exception ex) { App.Log(ex); }
        }
        return list.OrderByDescending(i => i.CreatedAt).ToList();
    }

    /// <summary>Reads a backup, or null when the file cannot be read or is malformed (see <see cref="KeyboardBackup.Problem"/>).</summary>
    public static KeyboardBackup? TryRead(string file)
    {
        try
        {
            if (new FileInfo(file).Length > 4 * 1024 * 1024) return null; // far larger than any real backup
            var b = JsonSerializer.Deserialize<KeyboardBackup>(File.ReadAllText(file), KeyboardSession.JsonOptions);
            return b is not null && b.Problem() is null ? b : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }

    /// <summary>Saves a backup under a unique file name and returns its path.</summary>
    public static string Save(KeyboardBackup backup)
    {
        Directory.CreateDirectory(Folder);
        backup.CreatedAt ??= DateTime.Now;
        var path = System.IO.Path.Combine(Folder, $"{backup.CreatedAt:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}.json");
        DurableFile.WriteAllText(path, JsonSerializer.Serialize(backup, KeyboardSession.JsonOptions));
        return path;
    }

    public static void Rename(string path, string name)
    {
        var b = TryRead(path) ?? throw new InvalidDataException(L.T("No se pudo leer el respaldo.", "Could not read the backup."));
        b.Name = name;
        DurableFile.WriteAllText(path, JsonSerializer.Serialize(b, KeyboardSession.JsonOptions));
    }

    private static string Summarize(KeyboardBackup b)
    {
        int macros = b.Macros.Count(m => m.Length > 0);
        var parts = new List<string> { L.T($"{b.Layers.Count} capas", $"{b.Layers.Count} layers"), macros == 1 ? "1 macro" : $"{macros} macros" };
        if (b.Lighting is { } l) parts.Add(l.Effect == 0 ? L.T("luces apagadas", "lights off") : L.T($"efecto {l.Effect}", $"effect {l.Effect}"));
        return string.Join(" · ", parts);
    }
}
