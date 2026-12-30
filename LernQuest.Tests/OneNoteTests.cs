using LernQuest.Core;

namespace LernQuest.Tests;

public class OneNoteTests
{
    private const string Ns = "xmlns:one=\"http://schemas.microsoft.com/office/onenote/2013/onenote\"";

    [Fact]
    public void HierarchySkipsWhatCannotBeRead()
    {
        var nodes = OneNoteXml.Hierarchy($"""
            <one:Notebooks {Ns}>
              <one:Notebook name="bio" nickname="Biologie 5b" ID="n1">
                <one:Section name="Zellen" ID="s1"><one:Page ID="p1" name="Zellkern"/><one:Page ID="p2" name=""/><one:Page ID="p9" name="weg" isInRecycleBin="true"/></one:Section>
                <one:Section name="Geheim" ID="s2" locked="true"><one:Page ID="p3" name="x"/></one:Section>
                <one:SectionGroup name="Gruppe" ID="g1"><one:Section name="Genetik" ID="s3"><one:Page ID="p4" name="DNA"/></one:Section></one:SectionGroup>
                <one:SectionGroup name="Papierkorb" ID="g2" isRecycleBin="true"><one:Section name="alt" ID="s4"><one:Page ID="p5" name="y"/></one:Section></one:SectionGroup>
              </one:Notebook>
              <one:Notebook name="Leer" ID="n2"><one:Section name="nichts" ID="s5"/></one:Notebook>
            </one:Notebooks>
            """);
        var book = Assert.Single(nodes);
        Assert.Equal("Biologie 5b", book.Name);
        Assert.Equal(["Zellen", "Gruppe"], book.Children.Select(c => c.Name));
        Assert.Equal(["Zellkern", "Ohne Titel"], book.Children[0].Children.Select(c => c.Name));
        Assert.Equal((OneNoteKind.Seite, "p4"), (book.Children[1].Children[0].Children[0].Kind, book.Children[1].Children[0].Children[0].Id));
    }

    [Fact]
    public void PageYieldsPlainTextImageTextAndFiles()
    {
        var page = OneNoteXml.Page($"""
            <one:Page {Ns} ID="p1" name="Zellkern">
              <one:Title><one:OE><one:T><![CDATA[Zellkern]]></one:T></one:OE></one:Title>
              <one:Outline><one:OEChildren>
                <one:OE><one:T><![CDATA[Der <span style='font-weight:bold'>Kern</span> enth&auml;lt &lt;DNA&gt;<br>und mehr]]></one:T></one:OE>
                <one:OE><one:Image><one:OCRData><one:OCRText><![CDATA[Text im Bild]]></one:OCRText></one:OCRData></one:Image></one:OE>
                <one:OE><one:InsertedFile pathCache="C:\cache\1.bin" preferredName="Blatt.pdf"/></one:OE>
                <one:OE><one:InsertedFile preferredName="fehlt.docx"/></one:OE>
              </one:OEChildren></one:Outline>
            </one:Page>
            """);
        Assert.Equal(["Zellkern", "Der Kern enthält <DNA>", "und mehr", "Text im Bild"], page.Text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        Assert.True(page.HasPictures);
        Assert.Equal([new("Blatt.pdf", @"C:\cache\1.bin"), new("fehlt.docx", null)], page.Attachments);
    }

    [Theory]
    [InlineData("<one:T><![CDATA[Kurz]]></one:T>", 4, false)] // auch sehr kurze Seiten zählen
    [InlineData("<one:InkDrawing/>", 0, true)]
    [InlineData("<one:T><![CDATA[]]></one:T>", 0, false)]
    public void ShortAndDrawnPages(string content, int characters, bool pictures)
    {
        var page = OneNoteXml.Page($"<one:Page {Ns}>{content}</one:Page>");
        Assert.Equal((characters, pictures), (page.ToMaterial("x").Characters, page.HasPictures));
    }

    [Fact]
    public void CachedFileIsReadByItsRealName()
    {
        var path = Path.GetTempFileName(); // endet auf .tmp wie im OneNote-Zwischenspeicher
        try
        {
            File.WriteAllText(path, "Der Zellkern enthält das Erbgut und steuert die Zelle.");
            Assert.Equal("Notiz.txt", TextExtractor.Extract(path, "Notiz.txt").Name);
        }
        finally { File.Delete(path); }
    }
}
