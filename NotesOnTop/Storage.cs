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
    /// <summary>Pasta dos dados. Os testes trocam por uma pasta temporária (<see cref="UseRootForTests"/>).</summary>
    public static string Root { get; private set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NotesOnTop");

    internal static void UseRootForTests(string root) => Root = root;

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

    // ---------- lixeira ----------
    // deleted\{id}_{yyyyMMdd-HHmmss}.json e, se a nota tinha imagens, deleted\images\{id}_{carimbo}\

    public sealed record TrashItem(NoteData Note, string File, DateTime DeletedAt);

    public static List<TrashItem> LoadTrash()
    {
        var items = new List<TrashItem>();
        if (!Directory.Exists(TrashDir)) return items;
        foreach (var file in Directory.EnumerateFiles(TrashDir, "*.json"))
        {
            try
            {
                var note = JsonSerializer.Deserialize<NoteData>(File.ReadAllText(file), Json);
                if (note == null) continue;
                var stamp = Path.GetFileNameWithoutExtension(file).Split('_').LastOrDefault() ?? "";
                var deletedAt = DateTime.TryParseExact(stamp, "yyyyMMdd-HHmmss", null, System.Globalization.DateTimeStyles.None, out var d)
                    ? d : File.GetLastWriteTime(file);
                items.Add(new TrashItem(note, file, deletedAt));
            }
            catch (Exception ex) { Log.Error($"Falha ao ler {file} da lixeira", ex); }
        }
        return items.OrderByDescending(i => i.DeletedAt).ToList();
    }

    /// <summary>Devolve a nota (e suas imagens) da lixeira para as notas. A nota volta aberta.</summary>
    public static NoteData RestoreFromTrash(TrashItem item)
    {
        var note = item.Note;
        if (File.Exists(Path.Combine(NotesDir, note.Id + ".json")))
            note.Id = Guid.NewGuid().ToString("N"); // já existe uma nota com esse id: restaura como nova
        var images = TrashImagesDir(item.File);
        if (Directory.Exists(images))
        {
            var target = Path.Combine(ImageStore.Root, note.Id);
            if (!Directory.Exists(target))
            {
                Directory.CreateDirectory(ImageStore.Root);
                Directory.Move(images, target);
            }
            var oldId = Path.GetFileNameWithoutExtension(item.File).Split('_')[0];
            if (oldId != note.Id) note.Content = note.Content.Replace($"\"{oldId}/", $"\"{note.Id}/");
        }
        note.Closed = false;
        note.Modified = DateTime.Now;
        SaveNote(note);
        File.Delete(item.File);
        return note;
    }

    /// <summary>Exclui de vez (nota e imagens).</summary>
    public static void Purge(TrashItem item)
    {
        var images = TrashImagesDir(item.File);
        if (Directory.Exists(images)) Directory.Delete(images, true);
        if (File.Exists(item.File)) File.Delete(item.File);
    }

    static string TrashImagesDir(string trashFile) =>
        Path.Combine(TrashDir, "images", Path.GetFileNameWithoutExtension(trashFile));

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
