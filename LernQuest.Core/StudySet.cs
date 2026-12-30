namespace LernQuest.Core;

public sealed class StudyTopic
{
    public string Name { get; set; } = "";
    public string Goal { get; set; } = "";
    /// <summary>3 = sehr wichtig, 1 = Randthema, 0 = gehört nicht zum Stoff.</summary>
    public int Priority { get; set; } = 2;
    public List<string> Facts { get; set; } = [];
}

public sealed record StudyDay(DateOnly Date, List<string> Topics, bool Review = false);

/// <param name="Own">Selbst angelegt oder geändert. Bleibt erhalten, wenn die KI einen neuen Lernplan macht.</param>
public sealed record StudyCard(Card Card, string Topic, string Source, bool Own = false);

/// <summary>Alles, was zu einer Arbeit gelernt wird: Unterlagen, Lernplan und Karten.</summary>
public sealed class StudySet
{
    private const int MinCards = 8;

    public Guid ExamId { get; set; }
    public string Focus { get; set; } = "";
    public List<Material> Materials { get; set; } = [];
    public List<StudyTopic> Topics { get; set; } = [];
    public List<StudyDay> Days { get; set; } = [];
    public List<StudyCard> Cards { get; set; } = [];
    /// <summary>Termin, für den der Plan gerechnet wurde.</summary>
    public DateOnly PlannedFor { get; set; }
    public string CreatedWith { get; set; } = "";

    /// <summary>Fügt eine Karte hinzu oder ersetzt die mit derselben Id und passt den Plan an, wenn sich die Themen ändern.</summary>
    public void SaveCard(StudyCard card, DateOnly today, DateOnly exam)
    {
        var topic = Topics.FirstOrDefault(t => string.Equals(t.Name, card.Topic, StringComparison.CurrentCultureIgnoreCase));
        if (topic is null) Topics.Add(topic = new StudyTopic { Name = card.Topic });
        card = card with { Topic = topic.Name, Card = card.Card with { Subject = topic.Name } };
        var i = Cards.FindIndex(c => c.Card.Id == card.Card.Id);
        if (i < 0) Cards.Add(card); else Cards[i] = card;
        Replan(today, exam);
    }

    public void RemoveCard(string id, DateOnly today, DateOnly exam) => RemoveCards(new HashSet<string> { id }, today, exam);

    /// <summary>Löscht mehrere Karten auf einmal und gibt die Themen zurück, die dadurch ganz wegfallen.</summary>
    public List<string> RemoveCards(IReadOnlySet<string> ids, DateOnly today, DateOnly exam)
    {
        var before = Topics.Select(t => t.Name).ToList();
        Cards.RemoveAll(c => ids.Contains(c.Card.Id));
        Replan(today, exam);
        return [.. before.Where(n => Topics.All(t => t.Name != n))];
    }

    public void MoveCards(IReadOnlySet<string> ids, string topic, DateOnly today, DateOnly exam)
    {
        foreach (var c in Cards.Where(c => ids.Contains(c.Card.Id)).ToList()) SaveCard(c with { Topic = topic }, today, exam);
    }

    /// <summary>Ändert ein Thema samt seinen Karten und Lerntagen. False, wenn es den neuen Namen schon gibt.</summary>
    public bool EditTopic(StudyTopic topic, string name, string goal, int priority, DateOnly today, DateOnly exam)
    {
        if (Topics.Any(t => t != topic && string.Equals(t.Name, name, StringComparison.CurrentCultureIgnoreCase))) return false;
        var old = topic.Name;
        Cards = [.. Cards.Select(c => c.Topic == old ? c with { Topic = name, Card = c.Card with { Subject = name } } : c)];
        Days = [.. Days.Select(d => d with { Topics = [.. d.Topics.Select(t => t == old ? name : t)] })];
        var moved = topic.Priority != priority;
        (topic.Name, topic.Goal, topic.Priority) = (name, goal, priority);
        if (moved)
        {
            Topics = [.. Topics.OrderByDescending(t => t.Priority)];
            (Days, PlannedFor) = (Schedule(Topics, today, exam), exam);
        }
        return true;
    }

