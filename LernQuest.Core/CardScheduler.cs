namespace LernQuest.Core;

public sealed class CardProgress
{
    public int Box { get; set; }
    /// <summary>Nummer des Pop-ups, ab dem die Karte wieder dran ist.</summary>
    public int DueAt { get; set; }
    public int Correct { get; set; }
    public int Wrong { get; set; }
}

public sealed class DayStats
{
    public int Correct { get; set; }
    public int Wrong { get; set; }
    public int Total => Correct + Wrong;
}

public sealed class ProgressState
{
    /// <summary>Anzahl der bisher abgeschlossenen Pop-ups.</summary>
    public int Step { get; set; }
    public string? LastCardId { get; set; }
    public Dictionary<string, CardProgress> Cards { get; set; } = [];
    /// <summary>Beantwortete Fragen pro Tag, für die Statistik.</summary>
    public Dictionary<DateOnly, DayStats> Days { get; set; } = [];
}

/// <summary>Wählt die nächste Karte. Falsche kommen bald wieder, gekonnte immer seltener.</summary>
public sealed class CardScheduler(IReadOnlyList<Card> cards, ProgressState state, Random random)
{
    private const int WrongGap = 3;
    private const int InfoGap = 12;
    private const int MaxBox = 5;

    public ProgressState State => state;

    public Card? Next()
    {
        // Nie zweimal dieselbe Karte hintereinander, außer es gibt nur eine.
        var pool = cards.Where(c => c.Id != state.LastCardId).ToList();
        if (pool.Count == 0) return cards.FirstOrDefault();

        var due = pool.Where(c => Seen(c) is { } p && p.DueAt <= state.Step).ToList();
        if (due.Count > 0) return due.MinBy(c => state.Cards[c.Id].DueAt);

        var fresh = pool.Where(c => Seen(c) is null).ToList();
        if (fresh.Count > 0) return fresh[random.Next(fresh.Count)];

        return pool.MinBy(c => state.Cards[c.Id].DueAt);
    }

    public void RecordAnswer(Card card, bool correct, DateOnly? today = null)
    {
        var p = Begin(card);
        var date = today ?? DateOnly.FromDateTime(DateTime.Now);
        if (!state.Days.TryGetValue(date, out var day)) state.Days[date] = day = new DayStats();
        if (correct) day.Correct++; else day.Wrong++;
        if (correct)
        {
            p.Correct++;
            p.Box = Math.Min(p.Box + 1, MaxBox);
            p.DueAt = state.Step + 4 * (1 << p.Box);
        }
        else
        {
            p.Wrong++;
            p.Box = 0;
            p.DueAt = state.Step + WrongGap;
        }
    }

    public void RecordInfo(Card card) => Begin(card).DueAt = state.Step + InfoGap;

    private CardProgress? Seen(Card c) => state.Cards.GetValueOrDefault(c.Id);

    private CardProgress Begin(Card card)
    {
        state.Step++;
        state.LastCardId = card.Id;
        if (!state.Cards.TryGetValue(card.Id, out var p))
            state.Cards[card.Id] = p = new CardProgress();
        return p;
    }
}
