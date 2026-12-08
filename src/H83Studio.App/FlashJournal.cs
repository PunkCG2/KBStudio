using System.IO;
using System.Text.Json;
using H83Studio.Core;

namespace H83Studio.App;

/// <summary>
/// Written durably to disk (plus a .bak copy) right before the first change to the keyboard's flash. It is removed
/// only after a bootloader read-back shows the flash holds the target or the backup. While it exists the flash may be
/// incomplete: the app never offers to leave bootloader mode and offers retry / restore instead. Survives crashes.
/// </summary>
public sealed class FlashJournal
{
    /// <summary>The firmware the user asked to write (kept even while a restore is attempted).</summary>
    public string TargetBin { get; set; } = "";
    public string TargetName { get; set; } = "";
    public string TargetSha256 { get; set; } = "";
    public int TargetLength { get; set; }

    /// <summary>Full-flash copy read from the keyboard right before the first change.</summary>
    public string BackupBin { get; set; } = "";
    public string BackupName { get; set; } = "";
    public string BackupSha256 { get; set; } = "";
    public int BackupLength { get; set; }
    /// <summary>
    /// True when the "backup" is not a known-good firmware (it was read from a flash that might already be a partial
    /// write). Then Restore is not offered and a match with it never counts as "complete".
    /// </summary>
    public bool BackupIsPartial { get; set; }

    public DateTime StartedAt { get; set; }
    /// <summary>What the last attempt wrote: "target" or "backup".</summary>
    public string LastAttempt { get; set; } = "target";
    public string? Error { get; set; }

    /// <summary>True when the journal file exists but could not be read: details are unknown.</summary>
    public bool IsCorrupt { get; set; }

    private static readonly string FilePath = AppFiles.In("flash-incomplete.json");
    private static readonly string BackupPath = FilePath + ".bak";

    public static FlashJournal? Load()
    {
        bool anyFile = false;
        // .tmp files are included: a power cut can leave only the temporary copy of a journal that was being saved.
        foreach (var path in new[] { FilePath, BackupPath, FilePath + ".tmp", BackupPath + ".tmp" })
        {
            if (!File.Exists(path)) continue;
            anyFile = true;
            try
            {
                var j = JsonSerializer.Deserialize<FlashJournal>(File.ReadAllText(path), KeyboardSession.JsonOptions);
                if (j is not null && j.BackupBin.Length > 0 && j.BackupSha256.Length == 64) return j;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        }
        // A journal exists but neither copy is usable: treat the flash as possibly incomplete, details unknown.
        return anyFile ? new FlashJournal { TargetName = "?", BackupName = "?", IsCorrupt = true, Error = L.T("El registro de escritura está dañado.", "The write journal is damaged.") } : null;
    }

    public void Save()
    {
        if (IsCorrupt) throw new InvalidOperationException(L.T("No se guarda un registro dañado.", "A damaged journal is not saved."));
        var json = JsonSerializer.Serialize(this, KeyboardSession.JsonOptions);
        DurableFile.WriteAllText(FilePath, json);
        DurableFile.WriteAllText(BackupPath, json);
    }

    /// <summary>Removes the journal. Returns false (and logs) if a file could not be deleted; the journal then stays.</summary>
    public static bool Clear()
    {
        bool ok = true;
        foreach (var path in new[] { FilePath + ".tmp", BackupPath + ".tmp", BackupPath, FilePath })
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log(ex); ok = false; }
        }
        return ok;
    }

    /// <summary>Reads a firmware file named by the journal and checks it against the recorded hash and size.</summary>
    public static byte[]? ReadVerified(string path, string sha256, int length)
    {
        if (path.Length == 0 || !File.Exists(path)) return null;
        // Images named by the journal always live in the firmware store: ignore any other path a tampered journal names.
        var folder = Path.GetFullPath(FirmwareStore.Folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(path).StartsWith(folder, StringComparison.OrdinalIgnoreCase)) return null;
        var data = File.ReadAllBytes(path);
        if (data.Length != length) return null;
        var sha = H83Studio.Core.Firmware.FirmwareImage.Sha256Hex(data);
        return sha == sha256 ? data : null;
    }
}
