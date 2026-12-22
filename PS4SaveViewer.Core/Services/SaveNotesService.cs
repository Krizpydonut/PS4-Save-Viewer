using System.Text.Json;
using PS4SaveViewer.Core.Models;

namespace PS4SaveViewer.Core.Services;

public sealed class SaveNotesService
{
    private readonly string _notesFilePath;
    private Dictionary<string, string> _notes = new(StringComparer.OrdinalIgnoreCase);

    public SaveNotesService(string? dataDirectory = null)
    {
        string dir = dataDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PS4SaveViewer");
        Directory.CreateDirectory(dir);
        _notesFilePath = Path.Combine(dir, "notes.json");
        Load();
    }

    public static string BuildKey(SaveItem save)
    {
        if (!string.IsNullOrWhiteSpace(save.TitleId) &&
            !string.Equals(save.TitleId, "UNKNOWN", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(save.SaveDirectoryName))
        {
            return $"{save.TitleId.ToUpperInvariant()}|{save.SaveDirectoryName}";
        }
        return save.Id;
    }

    public string GetNote(SaveItem save)
    {
        string key = BuildKey(save);
        if (_notes.TryGetValue(key, out string? note))
            return note;
        if (_notes.TryGetValue(save.Id, out string? fallback))
            return fallback;
        return string.Empty;
    }

    public void SetNote(SaveItem save, string? note)
    {
        string key = BuildKey(save);
        string trimmed = note?.Trim() ?? string.Empty;

        if (string.IsNullOrEmpty(trimmed))
        {
            _notes.Remove(key);
            _notes.Remove(save.Id);
        }
        else
        {
            _notes[key] = trimmed;
        }

        Persist();
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_notesFilePath)) return;
            var loaded = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_notesFilePath));
            if (loaded is not null)
                _notes = new Dictionary<string, string>(loaded, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            _notes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void Persist()
    {
        try
        {
            string json = JsonSerializer.Serialize(_notes, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_notesFilePath, json);
        }
        catch
        {
            // Ignore write errors
        }
    }
}
