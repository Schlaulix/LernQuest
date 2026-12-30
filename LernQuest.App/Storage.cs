using System.IO;
using System.Text.Json;
using System.Windows.Input;
using LernQuest.Core;

namespace LernQuest.App;

public enum Theme { System, Hell, Dunkel }

public enum Corner { ObenRechts, ObenLinks, UntenRechts, UntenLinks }

public sealed class AppSettings
{
    public int MinMinutes { get; set; } = 3;
    public int MaxMinutes { get; set; } = 15;
    public Corner Corner { get; set; } = Corner.ObenRechts;
    public Theme Theme { get; set; } = Theme.System;
    public Key[] AnswerKeys { get; set; } = DefaultAnswerKeys;
    public Key ContinueKey { get; set; } = Key.F10;
    /// <summary>Arbeit, deren Karten als Pop-up kommen. Leer = Testfragen.</summary>
    public Guid? StudyExamId { get; set; }
    /// <summary>Alle Karten der Arbeit statt nur der Themen, die laut Lernplan bis heute dran sind.</summary>
    public bool WholeMaterial { get; set; }
    public bool Reminders { get; set; } = true;
    /// <summary>So viele Tage vor einer Arbeit beginnen die Erinnerungen.</summary>
    public int LeadDays { get; set; } = 10;
    /// <summary>Beim Start mit Windows laufen die Pop-ups gleich mit.</summary>
    public bool StartPopups { get; set; } = true;
    public bool CloseToTray { get; set; } = true;
    public bool TrayHintShown { get; set; }

    public static Key[] DefaultAnswerKeys => [Key.F6, Key.F7, Key.F8, Key.F9];

    public void Repair()
    {
        LeadDays = Math.Clamp(LeadDays, 1, 60);
        MinMinutes = Math.Clamp(MinMinutes, 1, 120);
        MaxMinutes = Math.Clamp(MaxMinutes, MinMinutes, 120);
        if (AnswerKeys is not { Length: Card.MaxOptions } ||
            AnswerKeys.Append(ContinueKey).Distinct().Count() != Card.MaxOptions + 1)
        {
            AnswerKeys = DefaultAnswerKeys;
            ContinueKey = Key.F10;
        }
    }
}

public static class Storage
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    // LERNQUEST_DATA erlaubt Tests, ohne den echten Lernstand anzufassen.
    private static readonly string Folder =
        Environment.GetEnvironmentVariable("LERNQUEST_DATA") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LernQuest");

    public static T Load<T>(string name) where T : new()
    {
        var path = Path.Combine(Folder, name);
        if (!File.Exists(path)) return new T();
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) ?? new T();
        }
        catch (JsonException)
        {
            // Beschädigte Datei aufheben statt sie beim nächsten Speichern zu überschreiben.
            File.Copy(path, path + ".defekt", overwrite: true);
            return new T();
        }
    }

    public static void Save<T>(string name, T value)
    {
        var path = Path.Combine(Folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value, Json));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    public static bool Exists(string name) => File.Exists(Path.Combine(Folder, name));

    public static byte[] LoadBytes(string name) => File.ReadAllBytes(Path.Combine(Folder, name));

    public static void SaveBytes(string name, byte[] data)
    {
        var path = Path.Combine(Folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, data);
    }

    /// <summary>Dateinamen in einem Unterordner, relativ zum Datenordner.</summary>
    public static List<string> Files(string folder)
    {
        var path = Path.Combine(Folder, folder);
        return Directory.Exists(path) ? [.. Directory.GetFiles(path).Select(f => $"{folder}/{Path.GetFileName(f)}")] : [];
    }

    public static void Delete(string name) => File.Delete(Path.Combine(Folder, name));

    public static List<Card> LoadCards()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "testfragen.json");
        var cards = JsonSerializer.Deserialize<List<Card>>(File.ReadAllText(path), Json) ?? [];
        if (cards.FirstOrDefault(c => !c.IsValid) is { } bad)
            throw new InvalidDataException($"Karte „{bad.Id}“ in testfragen.json ist ungültig.");
        return cards;
    }
}
