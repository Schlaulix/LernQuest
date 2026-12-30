using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LernQuest.Core;

/// <summary>Eine Stunde aus dem Stundenplan, in der Zeit dieses PCs.</summary>
public sealed partial record Lesson(DateTime Start, DateTime End, string Name, string Room = "", string Info = "", bool Cancelled = false, bool AllDay = false)
{
    /// <summary>Nur ein Hinweis: Ob es wirklich eine Arbeit ist, entscheidet der Mensch.</summary>
    public bool LooksLikeExam => ExamWords().IsMatch(Name) || ExamWords().IsMatch(Info);

    [GeneratedRegex(@"schularbeit|klassenarbeit|klausur|prüfung|lernzielkontrolle|\b(test|exam|schulaufgabe)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExamWords();
}

/// <summary>Liest Kalenderdateien (iCal). Der Inhalt kommt aus dem Internet, darum sind Länge und Anzahl begrenzt.</summary>
public static class Ical
{
    private const int MaxLessons = 10_000, MaxText = 200, MaxDays = 400;

    private sealed record Moment(DateTime Wall, TimeZoneInfo Zone, bool DateOnly)
    {
        public DateTime Local(DateTime wall)
        {
            if (DateOnly) return wall;
            // Stunden, die es bei der Umstellung auf Sommerzeit nicht gibt, rutschen eine Stunde weiter.
            if (Zone.IsInvalidTime(wall)) wall = wall.AddHours(1);
            return DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(wall, DateTimeKind.Unspecified), Zone, TimeZoneInfo.Local), DateTimeKind.Unspecified);
        }
        public DateTime LocalWall => Local(Wall);
    }

    private sealed class Event
    {
        public Moment? Start, End, Replaces;
        public string Uid = "", Name = "", Room = "", Info = "", Rule = "";
        public bool Cancelled;
        public readonly HashSet<DateTime> Except = [];
    }

