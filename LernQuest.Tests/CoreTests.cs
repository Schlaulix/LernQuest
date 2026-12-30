using LernQuest.Core;

namespace LernQuest.Tests;

public class CoreTests
{
    private static Card Q(string id) => new(id, "Test", "Frage " + id, ["a", "b", "c", "d"], 2);

    private static CardScheduler Make(int count, ProgressState? s = null) =>
        new(Enumerable.Range(0, count).Select(i => Q("k" + i)).ToList(), s ?? new(), new Random(1));

    [Fact]
    public void WrongCardReturnsBeforeRemainingNewCards()
    {
        var s = Make(20);
        var wrong = s.Next()!;
        s.RecordAnswer(wrong, false);
        var gap = 0;
        while (true)
        {
            var next = s.Next()!;
            if (next.Id == wrong.Id) break;
            s.RecordAnswer(next, true);
            Assert.True(++gap < 10);
        }
        Assert.Equal(3, gap);
    }

    [Fact]
    public void CorrectCardsComeBackLaterEachTime()
    {
        var s = Make(1);
        var c = s.Next()!;
        s.RecordAnswer(c, true);
        var first = s.State.Cards[c.Id].DueAt - s.State.Step;
        s.RecordAnswer(c, true);
        Assert.True(s.State.Cards[c.Id].DueAt - s.State.Step > first);
    }

    [Fact]
    public void NeverSameCardTwiceInARow()
    {
        var s = Make(3);
        string? last = null;
        for (var i = 0; i < 200; i++)
        {
            var c = s.Next()!;
            Assert.NotEqual(last, c.Id);
            s.RecordAnswer(c, i % 3 != 0);
            last = c.Id;
        }
    }

    [Fact]
    public void EmptyAndSingleDecksWork()
    {
        Assert.Null(Make(0).Next());
        var s = Make(1);
        s.RecordAnswer(s.Next()!, true);
        Assert.NotNull(s.Next());
    }

    [Fact]
    public void ShuffleKeepsCorrectAnswer()
    {
        for (var seed = 0; seed < 50; seed++)
        {
            var c = Q("x").Shuffled(new Random(seed));
            Assert.Equal("c", c.Options![c.CorrectIndex]);
        }
    }

    [Theory]
    [InlineData(3, 15, 3, 15)]
    [InlineData(15, 3, 3, 15)]
    [InlineData(0, 0, 1, 1)]
    public void IntervalStaysInRange(int a, int b, int min, int max)
    {
        var r = new Random(1);
        for (var i = 0; i < 500; i++)
            Assert.InRange(IntervalPicker.Next(a, b, r).TotalMinutes, min, max);
    }
}
