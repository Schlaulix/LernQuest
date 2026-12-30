using System.Text.Json;
using LernQuest.Core;

namespace LernQuest.Tests;

public class StudyTests
{
    private static readonly DateOnly Today = new(2027, 1, 4);
    private const string Source = "Der Zellkern enthält die Erbinformation der Zelle. Die Zellmembran umgibt jede Zelle vollständig.";

    /// <summary>Spielt vorbereitete Antworten je nach Schema ab.</summary>
    private sealed class FakeAi : IAiClient
    {
        public string Name => "Test";
        public int ChunkCharacters { get; init; } = 6000;
        public List<string> Prompts { get; } = [];
        public Func<string, string>? Topics, Plan, Cards, Check;

        public Task<string> CompleteAsync(string system, string user, object schema, CancellationToken ct)
        {
            Prompts.Add(user);
            var s = JsonSerializer.Serialize(schema);
            var f = s.Contains("\"facts\"") ? Topics : s.Contains("\"priority\"") ? Plan : s.Contains("\"questions\"") ? Cards : Check;
            return Task.FromResult(f!(user));
        }
    }

    private static object Question(string q, string quote = "Der Zellkern enthält die Erbinformation", string correct = "Zellkern", string topic = "Zelle", string[]? wrong = null) =>
        new { topic, quote, question = q, correct, wrong = wrong ?? ["Ribosom", "Vakuole", "Zellwand"], explanation = "Weil dort die DNA liegt." };

    private static string J(object o) => JsonSerializer.Serialize(o);

    /// <summary>Beantwortet alle Fragen im Prüfschritt mit der Antwort „Zellkern“.</summary>
    private static string Solve(string prompt)
    {
        var answers = new List<object>();
        var number = 0;
        foreach (var line in prompt.Split('\n').Select(l => l.Trim()))
        {
            if (line.Split('.')[0] is { Length: < 3 } n && int.TryParse(n, out var parsed)) number = parsed;
            if (line.EndsWith(") Zellkern")) answers.Add(new { number, answer = line[..1] });
        }
        return J(new { answers });
    }

    private static FakeAi Ai(params object[] questions) => new()
    {
        Topics = _ => J(new { topics = new[] { new { name = "Zelle", facts = new[] { "Fakt" } } } }),
        Plan = _ => J(new { topics = new[] { new { name = "Zelle", priority = 3, goal = "Du kennst die Zelle." } } }),
        Cards = _ => J(new { questions, infos = new[] { new { topic = "Zelle", quote = "Die Zellmembran umgibt jede Zelle", text = "Membran = Hülle der Zelle." } } }),
        Check = Solve
    };

    private static StudyRequest Request(string text = Source, string focus = "") =>
        new("Bio", "Test", [], focus, [new Material { Name = "a.pdf", Sections = [new("Seite 1", text)] }], Today, Today.AddDays(5));

    private static Task<(StudySet Set, GenerationReport Report)> Run(FakeAi ai, StudyRequest? r = null, CancellationToken ct = default) =>
        new StudyGenerator(ai, new Random(1)).RunAsync(r ?? Request(), null, ct);

    [Fact]
    public async Task GoodCardsSurviveWithSourceAndPlan()
    {
        var (set, report) = await Run(Ai(Question("Wo liegt die DNA?")), Request(focus: "Zellkern"));
        Assert.Equal(new GenerationReport(2, 0, 0), report);
        var q = set.Cards.Single(c => c.Card.IsQuestion);
        Assert.Equal("Zellkern", q.Card.Options![q.Card.CorrectIndex]);
        Assert.Equal("a.pdf, Seite 1", q.Source);
        Assert.All(set.Cards, c => Assert.True(c.Card.IsValid));
        Assert.Equal((3, "Du kennst die Zelle."), (set.Topics[0].Priority, set.Topics[0].Goal));
        Assert.Equal(Today, set.Days[0].Date);
    }

    [Fact]
    public async Task BadCardsAreRejected()
    {
        var (set, report) = await Run(Ai(
            Question("Gut?"),
            Question("Gut?"), // doppelt
            Question("Erfunden?", quote: "Der Zellkern besteht aus purem Gold"),
            Question("Antwort doppelt?", wrong: ["zellkern", "B", "C"]),
            Question("Fremdes Thema?", topic: "Vulkane"),
            Question("Prüfung findet anderes?", correct: "Membran", wrong: ["Zellkern", "B", "C"]),
            Question(new string('x', 400))));
        Assert.Equal("Gut?", Assert.Single(set.Cards, c => c.Card.IsQuestion).Card.Text);
        Assert.Equal(6, report.Rejected);
    }

