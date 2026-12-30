using System.Text.Json;
using LernQuest.Core;

namespace LernQuest.Tests;

public class ReminderTests
{
    private static readonly DateOnly Today = new(2027, 1, 10);
    private static StudyCard C(string id, string topic, bool own = true) => new(new Card(id, topic, "Frage " + id, ["a", "b"]), topic, "", own);

    private static (SchoolData, Dictionary<Guid, StudySet>) World(params (int Days, bool Cards)[] exams)
    {
        var data = new SchoolData();
        var sets = new Dictionary<Guid, StudySet>();
        foreach (var (days, cards) in exams)
        {
            var e = new Exam { Date = Today.AddDays(days), Title = days.ToString() };
            data.SaveExam(e);
            if (!cards) continue;
            sets[e.Id] = new StudySet { ExamId = e.Id };
            sets[e.Id].SaveCard(C("k" + days, "T"), Today, e.Date);
        }
        return (data, sets);
    }

    private static List<Suggestion> Suggest((SchoolData D, Dictionary<Guid, StudySet> S) w, ProgressState? p = null) =>
        Reminders.Suggest(w.D, id => w.S.GetValueOrDefault(id), p ?? new(), Today, 10);

    [Fact]
    public void SuggestsUpcomingExamsMostUrgentFirst()
    {
        var w = World((-1, true), (9, false), (30, false), (2, true), (20, true));
        Assert.Equal([2, 9, 20], Suggest(w).Select(s => s.Days)); // vorbei und weit weg ohne Karten fehlt
        Assert.Equal(SuggestionKind.KartenFehlen, Suggest(w)[1].Kind);

        // Was schon sitzt, rückt nach hinten
        w = World((4, true), (5, true));
        Assert.Equal(5, Suggest(w, new ProgressState { Cards = { ["k4"] = new() { Box = 3 } } })[0].Days);
    }

    [Fact]
    public void GradedExamIsNotSuggested()
    {
        var w = World((0, true));
        w.Item1.SaveGrade(new GradeEntry { ExamId = w.Item1.Exams[0].Id });
        Assert.Empty(Suggest(w));
    }

    [Theory]
    [InlineData(10, false, null, true)]   // genau zum Start der Erinnerungen
    [InlineData(10, false, 0, false)]     // heute schon gemeldet
    [InlineData(9, false, 1, false)]      // fehlende Karten nicht täglich
    [InlineData(7, false, 3, true)]
    [InlineData(3, false, 1, true)]       // kurz vorher täglich
    [InlineData(9, true, 1, true)]        // lernen täglich
    [InlineData(9, true, 0, false)]
    [InlineData(20, true, null, false)]   // noch zu früh
    [InlineData(5, true, -3, true)]       // Uhr wurde zurückgestellt
    public void RemindsAtTheRightTime(int days, bool cards, int? shownDaysAgo, bool expected)
    {
        var w = World((days, cards));
        var last = new Dictionary<Guid, DateOnly>();
        if (shownDaysAgo is { } ago) last[w.Item1.Exams[0].Id] = Today.AddDays(-ago);
        Assert.Equal(expected, Reminders.Due(Suggest(w), last, Today, 10).Count == 1);
    }

    [Fact]
    public void OwnCardsBuildAPlanAndSurviveANewOne()
    {
        var exam = Today.AddDays(8);
        var set = new StudySet();
        set.SaveCard(C("1", "Brüche"), Today, exam);
        set.SaveCard(C("2", "brüche"), Today, exam);
        set.SaveCard(C("3", "Prozent"), Today, exam);
        Assert.Equal(["Brüche", "Prozent"], set.Topics.Select(t => t.Name));
        Assert.Equal("Brüche", set.Cards[1].Card.Subject);
        Assert.Equal(2, set.Days.Count(d => !d.Review));

        // Ein Tag später: gleiche Themen verschieben den Plan nicht
        var days = set.Days;
        set.SaveCard(C("4", "Prozent"), Today.AddDays(1), exam);
        Assert.Same(days, set.Days);
        set.SaveCard(C("1", "Prozent"), Today, exam); // geändert, nicht doppelt
        Assert.Equal(4, set.Cards.Count);

        var fresh = new StudySet { Cards = [C("ki", "Neu", own: false)], Topics = [new() { Name = "Neu" }] };
        set.Cards.Add(C("alt-ki", "Prozent", own: false));
        fresh.KeepOwnCards(set, Today, exam);
        Assert.Equal(["ki", "1", "2", "3", "4"], fresh.Cards.Select(c => c.Card.Id));

        foreach (var id in new[] { "1", "3", "4" }) fresh.RemoveCard(id, Today, exam);
        Assert.Equal(["Neu", "Brüche"], fresh.Topics.Select(t => t.Name));
        Assert.DoesNotContain(fresh.Days, d => d.Topics.Contains("Prozent"));
    }

    [Fact]
    public void StatisticsCountPerDayAndSurviveJson()
    {
        var a = C("a", "T"); var b = C("b", "T");
        var s = new CardScheduler([a.Card, b.Card], new(), new Random(1));
        s.RecordAnswer(a.Card, false, Today); s.RecordAnswer(a.Card, false, Today);
        s.RecordAnswer(b.Card, true, Today.AddDays(-2));
        s.RecordInfo(new Card("i", "", "Info"));
        var p = JsonSerializer.Deserialize<ProgressState>(JsonSerializer.Serialize(s.State))!;

        var days = Statistics.LastDays(p, Today, 14);
        Assert.Equal((14, Today, 2, 1), (days.Count, days[^1].Date, days[^1].Stats.Wrong, days[^3].Stats.Correct));
        Assert.Equal(3, days.Sum(d => d.Stats.Total)); // Kurzinfos zählen nicht
        Assert.Equal(("a", 2), (Statistics.Weakest([a, b], p, 5).Single().Card.Card.Id, Statistics.Weakest([a, b], p, 5)[0].Wrong));

        s.RecordAnswer(a.Card, true); s.RecordAnswer(a.Card, true);
        Assert.Empty(Statistics.Weakest([a, b], s.State, 5)); // sitzt inzwischen
    }

    [Fact]
    public void OldProgressFileStillLoads() =>
        Assert.Empty(JsonSerializer.Deserialize<ProgressState>("""{"Step":3,"Cards":{"m1":{"Box":1}}}""")!.Days);
}
