using System.IO;
using System.Text.Json;

namespace DynamicIsland.Services;

public sealed class NoteTodo
{
    public string Text { get; set; } = "";
    public bool Done { get; set; }
}

public sealed class Note
{
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string Folder { get; set; } = "Chung";
    public List<string> Images { get; set; } = [];
    public List<NoteTodo> Todos { get; set; } = [];
    public DateTime? ReminderAt { get; set; }
    public DateTime Created { get; set; } = DateTime.Now;
}

/// <summary>Quick notes, kept in %APPDATA%\DynamicIsland\notes.json.</summary>
public static class NotesStore
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DynamicIsland", "notes.json");

    public static string ImagesDir
    {
        get
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DynamicIsland", "note-images");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static List<Note> Notes { get; } = Load();

    private static List<Note> Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<List<Note>>(File.ReadAllText(FilePath)) ?? [];
        }
        catch (Exception ex) { Log.Write("notes: read: " + ex.GetType().Name + ": " + ex.Message); }
        return [];
    }

    public static void Save()
    {
        if (Settings.ReadOnly) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Notes, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) { Log.Write("notes: save: " + ex.GetType().Name + ": " + ex.Message); }
    }
}
