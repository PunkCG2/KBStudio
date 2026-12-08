using System.Text.Json;
using H83Studio.Core.Ajazz;
using H83Studio.Core.Hid;

namespace H83Studio.Core;

/// <summary>
/// The <c>.kbs</c> export/import file shared by every keyboard: a versioned JSON envelope around a backup.
/// <code>
/// { "format": "kbstudio-backup", "formatVersion": 1, "model": "h83pro" | "ak992",
///   "created": "2026-12-08T10:00:00", "payload": { ...KeyboardBackup or Ak992Backup... } }
/// </code>
/// Readers refuse a newer format version, a file for another model and a payload that fails its Problem() check.
/// </summary>
public static class KbsFile
{
    public const string FormatId = "kbstudio-backup";
    public const int FormatVersion = 1;
    public const string Extension = ".kbs";
    /// <summary>Far larger than any real backup: bigger files are refused before parsing.</summary>
    public const int MaxBytes = 4 * 1024 * 1024;

    public static string ModelId(KeyboardModel model) => model switch
    {
        KeyboardModel.H83Pro => "h83pro",
        KeyboardModel.Ak992 => "ak992",
        _ => throw new ArgumentOutOfRangeException(nameof(model)),
    };

    private static string ModelName(KeyboardModel model) => model == KeyboardModel.H83Pro ? SupportedKeyboard.H83Pro.Name : SupportedKeyboard.Ak992.Name;

    public static string Write(KeyboardBackup backup) => Write(KeyboardModel.H83Pro, backup.CreatedAt, JsonSerializer.SerializeToElement(backup, KeyboardSession.JsonOptions));

    public static string Write(Ak992Backup backup) => Write(KeyboardModel.Ak992, backup.CreatedAt, JsonSerializer.SerializeToElement(backup, KeyboardSession.JsonOptions));

    private static string Write(KeyboardModel model, DateTime? created, JsonElement payload)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("format", FormatId);
            w.WriteNumber("formatVersion", FormatVersion);
            w.WriteString("model", ModelId(model));
            w.WriteString("created", created ?? DateTime.Now);
            w.WritePropertyName("payload");
            payload.WriteTo(w);
            w.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>True when the text is a JSON object that declares the .kbs format (whatever its version or model).</summary>
    public static bool LooksLikeKbs(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("format", out var f) && f.ValueKind == JsonValueKind.String && f.GetString() == FormatId;
        }
        catch (JsonException) { return false; }
    }

    /// <summary>The keyboard model a .kbs file is for. Throws <see cref="FormatException"/> with a message for the user.</summary>
    public static KeyboardModel ReadModel(string json)
    {
        using var doc = Parse(json);
        return Envelope(doc.RootElement).Model;
    }

    public static KeyboardBackup ReadH83(string json)
    {
        var b = ReadPayload<KeyboardBackup>(json, KeyboardModel.H83Pro, out var created);
        if (b.Problem() is { } problem) throw Invalid(problem);
        b.CreatedAt ??= created;
        return b;
    }

    public static Ak992Backup ReadAk992(string json)
    {
        var b = ReadPayload<Ak992Backup>(json, KeyboardModel.Ak992, out var created);
        if (b.Problem() is { } problem) throw Invalid(problem);
        b.CreatedAt ??= created;
        return b;
    }

    private static T ReadPayload<T>(string json, KeyboardModel expected, out DateTime? created) where T : class
    {
        using var doc = Parse(json);
        var (model, payload, when) = Envelope(doc.RootElement);
        if (model != expected)
            throw new FormatException(L.T($"Este archivo es un respaldo de {ModelName(model)}, no de {ModelName(expected)}. Conecta ese teclado para importarlo.",
                $"This file is a backup of the {ModelName(model)}, not of the {ModelName(expected)}. Connect that keyboard to import it."));
        created = when;
        try
        {
            return payload.Deserialize<T>(KeyboardSession.JsonOptions) ?? throw Invalid(L.T("contenido vacío", "empty content"));
        }
        catch (JsonException) { throw Invalid(L.T("contenido con datos no válidos", "content with invalid data")); }
    }

    private static JsonDocument Parse(string json)
    {
        if (json.Length > MaxBytes) throw Invalid(L.T("archivo demasiado grande", "file too large"));
        try { return JsonDocument.Parse(json); }
        catch (JsonException) { throw Invalid(L.T("no es JSON", "not JSON")); }
    }

    private static (KeyboardModel Model, JsonElement Payload, DateTime? Created) Envelope(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("format", out var f) || f.ValueKind != JsonValueKind.String || f.GetString() != FormatId)
            throw Invalid(L.T("no es un archivo .kbs de KBStudio", "not a KBStudio .kbs file"));
        if (!root.TryGetProperty("formatVersion", out var v) || !v.TryGetInt32(out int version) || version < 1)
            throw Invalid(L.T("versión de formato ausente", "format version missing"));
        if (version > FormatVersion)
            throw new FormatException(L.T($"El archivo usa la versión {version} del formato y esta versión de KBStudio solo entiende hasta la {FormatVersion}. Actualiza KBStudio.",
                $"The file uses format version {version} and this KBStudio only understands up to version {FormatVersion}. Update KBStudio."));
        if (!root.TryGetProperty("model", out var m) || m.ValueKind != JsonValueKind.String)
            throw Invalid(L.T("modelo de teclado ausente", "keyboard model missing"));
        KeyboardModel model = m.GetString() switch
        {
            "h83pro" => KeyboardModel.H83Pro,
            "ak992" => KeyboardModel.Ak992,
            var other => throw new FormatException(L.T($"El archivo es para un teclado que KBStudio no conoce («{other}»).", $"The file is for a keyboard KBStudio does not know (“{other}”).")),
        };
        if (!root.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object)
            throw Invalid(L.T("falta el contenido del respaldo", "the backup content is missing"));
        DateTime? created = root.TryGetProperty("created", out var c) && c.ValueKind == JsonValueKind.String && c.TryGetDateTime(out var d) ? d : null;
        return (model, payload, created);
    }

    private static FormatException Invalid(string reason) =>
        new(L.T($"El archivo no es un respaldo válido: {reason}.", $"The file is not a valid backup: {reason}."));
}
