using System.Windows.Threading;
using LernQuest.Core;

namespace LernQuest.App;

/// <summary>Meldet anstehende Arbeiten beim Start und danach stündlich, falls ein neuer Tag begonnen hat.</summary>
public sealed class ReminderService : IDisposable
{
    private const string FileName = "erinnerungen.json";
    private readonly SchoolStore _store;
    private readonly PopupView _popups;
    private readonly Action<string, string, Guid> _notify;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromHours(1) };

    public ReminderService(SchoolStore store, PopupView popups, Action<string, string, Guid> notify)
    {
        (_store, _popups, _notify) = (store, popups, notify);
        _timer.Tick += (_, _) => Check();
        _timer.Start();
    }

    public void Check()
    {
        var settings = _popups.Settings;
        if (!settings.Reminders) return;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var shown = Storage.Load<Dictionary<Guid, DateOnly>>(FileName);
        var due = Reminders.Due(_popups.Suggestions(), shown, today, settings.LeadDays);
        if (due.Count == 0) return;

        var first = due[0];
        var more = due.Count == 1 ? "" : due.Count == 2 ? " Dazu kommt eine weitere Arbeit." : $" Dazu kommen {due.Count - 1} weitere Arbeiten.";
        _notify($"{_store.NameOf(first.Exam)} {Ui.DaysText(first.Days)}", Describe(first) + more, first.Exam.Id);

        foreach (var s in due) shown[s.Exam.Id] = today;
        foreach (var id in shown.Keys.Where(id => _store.Data.Exams.All(e => e.Id != id)).ToList()) shown.Remove(id);
        Storage.Save(FileName, shown);
    }

    public static string Describe(Suggestion s) => s.Kind == SuggestionKind.KartenFehlen
        ? "Dazu fehlen noch Karten oder Unterlagen."
        : s.Mastery >= 1 ? "Alles sitzt. Wiederhol es noch einmal."
        : s.Topics.Count == 0 ? "Zeit zu lernen."
        : "Heute dran: " + string.Join(", ", s.Topics.Take(3)) + (s.Topics.Count > 3 ? " und mehr." : ".");

    public void Dispose() => _timer.Stop();
}
