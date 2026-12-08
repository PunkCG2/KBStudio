using System.IO;
using H83Studio.Core;
using H83Studio.Core.Macros;

namespace H83Studio.App;

/// <summary>
/// The macro library shared by both keyboards, kept in %AppData%\KBStudio\macro-library.json
/// (same format as the exported .kbmacros files, see <see cref="MacroLibrary"/>).
/// </summary>
public static class MacroLibraryStore
{
    private static string FilePath => AppFiles.In("macro-library.json");

    /// <summary>
    /// Reads the library. Library is null when the file exists but cannot be used, so a later save cannot overwrite
    /// it. A file that is not a valid library is first renamed to macro-library.json.bad; then an empty library is
    /// returned together with the message.
    /// </summary>
    public static (MacroLibrary? Library, string? Error) Load()
    {
        if (!File.Exists(FilePath)) return (new MacroLibrary(), null);
        try
        {
            return (new MacroLibrary(MacroLibrary.Deserialize(File.ReadAllText(FilePath))), null);
        }
        catch (FormatException ex)
        {
            try
            {
                File.Move(FilePath, FilePath + ".bad", overwrite: true);
                return (new MacroLibrary(), L.T($"No se pudo leer la biblioteca de macros: {ex.Message} Se guardó una copia en {FilePath}.bad y se empieza una biblioteca vacía.",
                                                $"Could not read the macro library: {ex.Message} A copy was kept in {FilePath}.bad and an empty library is started."));
            }
            catch (Exception mex) when (mex is IOException or UnauthorizedAccessException)
            {
                return (null, L.T($"No se pudo leer la biblioteca de macros: {ex.Message}", $"Could not read the macro library: {ex.Message}"));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, L.T($"No se pudo leer la biblioteca de macros: {ex.Message}", $"Could not read the macro library: {ex.Message}"));
        }
    }

    /// <summary>Writes the library. Throws IOException / UnauthorizedAccessException.</summary>
    public static void Save(MacroLibrary library) => DurableFile.WriteAllText(FilePath, MacroLibrary.Serialize(library.Entries));
}
