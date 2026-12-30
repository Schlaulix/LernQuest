using System.Text;
using DocumentFormat.OpenXml.Packaging;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using A = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace LernQuest.Core;

/// <summary>Ein Stück Unterlage mit Fundstelle, z. B. „Seite 3“.</summary>
public sealed record Section(string Label, string Text);

public sealed class Material
{
    public string Name { get; set; } = "";
    public List<Section> Sections { get; set; } = [];
    /// <summary>Seiten oder Folien ohne lesbaren Text, meist Scans oder Bilder.</summary>
    public int EmptySections { get; set; }
    /// <summary>Gespeicherte Seitenbilder, z. B. mit Zeichnungen aus OneNote.</summary>
    public List<string> Pictures { get; set; } = [];
    public int Characters => Sections.Sum(s => s.Text.Length);
}

/// <summary>Fehler mit einer Meldung, die man so anzeigen kann.</summary>
public sealed class ExtractionException(string message, Exception? inner = null) : Exception(message, inner);

public static class TextExtractor
{
    public static readonly string[] Extensions = [".pdf", ".docx", ".pptx", ".txt", ".md"];

    // Windows-Fehler 358 bis 404: Die Datei liegt nur online und OneDrive kann sie gerade nicht laden.
    private static bool IsCloudError(IOException ex) => (ex.HResult & 0xFFFF) is >= 358 and <= 404;

    /// <param name="name">Anzeigename, falls die Datei auf der Festplatte anders heißt, z. B. im OneNote-Zwischenspeicher.</param>
    public static Material Extract(string path, string? name = null)
    {
        name ??= Path.GetFileName(path);
        List<Section> all;
        try
        {
            all = Path.GetExtension(name).ToLowerInvariant() switch
            {
                ".pdf" => Pdf(path),
                ".docx" => Word(path),
                ".pptx" => PowerPoint(path),
                ".txt" or ".md" => [new Section("Text", File.ReadAllText(path))],
                ".doc" or ".ppt" => throw new ExtractionException($"„{name}“ ist ein altes Office-Format. Speichere die Datei als .docx oder .pptx und versuch es noch einmal."),
                _ => throw new ExtractionException($"„{name}“ kann LernQuest nicht lesen. Möglich sind PDF, Word, PowerPoint und Textdateien.")
            };
        }
        catch (ExtractionException) { throw; }
        catch (IOException ex) when (IsCloudError(ex))
        {
            throw new ExtractionException($"„{name}“ liegt nur online und konnte nicht geladen werden. Prüfe, ob du Internet hast und OneDrive läuft.", ex);
        }
        catch (IOException ex)
        {
            throw new ExtractionException($"„{name}“ lässt sich nicht öffnen. Ist die Datei noch in einem anderen Programm offen?", ex);
        }
        catch (Exception ex)
        {
            throw new ExtractionException($"„{name}“ ist beschädigt oder mit einem Passwort geschützt.", ex);
        }

        return Build(name, all);
    }

    /// <summary>Räumt den Text auf und lehnt Unterlagen ohne lesbaren Inhalt ab.</summary>
    public static Material Build(string name, List<Section> all)
    {
        var clean = all.Select(s => s with { Text = Clean(s.Text) }).ToList();
        var filled = clean.Where(s => s.Text.Length > 0).ToList();
        if (filled.Sum(s => s.Text.Length) < 40)
            throw new ExtractionException($"In „{name}“ ist kein lesbarer Text. Wahrscheinlich ist es ein Scan oder Foto, das geht noch nicht.");
        return new Material { Name = name, Sections = filled, EmptySections = clean.Count - filled.Count };
    }

    private static List<Section> Pdf(string path)
    {
        using var pdf = PdfDocument.Open(path);
        return [.. pdf.GetPages().Select(p => new Section($"Seite {p.Number}", ContentOrderTextExtractor.GetText(p, true)))];
    }

    private static List<Section> Word(string path)
    {
        using var stream = Shared(path);
        using var doc = WordprocessingDocument.Open(stream, false);
        var body = doc.MainDocumentPart?.Document?.Body;
        if (body is null) return [];

        // Word kennt keine festen Seiten, darum dienen Überschriften als Fundstelle.
        var sections = new List<Section>();
        var label = "Anfang";
        var text = new StringBuilder();
        foreach (var element in body.ChildElements)
        {
            if (element is W.Paragraph p && p.ParagraphProperties?.ParagraphStyleId?.Val?.Value is { } style && IsHeading(style))
            {
                sections.Add(new Section(label, text.ToString()));
                text.Clear();
                label = Clean(Text(p)) is { Length: > 0 } h ? $"Abschnitt „{h}“" : label;
            }
            if (element is W.Table table)
                foreach (var row in table.Elements<W.TableRow>())
                    text.AppendLine(string.Join(" | ", row.Elements<W.TableCell>().Select(c => string.Join(" ", c.Descendants<W.Paragraph>().Select(Text)))));
            else
                foreach (var para in element is W.Paragraph single ? [single] : element.Descendants<W.Paragraph>())
                    text.AppendLine(Text(para));
        }
        sections.Add(new Section(label, text.ToString()));
        return [.. sections.Where(s => !string.IsNullOrWhiteSpace(s.Text))];

        static bool IsHeading(string s) =>
            s.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) || s.StartsWith("berschrift", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("Überschrift", StringComparison.OrdinalIgnoreCase);
        static string Text(W.Paragraph p) => string.Concat(p.Descendants().Select(e => e switch
        {
            W.Text t => t.Text, W.TabChar => "\t", W.Break => "\n",
            DocumentFormat.OpenXml.Math.Text m => m.Text, _ => ""
        }));
    }

    private static List<Section> PowerPoint(string path)
    {
        using var stream = Shared(path);
        using var doc = PresentationDocument.Open(stream, false);
        var part = doc.PresentationPart;
        var ids = part?.Presentation?.SlideIdList?.Elements<P.SlideId>() ?? [];
        return [.. ids.Select((id, i) =>
        {
            var slide = (SlidePart)part!.GetPartById(id.RelationshipId!.Value!);
            var text = Paragraphs(slide.Slide);
            // Notizen enthalten oft die eigentliche Erklärung zur Folie.
            var notes = slide.NotesSlidePart?.NotesSlide?.Descendants<P.Shape>()
                .Where(s => s.NonVisualShapeProperties?.ApplicationNonVisualDrawingProperties?
                    .GetFirstChild<P.PlaceholderShape>()?.Type?.Value == P.PlaceholderValues.Body)
                .Select(s => Paragraphs(s.TextBody)) ?? [];
            return new Section($"Folie {i + 1}", string.Join("\n", notes.Prepend(text)));
        })];

        static string Paragraphs(DocumentFormat.OpenXml.OpenXmlElement? root) =>
            string.Join("\n", root?.Descendants<A.Paragraph>().Select(p => string.Concat(p.Descendants<A.Text>().Select(t => t.Text))) ?? []);
    }

    // Office hält geöffnete Dateien fest, mit geteiltem Zugriff lassen sie sich trotzdem lesen.
    private static FileStream Shared(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

    internal static string Clean(string text) => string.Join("\n", text.Replace("\u00AD", "").Replace("\0", "")
        .Split('\n').Select(l => string.Join(' ', l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))).Where(l => l != ""));
}
