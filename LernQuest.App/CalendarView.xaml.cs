using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using LernQuest.Core;

namespace LernQuest.App;

public partial class CalendarView : UserControl
{
    private const int MaxChips = 2;
    private readonly SchoolStore _store;
    private DateOnly _month = FirstOfMonth(Today);

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    private static DateOnly FirstOfMonth(DateOnly d) => new(d.Year, d.Month, 1);

    public CalendarView(SchoolStore store)
    {
        InitializeComponent();
        _store = store;
        foreach (var day in new[] { "Mo", "Di", "Mi", "Do", "Fr", "Sa", "So" })
            WeekdayRow.Children.Add(new Border
            {
                BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(0, 4, 0, 4),
                Child = new TextBlock { Text = day, FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center }
            }.Paint(Border.BorderBrushProperty, "Line"));
        store.Changed += Refresh;
        // Die App läuft oft über Mitternacht, darum beim Öffnen neu zeichnen.
        IsVisibleChanged += (_, _) => { if (IsVisible) Refresh(); };
        Refresh();
    }

    private void Refresh()
    {
        MonthText.Text = _month.ToString("MMMM yyyy", _store.Culture);
        DaysGrid.Children.Clear();
        var start = _month.AddDays(-(((int)_month.DayOfWeek + 6) % 7)); // Woche beginnt am Montag
        for (var i = 0; i < 42; i++) DaysGrid.Children.Add(DayCell(start.AddDays(i)));

        UpcomingPanel.Children.Clear();
        foreach (var exam in _store.Data.OpenExams(Today)) UpcomingPanel.Children.Add(UpcomingCard(exam));

        var noSubjects = _store.Data.Subjects.Count == 0;
        AddButton.IsEnabled = !noSubjects;
        HintText.Text = noSubjects ? "Lege zuerst unter „Fächer und Noten“ ein Fach an."
            : UpcomingPanel.Children.Count == 0 ? "Keine Arbeiten geplant. Klick auf einen Tag, um eine einzutragen." : "";
        HintText.Visibility = HintText.Text == "" ? Visibility.Collapsed : Visibility.Visible;
    }

    private Border DayCell(DateOnly date)
    {
        var inMonth = date.Month == _month.Month;
        var number = new TextBlock
        {
            Text = date.Day.ToString(), FontSize = 13,
            FontWeight = date == Today ? FontWeights.Bold : FontWeights.Normal
        }.Paint(TextBlock.ForegroundProperty, date == Today ? "AccentText" : inMonth ? "Text" : "Faint");
        var button = new Button
        {
            Content = number, Style = (Style)FindResource("Quiet"), Padding = new Thickness(8, 4, 4, 4),
            HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Top,
            IsEnabled = _store.Data.Subjects.Count > 0, Tag = date
        };
        AutomationProperties.SetName(button, "Arbeit eintragen am " + date.ToString("d. MMMM", _store.Culture));
        button.Click += (_, _) => Open(date, null);

        var chips = new StackPanel { Margin = new Thickness(3, 26, 3, 0), VerticalAlignment = VerticalAlignment.Top };
        var exams = _store.Data.Exams.Where(e => e.Date == date).ToList();
        // Bei mehr Arbeiten als Platz ersetzt die letzte Zeile den Rest.
        var shown = exams.Count > MaxChips ? MaxChips - 1 : exams.Count;
        foreach (var exam in exams.Take(shown))
        {
            var chip = new Button
            {
                Background = _store.ColorOf(exam.SubjectId), BorderThickness = new Thickness(0), Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(0, 0, 0, 2), HorizontalContentAlignment = HorizontalAlignment.Left, Tag = exam.Id,
                Content = new TextBlock { Text = SubjectName(exam), FontSize = 12, Foreground = Brushes.Black, TextTrimming = TextTrimming.CharacterEllipsis },
                ToolTip = $"{SubjectName(exam)}: {exam.Title}"
            };
            chip.Click += (_, _) => Open(date, exam);
            chips.Children.Add(chip);
        }
        if (exams.Count > shown)
        {
            var more = new Button { Content = $"+{exams.Count - shown} weitere", FontSize = 12, Padding = new Thickness(6, 1, 6, 1), Style = (Style)FindResource("Quiet") };
            var menu = new ContextMenu { PlacementTarget = more };
            foreach (var exam in exams.Skip(shown))
            {
                var item = new MenuItem { Header = $"{SubjectName(exam)}: {exam.Title}" };
                item.Click += (_, _) => Open(date, exam);
                menu.Items.Add(item);
            }
            more.Click += (_, _) => menu.IsOpen = true;
            chips.Children.Add(more);
        }

        var cell = new Border { BorderThickness = new Thickness(0, 0, 1, 1), Child = new Grid { Children = { button, chips } } }.Paint(Border.BorderBrushProperty, "Line");
        return date == Today ? cell.Paint(Border.BackgroundProperty, "Today") : inMonth ? cell.Paint(Border.BackgroundProperty, "Surface") : cell;
    }

    private Button UpcomingCard(Exam exam)
    {
        var days = exam.DaysUntil(Today);
        var done = exam.Topics.Count(t => t.Done);
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = $"{SubjectName(exam)}: {exam.Title}", FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(new TextBlock { Text = $"{exam.Date.ToString("ddd, d. MMMM", _store.Culture)} · {Ui.DaysText(days)}", Margin = new Thickness(0, 2, 0, 0) });
        text.Children.Add(new TextBlock
        {
            FontSize = 12, Margin = new Thickness(0, 2, 0, 0),
            Text = days < 0 ? "Note fehlt noch"
                : exam.Topics.Count == 0 ? "Noch keine Themen eingetragen"
                : $"{done} von {exam.Topics.Count} Themen sitzen"
        }.Paint(TextBlock.ForegroundProperty, "Muted"));
        var row = new DockPanel();
        var bar = new Border { Width = 6, Background = _store.ColorOf(exam.SubjectId), Margin = new Thickness(0, 0, 10, 0) };
        row.Children.Add(bar);
        row.Children.Add(text);
        var card = new Button
        {
            Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 8)
        }.Paint(Button.BorderBrushProperty, "Line");
        card.Click += (_, _) => Open(exam.Date, exam);
        return card;
    }

    private void Open(DateOnly date, Exam? exam) => Ui.ShowDialog(new ExamDialog(_store, date, exam), this);

    private string SubjectName(Exam exam) => _store.Data.SubjectOf(exam.SubjectId)?.Name ?? "Unbekannt";

    private void OnAdd(object sender, RoutedEventArgs e) => Open(Today.AddDays(7), null);
    private void OnPrev(object sender, RoutedEventArgs e) => Go(_month.AddMonths(-1));
    private void OnNext(object sender, RoutedEventArgs e) => Go(_month.AddMonths(1));
    private void OnToday(object sender, RoutedEventArgs e) => Go(FirstOfMonth(Today));

    private void Go(DateOnly month)
    {
        _month = month;
        Refresh();
    }
}
