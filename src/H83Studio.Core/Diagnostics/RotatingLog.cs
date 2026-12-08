using System.Text;

namespace H83Studio.Core.Diagnostics;

/// <summary>
/// Text log split into a few files of bounded size: <c>kbstudio.log</c> is the current one, <c>kbstudio.1.log</c> the
/// previous one, and so on up to <c>keepFiles - 1</c>; the oldest is deleted when the current one fills up.
/// Thread-safe. Writing never throws: a log that cannot be written must not break what it reports on.
/// </summary>
public sealed class RotatingLog
{
    private readonly Lock _lock = new();

    public string Folder { get; }
    public string BaseName { get; }
    public long MaxBytes { get; }
    public int KeepFiles { get; }

    public RotatingLog(string folder, string baseName = "kbstudio", long maxBytes = 1_000_000, int keepFiles = 5)
    {
        if (maxBytes < 1) throw new ArgumentOutOfRangeException(nameof(maxBytes));
        if (keepFiles < 1) throw new ArgumentOutOfRangeException(nameof(keepFiles));
        Folder = folder;
        BaseName = baseName;
        MaxBytes = maxBytes;
        KeepFiles = keepFiles;
    }

    public string CurrentPath => PathOf(0);

    /// <summary>Path of file number <paramref name="index"/> (0 = current, 1 = previous…).</summary>
    public string PathOf(int index) => Path.Combine(Folder, index == 0 ? $"{BaseName}.log" : $"{BaseName}.{index}.log");

    /// <summary>The log files that exist, oldest first.</summary>
    public IReadOnlyList<string> Files()
    {
        var list = new List<string>();
        for (int i = KeepFiles - 1; i >= 0; i--)
            if (File.Exists(PathOf(i))) list.Add(PathOf(i));
        return list;
    }

    public void Append(string line) => AppendLines([line]);

    public void AppendLines(IReadOnlyCollection<string> lines)
    {
        if (lines.Count == 0) return;
        var text = string.Concat(lines.Select(l => l + "\n"));
        int bytes = Encoding.UTF8.GetByteCount(text);
        lock (_lock)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var current = new FileInfo(CurrentPath);
                if (current.Exists && current.Length > 0 && current.Length + bytes > MaxBytes) Rotate();
                File.AppendAllText(CurrentPath, text, Encoding.UTF8);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Drops the oldest file and shifts the others one place: current → .1, .1 → .2…</summary>
    private void Rotate()
    {
        var oldest = PathOf(KeepFiles - 1);
        if (File.Exists(oldest)) File.Delete(oldest);
        for (int i = KeepFiles - 2; i >= 0; i--)
            if (File.Exists(PathOf(i))) File.Move(PathOf(i), PathOf(i + 1));
    }

    /// <summary>The last <paramref name="count"/> lines across the files (oldest first).</summary>
    public IReadOnlyList<string> Tail(int count)
    {
        var result = new List<string>();
        lock (_lock)
        {
            // Newest file first; stop as soon as enough lines are collected.
            for (int i = 0; i < KeepFiles && result.Count < count; i++)
            {
                var path = PathOf(i);
                if (!File.Exists(path)) continue;
                var lines = TextTail.ReadLastLines(path, count - result.Count);
                result.InsertRange(0, lines);
            }
        }
        return result;
    }
}

/// <summary>Reads the end of a text file that may be large or still being written by another handle.</summary>
public static class TextTail
{
    public static IReadOnlyList<string> ReadLastLines(string path, int count, int maxBytes = 512 * 1024)
    {
        if (count <= 0) return [];
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long start = Math.Max(0, fs.Length - maxBytes);
            fs.Seek(start, SeekOrigin.Begin);
            using var reader = new StreamReader(fs, Encoding.UTF8);
            var text = reader.ReadToEnd();
            var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            if (start > 0 && lines.Count > 0) lines.RemoveAt(0); // the first line was cut in the middle
            if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
            return lines.Count <= count ? lines : lines.GetRange(lines.Count - count, count);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>The last <paramref name="count"/> lines of a text already in memory.</summary>
    public static IReadOnlyList<string> LastLines(string text, int count)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines.Count <= count ? lines : lines.GetRange(lines.Count - count, count);
    }
}
