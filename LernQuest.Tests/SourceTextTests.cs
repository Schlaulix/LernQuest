using LernQuest.Core;

namespace LernQuest.Tests;

public class SourceTextTests
{
    private static readonly SourceText Source = new(new Material { Name = "Bio.pdf", Sections = [new("Seite 1", "Erste\r\nZeile"), new("Seite 2", "Zweite")] });

    [Fact]
    public void KnowsWhereAPassageComesFrom()
    {
        Assert.Equal("Bio.pdf, Seite 1", Source.SourceAt(Source.Text.IndexOf("Zeile")));
        Assert.Equal("Bio.pdf, Seite 2", Source.SourceAt(Source.Text.IndexOf("Zweite")));
        Assert.Equal("Leer", new SourceText(new Material { Name = "Leer" }).SourceAt(0));
    }

    [Fact]
    public void PickDropsHeadingsAndLineBreaks()
    {
        Assert.Equal("Erste Zeile Zweite", Source.Pick(Source.Text));
        Assert.Equal("", Source.Pick(" \n "));
    }
}