    /// <summary>Übernimmt selbst angelegte Karten in einen neuen Lernplan.</summary>
    public void KeepOwnCards(StudySet old, DateOnly today, DateOnly exam)
    {
        foreach (var c in old.Cards.Where(c => c.Own)) SaveCard(c, today, exam);
    }

    private void Replan(DateOnly today, DateOnly exam)
    {
        Topics.RemoveAll(t => Cards.All(c => c.Topic != t.Name));
        PlannedFor = exam;
        var planned = Days.Where(d => !d.Review).SelectMany(d => d.Topics).ToHashSet();
        // Der Plan bleibt stehen, solange sich an den Themen nichts ändert.
        if (!planned.SetEquals(Topics.Where(t => t.Priority > 0).Select(t => t.Name))) Days = Schedule(Topics, today, exam);
    }

    /// <summary>Karten zu den Themen, die laut Plan bis heute dran waren. Reicht das nicht, kommt das nächste Thema dazu.</summary>
    public List<Card> CardsFor(DateOnly today)
    {
        var order = Days.Where(d => !d.Review).SelectMany(d => d.Topics.Select(t => (d.Date, Topic: t))).ToList();
        var result = new List<Card>();
        foreach (var (date, topic) in order)
        {
            if (date > today && result.Count >= MinCards) break;
            result.AddRange(Cards.Where(c => c.Topic == topic).Select(c => c.Card));
        }
        return result.Count > 0 ? result : [.. Cards.Select(c => c.Card)];
    }

    /// <summary>Anteil der Fragen, die mindestens zweimal in Folge richtig waren.</summary>
    public double? Mastery(string topic, ProgressState progress)
    {
        var questions = Cards.Where(c => c.Topic == topic && c.Card.IsQuestion).ToList();
        return questions.Count == 0 ? null
            : (double)questions.Count(c => progress.Cards.TryGetValue(c.Card.Id, out var p) && p.Box >= 2) / questions.Count;
    }

    /// <summary>Anteil aller Fragen, die schon sitzen.</summary>
    public double Mastery(ProgressState progress)
    {
        var questions = Cards.Count(c => c.Card.IsQuestion);
        return questions == 0 ? 0 : (double)Cards.Count(c => c.Card.IsQuestion && progress.Cards.TryGetValue(c.Card.Id, out var p) && p.Box >= 2) / questions;
    }

    /// <summary>Themen, die heute laut Plan dran sind, sonst die zuletzt geplanten.</summary>
    public IReadOnlyList<string> TopicsToday(DateOnly today) =>
        (Days.LastOrDefault(d => d.Date <= today) ?? Days.FirstOrDefault())?.Topics ?? [];

    /// <summary>Verteilt die Themen auf die Tage bis zur Arbeit, Wichtiges zuerst.</summary>
    public static List<StudyDay> Schedule(IEnumerable<StudyTopic> topics, DateOnly today, DateOnly exam)
    {
        var names = topics.Where(t => t.Priority > 0).OrderByDescending(t => t.Priority).Select(t => t.Name).ToList();
        if (names.Count == 0) return [];
        var total = Math.Max(1, exam.DayNumber - today.DayNumber);
        // Ab drei Tagen bleibt der letzte Tag zum Wiederholen frei.
        var learn = total >= 3 ? total - 1 : total;
        var days = names.Select((name, i) => (name, day: i * learn / names.Count))
            .GroupBy(x => x.day).Select(g => new StudyDay(today.AddDays(g.Key), [.. g.Select(x => x.name)])).ToList();
        if (total >= 3) days.Add(new StudyDay(today.AddDays(total - 1), [.. names], Review: true));
        return days;
    }
}
