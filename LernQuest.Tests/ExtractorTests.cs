using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using LernQuest.Core;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Writer;
using A = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace LernQuest.Tests;

public class ExtractorTests : IDisposable
{
    private const string Long = "Die Zelle ist die kleinste lebende Einheit aller Lebewesen.";
    private readonly string _dir = Directory.CreateTempSubdirectory("lq").FullName;
    private string At(string name) => Path.Combine(_dir, name);
    public void Dispose() => Directory.Delete(_dir, true);

    private string Pdf(params string[] pages)
    {
        var b = new PdfDocumentBuilder();
        var font = b.AddTrueTypeFont(File.ReadAllBytes(@"C:\Windows\Fonts\arial.ttf"));
        foreach (var t in pages)
        {
            var page = b.AddPage(PageSize.A4);
            if (t != "") page.AddText(t, 11, new UglyToad.PdfPig.Core.PdfPoint(40, 700), font);
        }
        File.WriteAllBytes(At("a.pdf"), b.Build());
        return At("a.pdf");
    }

    [Fact]
    public void PdfKeepsPagesAndCountsEmptyOnes()
    {
        var m = TextExtractor.Extract(Pdf(Long, "", "Zweite Seite mit Umlaut: Überträger"));
        Assert.Equal(["Seite 1", "Seite 3"], m.Sections.Select(s => s.Label));
        Assert.Equal(Long, m.Sections[0].Text);
        Assert.Contains("Überträger", m.Sections[1].Text);
        Assert.Equal(1, m.EmptySections);
    }

    [Fact]
    public void ScannedPdfGivesClearMessage() =>
        Assert.Contains("Scan", Assert.Throws<ExtractionException>(() => TextExtractor.Extract(Pdf("", ""))).Message);

    [Fact]
    public void WordUsesHeadingsAndTables()
    {
        using (var d = WordprocessingDocument.Create(At("a.docx"), WordprocessingDocumentType.Document))
        {
            static W.Paragraph Para(string t, string? style = null) => new(
                new W.ParagraphProperties(style is null ? [] : [new W.ParagraphStyleId { Val = style }]), new W.Run(new W.Text(t)));
            static W.TableCell Cell(string t) => new(Para(t));
            d.AddMainDocumentPart().Document = new W.Document(new W.Body(
                Para("Zellbiologie", "berschrift1"), Para(Long),
                Para("Organellen", "Heading2"), new W.Table(new W.TableRow(Cell("Mitochondrium"), Cell("Zellatmung")))));
        }
        var m = TextExtractor.Extract(At("a.docx"));
        Assert.Equal(["Abschnitt „Zellbiologie“", "Abschnitt „Organellen“"], m.Sections.Select(s => s.Label));
        Assert.Contains(Long, m.Sections[0].Text);
        Assert.Contains("Mitochondrium | Zellatmung", m.Sections[1].Text);

        // Auch wenn Word die Datei gerade offen hat
        using var open = new FileStream(At("a.docx"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        Assert.Equal(2, TextExtractor.Extract(At("a.docx")).Sections.Count);
    }

    [Fact]
    public void PowerPointKeepsSlideOrder()
    {
        using (var d = PresentationDocument.Create(At("a.pptx"), PresentationDocumentType.Presentation))
        {
            var pres = d.AddPresentationPart();
            var list = new P.SlideIdList();
            uint id = 256;
            foreach (var t in new[] { Long, "Zweite Folie" })
            {
                var slide = pres.AddNewPart<SlidePart>();
                slide.Slide = new P.Slide(new P.CommonSlideData(new P.ShapeTree(new P.Shape(
                    new P.TextBody(new A.BodyProperties(), new A.Paragraph(new A.Run(new A.Text(t))))))));
                list.Append(new P.SlideId { Id = id++, RelationshipId = pres.GetIdOfPart(slide) });
            }
            pres.Presentation = new P.Presentation(list);
        }
        var m = TextExtractor.Extract(At("a.pptx"));
        Assert.Equal([("Folie 1", Long), ("Folie 2", "Zweite Folie")], m.Sections.Select(s => (s.Label, s.Text)));
    }

    [Theory]
    [InlineData("a.doc", "altes Office-Format")]
    [InlineData("a.xyz", "kann LernQuest nicht lesen")]
    [InlineData("kaputt.pdf", "beschädigt")]
    [InlineData("kaputt.docx", "beschädigt")]
    [InlineData("fehlt.txt", "nicht öffnen")]
    public void BadFilesGiveReadableMessages(string name, string expected)
    {
        if (!name.StartsWith("fehlt")) File.WriteAllText(At(name), "kein echtes Dokument");
        Assert.Contains(expected, Assert.Throws<ExtractionException>(() => TextExtractor.Extract(At(name))).Message);
    }
}
