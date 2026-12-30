namespace LernQuest.Core;

public enum SuggestionKind { Lernen, KartenFehlen }

/// <summary>Womit man heute am besten weitermacht.</summary>
public sealed record Suggestion(Exam Exam, SuggestionKind Kind, int Days, IReadOnlyList<string> Topics, double Mastery);

public static class Reminders
{
    private const int MissingEvery = 3, UrgentDays = 3;

    /// <summary>
    /// Kommende Arbeiten, das Dringendste zuerst. Dringend heißt: bald und noch wenig gekonnt.
    /// Ohne Karten zählt eine Arbeit erst, wenn sie höchstens leadDays entfernt ist.
    /// </summary>
    public static List<Suggestion> Suggest(SchoolData data, Func<Guid, StudySet?> study, ProgressState progress, DateOnly today, int leadDays) =>
        [.. data.Exams.Where(e => e.Date >= today && data.ResultOf(e) is null).Select(e =>
            {
                var set = study(e.Id);
                return set is { Cards.Count: > 0 }
                    ? new Suggestion(e, SuggestionKind.Lernen, e.DaysUntil(today), set.TopicsToday(today), set.Mastery(progress))
                    : new Suggestion(e, SuggestionKind.KartenFehlen, e.DaysUntil(today), [], 0);
            })
            .Where(s => s.Kind == SuggestionKind.Lernen || s.Days <= leadDays)
            .OrderByDescending(s => (1.2 - s.Mastery) / (s.Days + 1)).ThenBy(s => s.Exam.Date)];

    /// <summary>
    /// Was heute gemeldet wird. Jede Arbeit höchstens einmal am Tag, fehlende Karten nur alle drei Tage,
    /// in den letzten Tagen vor der Arbeit täglich.
    /// </summary>
    public static List<Suggestion> Due(IEnumerable<Suggestion> suggestions, IReadOnlyDictionary<Guid, DateOnly> lastShown, DateOnly today, int leadDays) =>
        [.. suggestions.Where(s => s.Days <= leadDays).Where(s =>
            !lastShown.TryGetValue(s.Exam.Id, out var last) || last > today ||
            today.DayNumber - last.DayNumber >= (s.Kind == SuggestionKind.KartenFehlen && s.Days > UrgentDays ? MissingEvery : 1))];
}

public sealed record WeakCard(StudyCard Card, int Wrong);

public static class Statistics
{
    /// <summary>Lückenlose Tage bis heute, auch solche ohne Antworten.</summary>
    public static List<(DateOnly Date, DayStats Stats)> LastDays(ProgressState progress, DateOnly today, int count) =>
        [.. Enumerable.Range(0, count).Select(i => today.AddDays(i - count + 1))
            .Select(d => (d, progress.Days.GetValueOrDefault(d) ?? new DayStats()))];

    /// <summary>Fragen, die schon falsch waren und noch nicht sitzen.</summary>
    public static List<WeakCard> Weakest(IEnumerable<StudyCard> cards, ProgressState progress, int count) =>
        [.. cards.Where(c => c.Card.IsQuestion && progress.Cards.TryGetValue(c.Card.Id, out var p) && p.Wrong > 0 && p.Box < 2)
            .Select(c => new WeakCard(c, progress.Cards[c.Card.Id].Wrong)).OrderByDescending(w => w.Wrong).Take(count)];
}