    [Fact]
    public async Task BrokenAnswersAreRetriedOnceThenSkipped()
    {
        var ai = Ai(Question("Gut?"));
        var good = ai.Topics!;
        var calls = 0;
        ai.Topics = p => ++calls == 1 ? "{kaputt" : good(p);
        Assert.Equal(0, (await Run(ai)).Report.SkippedParts);
        Assert.Equal(2, calls);

        ai.Topics = _ => """{"topics":null}""";
        await Assert.ThrowsAsync<AiException>(() => Run(ai));
    }

    [Fact]
    public async Task FailedPlanStillGivesCards()
    {
        var ai = Ai(Question("Gut?"));
        ai.Plan = _ => "nichts";
        Assert.NotEmpty((await Run(ai)).Set.Days);
    }

    [Fact]
    public async Task LongTextIsSplitWithoutLosingAnything()
    {
        var text = string.Join("\n", Enumerable.Range(0, 200).Select(i => $"Satz Nummer {i} steht hier."));
        var ai = Ai(Question("Gut?"));
        ai.Topics = p => J(new { topics = new[] { new { name = "Zelle", facts = new[] { "x" } } } });
        ai = new FakeAi { ChunkCharacters = 700, Topics = ai.Topics, Plan = ai.Plan, Cards = ai.Cards, Check = ai.Check };
        await Run(ai, Request(text + "\n" + Source));
        var topicPrompts = string.Join("\n", ai.Prompts.Where(p => p.Contains("Finde die Themen")));
        Assert.All(Enumerable.Range(0, 200), i => Assert.Contains($"Satz Nummer {i} steht hier.", topicPrompts));
    }

    [Fact]
    public async Task CancelStops()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(Ai(), ct: cts.Token));
    }

    [Theory]
    [InlineData(5, 0)] [InlineData(5, 1)] [InlineData(5, 2)] [InlineData(5, 3)] [InlineData(5, 30)] [InlineData(1, 10)] [InlineData(12, 4)] [InlineData(3, -2)]
    public void ScheduleCoversEveryTopicOnceBeforeTheExam(int topics, int days)
    {
        var list = Enumerable.Range(0, topics).Select(i => new StudyTopic { Name = "T" + i, Priority = i % 3 + 1 }).ToList();
        var plan = StudySet.Schedule(list, Today, Today.AddDays(days));
        Assert.Equal(list.Select(t => t.Name).Order(), plan.Where(d => !d.Review).SelectMany(d => d.Topics).Order());
        Assert.Equal(plan.Select(d => d.Date).Distinct().Order(), plan.Select(d => d.Date));
        Assert.Equal(Today, plan[0].Date);
        if (days > 0) Assert.True(plan[^1].Date < Today.AddDays(days));
        Assert.Equal(days >= 3, plan.Any(d => d.Review));
        Assert.Equal(list.Max(t => t.Priority), list.Single(t => t.Name == plan[0].Topics[0]).Priority);
    }

    [Fact]
    public void PopupsFollowThePlan()
    {
        StudyCard C(string topic, int i) => new(new Card($"{topic}{i}", topic, "?", ["a", "b"]), topic, "");
        var set = new StudySet
        {
            Days = [new(Today, ["A"]), new(Today.AddDays(2), ["B"]), new(Today.AddDays(4), ["C"]), new(Today.AddDays(5), ["A", "B", "C"], true)],
            Cards = [.. Enumerable.Range(0, 5).SelectMany(i => new[] { C("A", i), C("B", i), C("C", i) })]
        };
        Assert.Equal(["A", "B"], set.CardsFor(Today).Select(c => c.Subject).Distinct()); // A allein wären zu wenige
        Assert.Equal(["A", "B", "C"], set.CardsFor(Today.AddDays(4)).Select(c => c.Subject).Distinct());
        Assert.Equal(15, set.CardsFor(Today.AddDays(9)).Count);

        var progress = new ProgressState { Cards = { ["A0"] = new() { Box = 2 }, ["A1"] = new() { Box = 1 } } };
        Assert.Equal(0.2, set.Mastery("A", progress));
    }
}
