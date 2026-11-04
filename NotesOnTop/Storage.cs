using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NotesOnTop;

/// <summary>Cada nota é um JSON em %AppData%\NotesOnTop\notes. Notas excluídas vão para "deleted".</summary>
static class Storage
{
    public static readonly string Root =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NotesOnTop");

    static string NotesDir => Path.Combine(Root, "notes");
    static string TrashDir => Path.Combine(Root, "deleted");
    static string SettingsPath => Path.Combine(Root, "settings.json");

    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static bool IsFirstRun => !File.Exists(SettingsPath);

    public static List<NoteData> LoadNotes()
    {
        Directory.CreateDirectory(NotesDir);
        var notes = new List<NoteData>();
        foreach (var file in Directory.EnumerateFiles(NotesDir, "*.json"))
        {
            try
            {
                var note = JsonSerializer.Deserialize<NoteData>(File.ReadAllText(file), Json);
                if (note != null) notes.Add(note);
            }
            catch (Exception ex)
            {
                Log.Error($"Falha ao ler {file}", ex);
            }
        }
        return notes.OrderBy(n => n.Created).ToList();
    }

    public static void SaveNote(NoteData note) =>
        WriteAtomic(Path.Combine(NotesDir, note.Id + ".json"), JsonSerializer.Serialize(note, Json));

    public static void DeleteNote(string id)
    {
        var source = Path.Combine(NotesDir, id + ".json");
        if (!File.Exists(source)) return;
        Directory.CreateDirectory(TrashDir);
        var stamp = $"{DateTime.Now:yyyyMMdd-HHmmss}";
        File.Move(source, Path.Combine(TrashDir, $"{id}_{stamp}.json"), true);
        try { ImageStore.MoveToTrash(id, TrashDir, stamp); }
        catch (Exception ex) { Log.Error($"Falha ao mover imagens da nota {id}", ex); }
    }

    public static AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), Json) ?? new();
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao ler configurações", ex);
        }
        return new AppSettings();
    }

    public static void SaveSettings(AppSettings settings) =>
        WriteAtomic(SettingsPath, JsonSerializer.Serialize(settings, Json));

    static void WriteAtomic(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content);
        File.Move(tmp, path, true);
    }
}

/// <summary>Registro em %AppData%\NotesOnTop\app.log, limitado a ~512 KB (o anterior vira app.old.log).</summary>
static class Log
{
    const long MaxBytes = 512 * 1024;
    static string LogPath => Path.Combine(Storage.Root, "app.log");

    public static void Info(string message) => Write("INFO ", message);

    public static void Error(string message, Exception? ex = null) => Write("ERRO ", $"{message} {ex}");

    static void Write(string level, string message)
    {
        try
        {
            Directory.CreateDirectory(Storage.Root);
            var file = new FileInfo(LogPath);
            if (file.Exists && file.Length > MaxBytes)
                File.Move(LogPath, Path.Combine(Storage.Root, "app.old.log"), true);
            File.AppendAllText(LogPath, $"{DateTime.Now:s} {level}{message}{Environment.NewLine}");
        }
        catch { }
    }
}
