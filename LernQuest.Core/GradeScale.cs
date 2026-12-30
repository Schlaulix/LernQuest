using System.Globalization;
using System.Text.Json.Serialization;

namespace LernQuest.Core;

[JsonConverter(typeof(JsonStringEnumConverter<SchoolSystem>))]
public enum SchoolSystem { Oesterreich, DeutschlandNoten, DeutschlandPunkte }

public sealed record GradeOption(double Value, string Short, string Label);

/// <summary>Erlaubte Noten eines Schulsystems und ihre Darstellung.</summary>
public sealed class GradeScale
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private static readonly Dictionary<SchoolSystem, GradeScale> All = new()
    {
        [SchoolSystem.Oesterreich] = new("Österreich (1–5)", "Ø ",
            Whole("Sehr gut", "Gut", "Befriedigend", "Genügend", "Nicht genügend")),
        [SchoolSystem.DeutschlandNoten] = new("Deutschland (1–6)", "Ø ",
            WithTendency("sehr gut", "gut", "befriedigend", "ausreichend", "mangelhaft", "ungenügend")),
        [SchoolSystem.DeutschlandPunkte] = new("Deutschland Oberstufe (0–15 Punkte)", "Ø ",
            [.. Enumerable.Range(0, 16).Reverse().Select(p => new GradeOption(p, $"{p} P", p == 1 ? "1 Punkt" : $"{p} Punkte"))], " P")
    };

    public string Name { get; }
    public IReadOnlyList<GradeOption> Options { get; }
    private readonly string _prefix, _suffix;

    private GradeScale(string name, string prefix, IReadOnlyList<GradeOption> options, string suffix = "") =>
        (Name, _prefix, Options, _suffix) = (name, prefix, options, suffix);

    public static GradeScale For(SchoolSystem system) => All[system];

    public GradeOption? Find(double value) => Options.FirstOrDefault(o => Math.Abs(o.Value - value) < 0.01);

    public string FormatAverage(double average) => _prefix + average.ToString("0.00", German) + _suffix;

    private static GradeOption[] Whole(params string[] names) =>
        [.. names.Select((n, i) => new GradeOption(i + 1, $"{i + 1}", $"{i + 1} – {n}"))];

    // Übliche Rechnung: 2+ zählt 1,7 und 2- zählt 2,3. Bei der 6 gibt es keine Tendenz.
    private static GradeOption[] WithTendency(params string[] names) =>
        [.. names.SelectMany((n, i) =>
        {
            var g = i + 1;
            var plain = new GradeOption(g, $"{g}", $"{g} – {n}");
            return g == names.Length
                ? new[] { plain }
                : [new(g - 0.3, $"{g}+", $"{g}+"), plain, new(g + 0.3, $"{g}-", $"{g}-")];
        })];
}
