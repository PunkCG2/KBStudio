using System.IO;
using H83Studio.Core;
using System.Runtime.InteropServices;

namespace H83Studio.App;

/// <summary>
/// Writes files so they survive a crash or power loss right after: data goes to a temporary file that is flushed
/// to the disk (not just the OS cache), then atomically renamed over the destination.
/// </summary>
public static class DurableFile
{
    public static void WriteAllBytes(string path, ReadOnlySpan<byte> data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            fs.Write(data);
            fs.Flush(flushToDisk: true);
        }
        // MOVEFILE_WRITE_THROUGH: the rename itself is on disk before this returns.
        if (!MoveFileEx(tmp, path, MovefileReplaceExisting | MovefileWriteThrough))
            throw new IOException(L.T($"No se pudo guardar {path} (error Win32 {Marshal.GetLastWin32Error()}).", $"Could not save {path} (Win32 error {Marshal.GetLastWin32Error()})."));
    }

    private const uint MovefileReplaceExisting = 0x1, MovefileWriteThrough = 0x8;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool MoveFileEx(string from, string to, uint flags);

    public static void WriteAllText(string path, string text) => WriteAllBytes(path, System.Text.Encoding.UTF8.GetBytes(text));
}
