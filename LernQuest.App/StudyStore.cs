using LernQuest.Core;

namespace LernQuest.App;

/// <summary>Speichert je Arbeit eine Datei mit Unterlagen, Lernplan und Karten.</summary>
public sealed class StudyStore
{
    private readonly Dictionary<Guid, StudySet> _cache = [];
    public event Action? Changed;

    private static string File(Guid examId) => $"lernen/{examId:N}.json";

    private static string PictureFolder(Guid examId) => $"lernen/{examId:N}";

    public bool Has(Guid examId) => _cache.ContainsKey(examId) || Storage.Exists(File(examId));

    public StudySet? Load(Guid examId)
    {
        if (_cache.TryGetValue(examId, out var set)) return set;
        return Storage.Exists(File(examId)) ? _cache[examId] = Storage.Load<StudySet>(File(examId)) : null;
    }

    public void Save(StudySet set)
    {
        Storage.Save(File(set.ExamId), set);
        _cache[set.ExamId] = set;
        DeletePictures(set.ExamId, [.. set.Materials.SelectMany(m => m.Pictures), .. set.Cards.Select(c => c.Card.Image).OfType<string>()]);
        Changed?.Invoke();
    }

    /// <summary>Speichert ein Bild. Erst danach die Arbeit speichern, denn dabei wird Unbenutztes aufgeräumt.</summary>
    public static string SavePicture(Guid examId, byte[] png)
    {
        var name = $"{PictureFolder(examId)}/{Guid.NewGuid():N}.png";
        Storage.SaveBytes(name, png);
        return name;
    }

    private static void DeletePictures(Guid examId, HashSet<string> keep)
    {
        foreach (var name in Storage.Files(PictureFolder(examId)).Where(n => !keep.Contains(n)))
            try { Storage.Delete(name); }
            catch (System.IO.IOException) { } // beim nächsten Speichern wieder
    }

    public void Delete(Guid examId)
    {
        DeletePictures(examId, []);
        _cache.Remove(examId);
        if (Storage.Exists(File(examId))) Storage.Delete(File(examId));
    }
}
