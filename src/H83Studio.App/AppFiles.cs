using System.IO;

namespace H83Studio.App;

/// <summary>Where the app keeps its data (%AppData%\KBStudio) and small file helpers shared by the stores.</summary>
public static class AppFiles
{
    public static string Root { get; } = ResolveRoot();

    /// <summary>
    /// The app was called H83 Studio and kept its data in %AppData%\H83Studio (firmware store, backups, flash journal,
    /// names, AK992 copies). Move that folder once; if the move fails, keep using the old one so nothing is lost.
    /// </summary>
    private static string ResolveRoot()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var root = Path.Combine(appData, "KBStudio");
        var old = Path.Combine(appData, "H83Studio");
        if (Directory.Exists(root) || !Directory.Exists(old)) return root;
        try
        {
            Directory.Move(old, root);
            return root;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return old;
        }
    }

    /// <summary>A file or folder inside <see cref="Root"/>.</summary>
    public static string In(string name) => Path.Combine(Root, name);

    /// <summary>A name made safe to use as a file name (invalid characters become '_').</summary>
    public static string SafeFileName(string name) =>
        string.Concat(name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));

    /// <summary>Sends a file to the Recycle Bin (so the user can undo the deletion).</summary>
    public static void Recycle(string path) =>
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
}
