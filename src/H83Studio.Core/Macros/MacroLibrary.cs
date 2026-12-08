using System.Text.Json;
using System.Text.Json.Serialization;

namespace H83Studio.Core.Macros;

/// <summary>A named macro in the library. Text uses the macro text syntax of <see cref="MacroSteps"/>.</summary>
public sealed record MacroLibraryEntry(string Name, string Text)
{
    /// <summary>True when the macro has mouse blocks (only the AK992 can run them).</summary>
    public bool UsesMouse => MacroMouse.Uses(Text);
}

/// <summary>
/// Named macros shared by both keyboards. The same versioned JSON is used for the app's own library file
/// (macro-library.json) and for exported .kbmacros files:
/// <c>{ "format": "KBStudio.Macros", "version": 1, "macros": [ { "name": "…", "text": "…" } ] }</c>.
/// </summary>
public sealed class MacroLibrary
{
    public const string Format = "KBStudio.Macros";
    public const int Version = 1;
    public const string FileExtension = ".kbmacros";
    public const int MaxNameLength = 80;

    private readonly List<MacroLibraryEntry> _entries = [];

    public MacroLibrary() { }
    public MacroLibrary(IEnumerable<MacroLibraryEntry> entries) => _entries.AddRange(entries);

    /// <summary>The entries, sorted by name.</summary>
    public IReadOnlyList<MacroLibraryEntry> Entries => _entries;

    public MacroLibraryEntry? Find(string name) =>
        _entries.FirstOrDefault(e => string.Equals(e.Name, name.Trim(), StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Adds an entry, or replaces the one with the same name (names ignore case).</summary>
    public MacroLibraryEntry Save(string name, string text)
    {
        name = CleanName(name);
        MacroSteps.Parse(text); // throws FormatException for text that is not a macro
        var entry = new MacroLibraryEntry(name, text);
        int i = _entries.FindIndex(e => string.Equals(e.Name, name, StringComparison.CurrentCultureIgnoreCase));
        if (i >= 0) _entries[i] = entry; else _entries.Add(entry);
        Sort();
        return entry;
    }

    public bool Remove(string name)
    {
        var e = Find(name);
        return e is not null && _entries.Remove(e);
    }

    /// <summary>
    /// Adds imported entries. An entry identical to an existing one (same name and text) is skipped; a different
    /// macro with a name already in use gets a numbered name ("Name (2)"). Returns how many were added.
    /// </summary>
    public int Import(IEnumerable<MacroLibraryEntry> entries)
    {
        int added = 0;
        foreach (var e in entries)
        {
            var existing = Find(e.Name);
            if (existing is not null && existing.Text == e.Text) continue;
            var name = e.Name;
            for (int n = 2; Find(name) is not null; n++) name = $"{e.Name} ({n})";
            _entries.Add(e with { Name = name });
            added++;
        }
        Sort();
        return added;
    }

    private void Sort() => _entries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));

    private static string CleanName(string name)
    {
        name = name.Trim();
        if (name.Length == 0) throw new FormatException(L.T("La macro necesita un nombre.", "The macro needs a name."));
        return name.Length > MaxNameLength ? name[..MaxNameLength] : name;
    }

    // ───────────────────────── Serialisation ─────────────────────────

    private sealed class FileDto
    {
        [JsonPropertyName("format")] public string? Format { get; set; }
        [JsonPropertyName("version")] public int Version { get; set; }
        [JsonPropertyName("macros")] public List<EntryDto>? Macros { get; set; }
    }

    private sealed class EntryDto
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("text")] public string? Text { get; set; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string Serialize(IEnumerable<MacroLibraryEntry> entries) =>
        JsonSerializer.Serialize(new FileDto
        {
            Format = Format,
            Version = Version,
            Macros = entries.Select(e => new EntryDto { Name = e.Name, Text = e.Text }).ToList(),
        }, JsonOptions);

    /// <summary>
    /// Reads a library or .kbmacros file. Throws <see cref="FormatException"/> with a message for the user when the
    /// file is not a macro file, comes from a newer version, or has an entry that is not a valid macro.
    /// </summary>
    public static List<MacroLibraryEntry> Deserialize(string json)
    {
        FileDto? dto;
        try { dto = JsonSerializer.Deserialize<FileDto>(json); }
        catch (JsonException ex) { throw new FormatException(L.T("El archivo no es un archivo de macros válido.", "The file is not a valid macro file."), ex); }
        if (dto is null || dto.Format != Format || dto.Macros is null)
            throw new FormatException(L.T("El archivo no es un archivo de macros de KBStudio.", "The file is not a KBStudio macro file."));
        if (dto.Version < 1 || dto.Version > Version)
            throw new FormatException(L.T($"El archivo de macros es de la versión {dto.Version}; esta app solo lee hasta la {Version}. Actualiza KBStudio.",
                $"The macro file is version {dto.Version}; this app only reads up to {Version}. Update KBStudio."));

        var result = new List<MacroLibraryEntry>();
        foreach (var m in dto.Macros)
        {
            var name = m.Name?.Trim() ?? "";
            if (name.Length == 0 || m.Text is null)
                throw new FormatException(L.T("El archivo tiene una macro sin nombre o sin contenido.", "The file has a macro with no name or no content."));
            try { MacroSteps.Parse(m.Text); }
            catch (FormatException ex) { throw new FormatException(L.T($"La macro «{name}» no es válida: {ex.Message}", $"The macro \"{name}\" is not valid: {ex.Message}"), ex); }
            result.Add(new MacroLibraryEntry(name.Length > MaxNameLength ? name[..MaxNameLength] : name, m.Text));
        }
        return result;
    }
}
