using System.Text;

namespace LernQuest.Core;

/// <summary>Unterlage als ein Text mit Fundstellen dazwischen, zum Lesen und Markieren.</summary>
public sealed class SourceText
{
    private readonly List<(int Start, string Label)> _sections = [];
    private readonly string _name;

    public string Text { get; }

    public SourceText(Material material)
    {
        _name = material.Name;
        var text = new StringBuilder();
        foreach (var s in material.Sections)
        {
            if (text.Length > 0) text.Append("\n\n");
            _sections.Add((text.Length, s.Label));
            text.Append(Heading(s.Label)).Append('\n').Append(s.Text.Replace("\r", ""));
        }
        Text = text.ToString();
    }

    /// <summary>Markierter Text in einer Zeile, ohne mitmarkierte Fundstellen.</summary>
    public string Pick(string selected)
    {
        var headings = _sections.Select(s => Heading(s.Label)).ToHashSet();
        var lines = selected.Split('\n').Select(l => l.Trim()).Where(l => !headings.Contains(l));
        return string.Join(' ', string.Join(' ', lines).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Woher die Stelle stammt, z. B. „Zelle.pdf, Seite 3“.</summary>
    public string SourceAt(int position) =>
        _sections.LastOrDefault(s => s.Start <= position).Label is { } label ? $"{_name}, {label}" : _name;

    private static string Heading(string label) => $"— {label} —";
}
