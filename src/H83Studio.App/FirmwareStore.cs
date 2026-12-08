using System.IO;
using System.Text.Json;
using H83Studio.Core;
using H83Studio.Core.Firmware;

namespace H83Studio.App;

/// <summary>Metadata saved next to each stored firmware image.</summary>
public sealed class FirmwareMeta
{
    public string Name { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    /// <summary>"device" = read from the keyboard, "import" = imported file.</summary>
    public string Origin { get; set; } = "import";
    public string Sha256 { get; set; } = "";
    public int Size { get; set; }
    public string? SourceFile { get; set; }
}

public sealed record FirmwareEntry(string BinPath, FirmwareMeta Meta, FirmwareAnalysis Analysis, int CodeSize)
{
    public string Name => Meta.Name;
    /// <summary>Metadata present and matching the file: only such entries may be written to the keyboard.</summary>
    public bool Trusted => Meta.Sha256.Length == 64 && Meta.Sha256 == Analysis.Sha256;
    public bool FromDevice => Meta.Origin == "device";
    public string Details =>
        L.T($"{Meta.CreatedAt:dd/MM/yyyy HH:mm}  ·  {FirmwareImage.FormatSize(CodeSize)} de código  ·  ", $"{Meta.CreatedAt:dd/MM/yyyy HH:mm}  ·  {FirmwareImage.FormatSize(CodeSize)} of code  ·  ") +
        (FromDevice ? L.T("leído del teclado", "read from the keyboard") : L.T("importado", "imported"));
    public string Verdict => Trusted ? Analysis.VerdictText : L.T("Archivo sin verificar", "Unverified file");
    public string VerdictColor => !Trusted ? "#FF757575" : Analysis.Verdict switch
    {
        Compatibility.Compatible => "#FF43A047",
        Compatibility.Warning => "#FFFFA000",
        _ => "#FFE53935",
    };
}

/// <summary>Firmware images kept in %AppData%\H83Studio\firmware as .bin + .json, newest first.</summary>
public static class FirmwareStore
{
    public static string Folder { get; } = AppFiles.In("firmware");

    // Reading and hashing every 256 KB image is slow; entries are reused while the files are unchanged
    // (same size and write times of the image and its .json). Anything that changes a file changes its write time.
    private static readonly Dictionary<string, (long Length, DateTime BinTime, DateTime MetaTime, FirmwareEntry Entry)> Cache =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly Lock CacheLock = new();

    public static IReadOnlyList<FirmwareEntry> List()
    {
        if (!Directory.Exists(Folder)) return [];
        var list = new List<FirmwareEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var bin in Directory.EnumerateFiles(Folder, "*.bin").Where(f => !f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var metaPath = Path.ChangeExtension(bin, ".json");
                var info = new FileInfo(bin);
                var metaTime = File.Exists(metaPath) ? File.GetLastWriteTimeUtc(metaPath) : DateTime.MinValue;
                seen.Add(bin);
                lock (CacheLock)
                    if (Cache.TryGetValue(bin, out var c) && c.Length == info.Length && c.BinTime == info.LastWriteTimeUtc && c.MetaTime == metaTime)
                    {
                        list.Add(c.Entry);
                        continue;
                    }
                var image = File.ReadAllBytes(bin);
                var meta = File.Exists(metaPath)
                    ? JsonSerializer.Deserialize<FirmwareMeta>(File.ReadAllText(metaPath), KeyboardSession.JsonOptions) ?? new()
                    : new FirmwareMeta { Name = Path.GetFileNameWithoutExtension(bin), CreatedAt = File.GetLastWriteTime(bin) };
                var entry = new FirmwareEntry(bin, meta, FirmwareImage.Analyze(image), FirmwareImage.UsedLength(image));
                lock (CacheLock) Cache[bin] = (image.Length, info.LastWriteTimeUtc, metaTime, entry);
                list.Add(entry);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        }
        lock (CacheLock)
            foreach (var gone in Cache.Keys.Where(k => !seen.Contains(k)).ToList()) Cache.Remove(gone);
        return list.OrderByDescending(e => e.Meta.CreatedAt).ToList();
    }

    public static FirmwareEntry Save(byte[] image, string name, string origin, string? sourceFile = null)
    {
        Directory.CreateDirectory(Folder);
        var analysis = FirmwareImage.Analyze(image);
        // Same image already stored? Keep one copy (compared on the file's real content, not its metadata).
        var existing = List().FirstOrDefault(e => e.Analysis.Sha256 == analysis.Sha256);
        if (existing is not null) return existing;

        var meta = new FirmwareMeta
        {
            Name = name, CreatedAt = DateTime.Now, Origin = origin, Sha256 = analysis.Sha256, Size = image.Length, SourceFile = sourceFile,
        };
        var bin = Path.Combine(Folder, $"{meta.CreatedAt:yyyyMMdd-HHmmss}-{analysis.Sha256[..8]}.bin");
        DurableFile.WriteAllBytes(bin, image);
        if (!File.ReadAllBytes(bin).AsSpan().SequenceEqual(image))
            throw new IOException(L.T($"La copia guardada en {bin} no coincide con lo leído; no se continúa.", $"The copy saved to {bin} does not match what was read; stopping."));
        DurableFile.WriteAllText(Path.ChangeExtension(bin, ".json"), JsonSerializer.Serialize(meta, KeyboardSession.JsonOptions));
        return new FirmwareEntry(bin, meta, analysis, FirmwareImage.UsedLength(image));
    }

    public static void Rename(FirmwareEntry entry, string name)
    {
        entry.Meta.Name = name;
        DurableFile.WriteAllText(Path.ChangeExtension(entry.BinPath, ".json"), JsonSerializer.Serialize(entry.Meta, KeyboardSession.JsonOptions));
    }

    public static void Delete(FirmwareEntry entry)
    {
        foreach (var p in new[] { entry.BinPath, Path.ChangeExtension(entry.BinPath, ".json") })
            if (File.Exists(p))
                AppFiles.Recycle(p);
    }
}