    public static bool IsCalendar(string text) => text.TrimStart('\uFEFF', ' ', '\r', '\n').StartsWith("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase);

    public static List<Lesson> Parse(string text)
    {
        if (!IsCalendar(text)) throw new FormatException("Kein Kalender.");
        var events = new List<Event>();
        Event? now = null;
        var nested = 0; // Erinnerungen (VALARM) haben eigene Felder, die nicht zur Stunde gehören
        foreach (var line in Unfold(text))
        {
            var colon = ValueStart(line);
            if (colon < 0) continue;
            var head = line[..colon].Split(';');
            var (name, value) = (head[0].ToUpperInvariant(), line[(colon + 1)..]);
            if (name == "BEGIN")
            {
                if (now is not null) nested++;
                else if (value.Equals("VEVENT", StringComparison.OrdinalIgnoreCase)) now = new();
                continue;
            }
            if (now is null) continue;
            if (name == "END")
            {
                if (nested > 0) { nested--; continue; }
                if (now.Start is not null && events.Count < MaxLessons) events.Add(now);
                now = null;
                continue;
            }
            if (nested > 0) continue;
            switch (name)
            {
                case "UID": now.Uid = value; break;
                case "SUMMARY": now.Name = Clean(value); break;
                case "LOCATION": now.Room = Clean(value); break;
                case "DESCRIPTION" or "CATEGORIES": now.Info = Shorten((now.Info + " " + Clean(value)).Trim()); break;
                case "STATUS": now.Cancelled = value.Trim().Equals("CANCELLED", StringComparison.OrdinalIgnoreCase); break;
                case "RRULE": now.Rule = value; break;
                case "DTSTART": now.Start = Time(head, value); break;
                case "DTEND": now.End = Time(head, value); break;
                case "RECURRENCE-ID": now.Replaces = Time(head, value); break;
                case "EXDATE":
                    foreach (var part in value.Split(',')) if (Time(head, part) is { } t) now.Except.Add(t.LocalWall);
                    break;
            }
        }

        // Einzeln verschobene Termine einer Serie ersetzen den ursprünglichen.
        var replaced = events.Where(e => e.Replaces is not null).Select(e => (e.Uid, e.Replaces!.LocalWall)).ToHashSet();
        var lessons = new List<Lesson>();
        foreach (var e in events)
        {
            var start = e.Start!;
            var length = e.End is { } end ? end.LocalWall - start.LocalWall : start.DateOnly ? TimeSpan.FromDays(1) : TimeSpan.FromMinutes(50);
            if (length <= TimeSpan.Zero || length > TimeSpan.FromDays(MaxDays)) continue;
            foreach (var wall in Dates(start.Wall, e.Rule))
            {
                var from = start.Local(wall);
                if (e.Except.Contains(from) || e.Replaces is null && replaced.Contains((e.Uid, from))) continue;
                lessons.Add(new(from, from + length, e.Name == "" ? "Ohne Titel" : e.Name, e.Room, e.Info, e.Cancelled, start.DateOnly));
                if (lessons.Count >= MaxLessons) return Sorted(lessons);
            }
        }
        return Sorted(lessons);
    }

    private static List<Lesson> Sorted(List<Lesson> lessons) => [.. lessons.Distinct().OrderBy(l => l.Start).ThenBy(l => l.Name, StringComparer.Ordinal)];

    private static IEnumerable<DateTime> Dates(DateTime start, string rule)
    {
        var parts = rule.Split(';').Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .GroupBy(p => p[0].ToUpperInvariant()).ToDictionary(g => g.Key, g => g.First()[1].ToUpperInvariant());
        var weekly = parts.GetValueOrDefault("FREQ") == "WEEKLY";
        if (!weekly && parts.GetValueOrDefault("FREQ") != "DAILY") { yield return start; yield break; }

        var step = int.TryParse(parts.GetValueOrDefault("INTERVAL"), out var i) && i is > 0 and < 1000 ? i : 1;
        var count = int.TryParse(parts.GetValueOrDefault("COUNT"), out var c) ? c : int.MaxValue;
        var last = start.AddDays(MaxDays);
        if (Time([""], parts.GetValueOrDefault("UNTIL", "")) is { } until)
        {
            var end = until.DateOnly ? until.Wall.AddDays(1).AddTicks(-1) : until.Wall;
            if (end < last) last = end;
        }
        string[] names = ["SU", "MO", "TU", "WE", "TH", "FR", "SA"];
        var days = parts.GetValueOrDefault("BYDAY", "").Split(',').Select(d => Array.IndexOf(names, d)).Where(d => d >= 0).ToHashSet();
        if (days.Count == 0 && weekly) days.Add((int)start.DayOfWeek);
        var monday = start.Date.AddDays(-(((int)start.DayOfWeek + 6) % 7));
        for (var day = start; day <= last && count > 0; day = day.AddDays(1))
        {
            var fits = weekly ? (day.Date - monday).Days / 7 % step == 0 : (day.Date - start.Date).Days % step == 0;
            if (!fits || days.Count > 0 && !days.Contains((int)day.DayOfWeek)) continue;
            count--;
            yield return day;
        }
    }

    /// <summary>Lange Zeilen sind in iCal umbrochen, die Fortsetzung beginnt mit einem Leerzeichen.</summary>
    private static IEnumerable<string> Unfold(string text)
    {
        var line = new StringBuilder();
        foreach (var raw in text.Split('\n'))
        {
            var part = raw.TrimEnd('\r');
            if (part.Length > 0 && part[0] is ' ' or '\t') { line.Append(part, 1, part.Length - 1); continue; }
            if (line.Length > 0) yield return line.ToString();
            line.Clear().Append(part);
        }
        if (line.Length > 0) yield return line.ToString();
    }

    /// <summary>Doppelpunkte in Anführungszeichen gehören noch zum Kopf der Zeile.</summary>
    private static int ValueStart(string line)
    {
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
            if (line[i] == '"') quoted = !quoted;
            else if (line[i] == ':' && !quoted) return i;
        return -1;
    }

    private static Moment? Time(string[] head, string value)
    {
        value = value.Trim();
        if (DateTime.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) return new(day, TimeZoneInfo.Local, true);
        var utc = value.EndsWith('Z');
        if (!DateTime.TryParseExact(value.TrimEnd('Z'), "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return null;
        var zone = utc ? TimeZoneInfo.Utc : TimeZoneInfo.Local;
        if (!utc && head.FirstOrDefault(h => h.StartsWith("TZID=", StringComparison.OrdinalIgnoreCase)) is { } id
            && TimeZoneInfo.TryFindSystemTimeZoneById(id[5..].Trim('"'), out var found)) zone = found;
        return new(time, zone, false);
    }

    private static string Clean(string value) =>
        Shorten(Regex.Replace(Regex.Replace(value, @"\\(.)", m => m.Groups[1].Value is "n" or "N" ? " " : m.Groups[1].Value), @"[\s\p{Cc}\p{Cf}]+", " ").Trim());

    private static string Shorten(string text) => text.Length <= MaxText ? text : text[..MaxText];
}
