using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace LernQuest.Core;

public enum OneNoteKind { Notizbuch, Gruppe, Abschnitt, Seite }

/// <summary>Notizbuch, Abschnittsgruppe, Abschnitt oder Seite.</summary>
public sealed record OneNoteNode(string Id, string Name, OneNoteKind Kind, IReadOnlyList<OneNoteNode> Children);

/// <param name="CachePath">Lokale Kopie der angehängten Datei. Fehlt, wenn OneNote sie noch nicht geladen hat.</param>
public sealed record OneNoteAttachment(string Name, string? CachePath);

/// <param name="HasPictures">Zeichnungen, Handschrift oder Bilder, die im Text nicht vorkommen.</param>
public sealed record OneNotePage(string Text, IReadOnlyList<OneNoteAttachment> Attachments, bool HasPictures)
{
    /// <summary>Anders als bei Dateien darf eine Seite auch sehr kurz sein oder nur aus Bildern bestehen.</summary>
    public Material ToMaterial(string name)
    {
        var text = TextExtractor.Clean(Text);
        return new Material { Name = name, Sections = text == "" ? [] : [new Section("OneNote-Seite", text)] };
    }
}

/// <summary>Liest das XML, das OneNote für Übersicht und Seiten liefert.</summary>
public static partial class OneNoteXml
{
    public static List<OneNoteNode> Hierarchy(string xml) => Children(XDocument.Parse(xml).Root!);

    private static List<OneNoteNode> Children(XElement parent)
    {
        var nodes = new List<OneNoteNode>();
        foreach (var e in parent.Elements())
        {
            OneNoteKind? kind = e.Name.LocalName switch
            {
                "Notebook" => OneNoteKind.Notizbuch, "SectionGroup" => OneNoteKind.Gruppe,
                "Section" => OneNoteKind.Abschnitt, "Page" => OneNoteKind.Seite, _ => null
            };
            // Papierkorb und mit Passwort gesperrte Abschnitte sind nicht lesbar.
            if (kind is null || Is(e, "isRecycleBin") || Is(e, "isInRecycleBin") || Is(e, "locked")) continue;
            var children = Children(e);
            if (kind != OneNoteKind.Seite && children.Count == 0) continue;
            var name = (string?)e.Attribute("nickname") is { Length: > 0 } nick ? nick : (string?)e.Attribute("name") ?? "";
            nodes.Add(new OneNoteNode((string?)e.Attribute("ID") ?? "", name.Trim() == "" ? "Ohne Titel" : name.Trim(), kind.Value, children));
        }
        return nodes;
    }

    public static OneNotePage Page(string xml)
    {
        var text = new StringBuilder();
        var files = new List<OneNoteAttachment>();
        var pictures = false;
        foreach (var e in XDocument.Parse(xml).Root!.Descendants())
            switch (e.Name.LocalName)
            {
                case "T": text.AppendLine(Plain(e.Value)); break;
                // OneNote erkennt Text in Bildern und eingefügten Ausdrucken selbst.
                case "OCRText": text.AppendLine(e.Value); break;
                case "Image" or "InkDrawing" or "InkWord" or "InkParagraph": pictures = true; break;
                case "InsertedFile":
                    var name = (string?)e.Attribute("preferredName") ?? "";
                    if (name != "") files.Add(new OneNoteAttachment(name, (string?)e.Attribute("pathCache") is { Length: > 0 } p ? p : null));
                    break;
            }
        return new OneNotePage(text.ToString(), files, pictures);
    }

    private static bool Is(XElement e, string attribute) => (string?)e.Attribute(attribute) == "true";
    private static string Plain(string html) => WebUtility.HtmlDecode(Tags().Replace(Breaks().Replace(html, "\n"), ""));

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)] private static partial Regex Breaks();
    [GeneratedRegex("<[^>]*>")] private static partial Regex Tags();
}
