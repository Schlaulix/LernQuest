using System.Text.Json;
using LernQuest.Core;

namespace LernQuest.App;

/// <summary>Verbindung zu WebUntis. Link und Stundenplan liegen nur verschlüsselt auf der Festplatte.</summary>
public sealed class UntisService : IDisposable
{
    private const string FileName = "untis.json";
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(1), RetryAfter = TimeSpan.FromMinutes(5);

    private sealed class Saved
    {
        /// <summary>Beides verschlüsselt, nur dieses Windows-Konto kann es lesen.</summary>
        public string LinkProtected { get; set; } = "";
        public string LessonsProtected { get; set; } = "";
        public DateTime? UpdatedAt { get; set; }
    }

    private Saved _saved = Storage.Load<Saved>(FileName);
    private CancellationTokenSource _cancel = new();
    private DateTime _lastTry;

    /// <summary>Austauschbar, damit Tests ohne Internet laufen.</summary>
    public static Func<UntisClient> Create { get; set; } = () => new();

    public List<Lesson> Lessons { get; private set; } = [];
    public bool Busy { get; private set; }
    public string Error { get; private set; } = "";
    public DateTime? UpdatedAt => _saved.UpdatedAt;
    public bool Connected { get; private set; }
    public event Action? Changed;

    public UntisService()
    {
        Connected = AiSettings.Unprotect(_saved.LinkProtected) != "";
        if (!Connected) return;
        try { Lessons = JsonSerializer.Deserialize<List<Lesson>>(AiSettings.Unprotect(_saved.LessonsProtected)) ?? []; }
        catch (JsonException) { _saved.UpdatedAt = null; } // wird neu geladen
    }

    /// <summary>Speichert den Link erst, wenn er wirklich einen Kalender liefert.</summary>
    public Task ConnectAsync(string link) => LoadAsync(link);

    public Task RefreshAsync(bool force = false)
    {
        var now = DateTime.UtcNow;
        if (!Connected || Busy || !force && (now - _saved.UpdatedAt < MaxAge || now - _lastTry < RetryAfter)) return Task.CompletedTask;
        return LoadAsync(AiSettings.Unprotect(_saved.LinkProtected));
    }

    private async Task LoadAsync(string link)
    {
        if (Busy) return;
        var ct = _cancel.Token;
        (Busy, Error, _lastTry) = (true, "", DateTime.UtcNow);
        Changed?.Invoke();
        try
        {
            using var client = Create();
            var lessons = await client.LoadAsync(link, ct);
            if (ct.IsCancellationRequested) return; // inzwischen getrennt
            _saved = new()
            {
                LinkProtected = AiSettings.Protect(link.Trim()), UpdatedAt = DateTime.UtcNow,
                LessonsProtected = AiSettings.Protect(JsonSerializer.Serialize(lessons))
            };
            Storage.Save(FileName, _saved);
            (Lessons, Connected) = (lessons, true);
        }
        catch (UntisException ex) { if (!ct.IsCancellationRequested) Error = ex.Message; }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            Error = "Der Stundenplan konnte nicht auf dem PC gespeichert werden.";
        }
        finally
        {
            if (!ct.IsCancellationRequested) { Busy = false; Changed?.Invoke(); }
        }
    }

    /// <summary>Löscht Link und Stundenplan von diesem PC. Eigene Fächer und Arbeiten bleiben.</summary>
    public void Disconnect()
    {
        _cancel.Cancel();
        _cancel = new();
        foreach (var name in new[] { FileName, FileName + ".tmp", FileName + ".defekt" }) if (Storage.Exists(name)) Storage.Delete(name);
        (_saved, Lessons, Connected, Busy, Error) = (new(), [], false, false, "");
        Changed?.Invoke();
    }

    public void Dispose() => _cancel.Cancel();
}
