using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using LernQuest.Core;

namespace LernQuest.App;

/// <summary>Die Woche aus WebUntis. Ein Klick auf eine Stunde trägt dort eine Arbeit ein.</summary>
public partial class TimetableView : UserControl
{
    private const double PerMinute = 1, TimeWidth = 48;
    private readonly SchoolStore _store;
    private readonly UntisService _untis;
    private DateOnly _monday = MondayOf(Today);

    public event Action? ConnectWanted;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    private static DateOnly MondayOf(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    public TimetableView(SchoolStore store, UntisService untis)
    {
        InitializeComponent();
        (_store, _untis) = (store, untis);
        store.Changed += Refresh;
        untis.Changed += Refresh;
        IsVisibleChanged += async (_, _) =>
        {
            if (!IsVisible) return;
            Refresh();
            await _untis.RefreshAsync();
        };
        Refresh();
    }

    private Subject? SubjectOf(string name) =>
        _store.Data.Subjects.FirstOrDefault(s => string.Equals(s.UntisName, name, StringComparison.CurrentCultureIgnoreCase))
        ?? _store.Data.Subjects.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.CurrentCultureIgnoreCase));

    // Nur echte Stunden sind Fächer, keine Ferien und keine Prüfungstermine.
    private List<string> NewSubjects() =>
        [.. _untis.Lessons.Where(l => !l.AllDay && !l.LooksLikeExam && SubjectOf(l.Name) is null).Select(l => l.Name)
            .Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase)];

    private void Refresh()
    {
        EmptyPanel.Visibility = _untis.Connected ? Visibility.Collapsed : Visibility.Visible;
        PlanPanel.Visibility = _untis.Connected ? Visibility.Visible : Visibility.Collapsed;
        if (!_untis.Connected) return;

        var fresh = NewSubjects();
        SubjectsButton.Content = fresh.Count == 1 ? "1 neues Fach übernehmen" : $"{fresh.Count} neue Fächer übernehmen";
        SubjectsButton.Visibility = fresh.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        RefreshButton.IsEnabled = !_untis.Busy;

        var week = _untis.Lessons.Where(l => l.Start < _monday.AddDays(7).ToDateTime(default) && l.End > _monday.ToDateTime(default)).ToList();
        var days = week.Any(l => !l.AllDay && l.Start.DayOfWeek == DayOfWeek.Sunday) ? 7 : week.Any(l => !l.AllDay && l.Start.DayOfWeek == DayOfWeek.Saturday) ? 6 : 5;
        WeekText.Text = $"{_monday.ToString("d. MMM", _store.Culture)} bis {_monday.AddDays(days - 1).ToString("d. MMM yyyy", _store.Culture)}";
        var state = _untis.Busy ? "Wird geladen …" : _untis.UpdatedAt is { } at ? $"Stand: {at.ToLocalTime().ToString("d. MMMM, HH:mm", _store.Culture)}." : "";
        StatusText.Text = _untis.Error != "" ? $"{_untis.Error} {state}"
            : week.Count == 0 && !_untis.Busy ? $"In dieser Woche steht nichts im Kalender. {state}"
            : $"{state} Klick auf eine Stunde, um eine Arbeit einzutragen.";
        StatusText.Paint(TextBlock.ForegroundProperty, _untis.Error != "" ? "Warning" : "Muted");

        var timed = week.Where(l => !l.AllDay && DateOnly.FromDateTime(l.Start) >= _monday).ToList();
        var from = timed.Count == 0 ? 8 : timed.Min(l => l.Start.Hour);
        var to = timed.Count == 0 ? 14 : timed.Max(l => l.End.Date > l.Start.Date ? 24 : l.End.Hour + (l.End.Minute > 0 ? 1 : 0));

        foreach (var grid in new[] { HeadGrid, WeekGrid })
        {
            grid.Children.Clear();
            grid.ColumnDefinitions.Clear();
            grid.ColumnDefinitions.Add(new() { Width = new GridLength(TimeWidth) });
            for (var d = 0; d < days; d++) grid.ColumnDefinitions.Add(new());
        }
        WeekGrid.Height = (to - from) * 60 * PerMinute;
        for (var hour = from; hour < to; hour++)
        {
            var line = new Border { BorderThickness = new Thickness(0, hour == from ? 0 : 1, 0, 0), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, (hour - from) * 60 * PerMinute, 0, 0) }
                .Paint(Border.BorderBrushProperty, "Line");
            Grid.SetColumnSpan(line, days + 1);
            line.Child = new TextBlock { Text = $"{hour}:00", FontSize = 11, Margin = new Thickness(6, 2, 0, 0) }.Paint(TextBlock.ForegroundProperty, "Muted");
            WeekGrid.Children.Add(line);
        }
        for (var d = 0; d < days; d++)
        {
            var date = _monday.AddDays(d);
            var head = new StackPanel { Margin = new Thickness(4, 5, 4, 5) };
            head.Children.Add(new TextBlock { Text = date.ToString("ddd d.M.", _store.Culture), FontWeight = FontWeights.SemiBold, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center }
                .Paint(TextBlock.ForegroundProperty, date == Today ? "AccentText" : "Text"));
            foreach (var note in week.Where(l => l.AllDay && l.Start < date.AddDays(1).ToDateTime(default) && l.End > date.ToDateTime(default)))
                head.Children.Add(new TextBlock { Text = note.Name, ToolTip = note.Name, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center });
            Grid.SetColumn(head, d + 1);
            HeadGrid.Children.Add(head);

            var column = new Border { BorderThickness = new Thickness(1, 0, 0, 0), Child = Day([.. timed.Where(l => DateOnly.FromDateTime(l.Start) == date)], from) }.Paint(Border.BorderBrushProperty, "Line");
            Grid.SetColumn(column, d + 1);
            WeekGrid.Children.Add(column);
        }
    }

    /// <summary>Stunden zur selben Zeit teilen sich die Breite.</summary>
    private Grid Day(List<Lesson> lessons, int from)
    {
        var day = new Grid();
        for (var i = 0; i < lessons.Count;)
        {
            var lanes = new List<DateTime>();
            var group = new Grid();
            var end = lessons[i].Start;
            for (var first = i; i < lessons.Count && (i == first || lessons[i].Start < end); i++)
            {
                var lesson = lessons[i];
                var lane = lanes.FindIndex(free => free <= lesson.Start);
                if (lane < 0) { lane = lanes.Count; lanes.Add(default); group.ColumnDefinitions.Add(new()); }
                lanes[lane] = lesson.End;
                if (lesson.End > end) end = lesson.End;
                var block = Block(lesson, (lesson.Start - lesson.Start.Date).TotalMinutes - from * 60);
                Grid.SetColumn(block, lane);
                group.Children.Add(block);
            }
            day.Children.Add(group);
        }
        return day;
    }

    private Button Block(Lesson lesson, double top)
    {
        var date = DateOnly.FromDateTime(lesson.Start);
        var subject = SubjectOf(lesson.Name);
        var exam = subject is null ? null : _store.Data.Exams.FirstOrDefault(e => e.Date == date && e.SubjectId == subject.Id);
        var note = lesson.Cancelled ? "Entfällt" : exam is not null ? exam.Title : lesson.LooksLikeExam ? "Prüfung? Eintragen" : "";
        var time = $"{lesson.Start:HH:mm}–{lesson.End:HH:mm}";
        var text = new StackPanel();
        text.Children.Add(new TextBlock
        {
            Text = lesson.Name, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.Black, TextTrimming = TextTrimming.CharacterEllipsis,
            TextDecorations = lesson.Cancelled ? TextDecorations.Strikethrough : null
        });
        text.Children.Add(new TextBlock { Text = note != "" ? note : lesson.Room != "" ? lesson.Room : time, FontSize = 11, FontWeight = note != "" ? FontWeights.SemiBold : FontWeights.Normal, Foreground = Brushes.Black, TextTrimming = TextTrimming.CharacterEllipsis });
        var block = new Button
        {
            Content = text, Tag = lesson, Padding = new Thickness(6, 2, 4, 2), Margin = new Thickness(2, top * PerMinute + 1, 2, 0),
            Height = Math.Max(18, (lesson.End - lesson.Start).TotalMinutes * PerMinute - 2), VerticalAlignment = VerticalAlignment.Top,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top,
            Background = lesson.Cancelled ? SchoolStore.Palette[^1] : subject is not null ? _store.ColorOf(subject.Id) : SchoolStore.Palette[lesson.Name.Sum(c => c) % SchoolStore.Palette.Length],
            BorderThickness = new Thickness(exam is not null || lesson.LooksLikeExam ? 2 : 0),
            ToolTip = new TextBlock { Text = string.Join("\n", new[] { lesson.Name, time, lesson.Room, note, lesson.Info }.Where(t => t != "")), MaxWidth = 320, TextWrapping = TextWrapping.Wrap }
        }.Paint(Button.BorderBrushProperty, "Danger");
        AutomationProperties.SetName(block, string.Join(", ", new[] { lesson.Name, date.ToString("dddd", _store.Culture), time, note }.Where(t => t != "")));
        block.Click += (_, _) => Open(lesson, date, subject, exam);
        return block;
    }

    private void Open(Lesson lesson, DateOnly date, Subject? subject, Exam? exam)
    {
        if (subject is null && !lesson.LooksLikeExam)
        {
            if (!Ui.Confirm($"„{lesson.Name}“ als Fach übernehmen und dafür eine Arbeit eintragen?")) return;
            Take([lesson.Name]);
            subject = SubjectOf(lesson.Name);
        }
        Ui.ShowDialog(new ExamDialog(_store, date, exam, subject), this);
    }

    private void Take(List<string> names) => _store.Update(d =>
    {
        foreach (var name in names) d.AddSubject(name, SchoolStore.Palette.Length).UntisName = name;
    });

    private void OnTakeSubjects(object sender, RoutedEventArgs e)
    {
        var names = NewSubjects();
        if (names.Count > 0 && Ui.Confirm($"Diese Fächer anlegen?\n\n{string.Join(", ", names)}")) Take(names);
    }

    private void OnConnect(object sender, RoutedEventArgs e) => ConnectWanted?.Invoke();
    private async void OnRefresh(object sender, RoutedEventArgs e) => await _untis.RefreshAsync(force: true);
    private void OnPrev(object sender, RoutedEventArgs e) => Go(_monday.AddDays(-7));
    private void OnNext(object sender, RoutedEventArgs e) => Go(_monday.AddDays(7));
    private void OnToday(object sender, RoutedEventArgs e) => Go(MondayOf(Today));

    private void Go(DateOnly monday)
    {
        _monday = monday;
        Refresh();
    }
}
