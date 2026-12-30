using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LernQuest.Core;

namespace LernQuest.App;

public partial class StatsView : UserControl
{
    private const int DayCount = 14, PlotHeight = 130;
    // Blau und Orange sind auch bei Farbenblindheit gut zu unterscheiden, Grün und Rot nicht.
    private static readonly Brush Right = Frozen("#2F5FD0"), Wrong = Frozen("#D9730D"), Track = Frozen("#DCE5F8");

    private readonly SchoolStore _store;
    private readonly PopupView _popups;
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public StatsView(SchoolStore store, PopupView popups)
    {
        InitializeComponent();
        (_store, _popups) = (store, popups);
        Legend.Children.Add(LegendItem(Right, "Richtig"));
        Legend.Children.Add(LegendItem(Wrong, "Falsch oder nicht gewusst"));
        IsVisibleChanged += (_, _) => { if (IsVisible) Refresh(); };
    }

    private void Refresh()
    {
        var days = Statistics.LastDays(_popups.Progress, Today, DayCount);
        var week = days.TakeLast(7).ToList();
        var total = week.Sum(d => d.Stats.Total);
        Tiles.Children.Clear();
        Tiles.Children.Add(Tile("Beantwortet in 7 Tagen", total.ToString()));
        Tiles.Children.Add(Tile("Davon richtig", total == 0 ? "–" : $"{Math.Round(100.0 * week.Sum(d => d.Stats.Correct) / total)} %"));
        Tiles.Children.Add(Tile("Lerntage in 14 Tagen", days.Count(d => d.Stats.Total > 0).ToString()));

        DrawChart(days);
        DrawTable(days);
        DrawTopics();
        DrawWeak();
    }

    private void DrawChart(List<(DateOnly Date, DayStats Stats)> days)
    {
        Chart.Children.Clear();
        Chart.ColumnDefinitions.Clear();
        Chart.RowDefinitions.Clear();
        Chart.RowDefinitions.Add(new() { Height = new GridLength(PlotHeight + 8) });
        Chart.RowDefinitions.Add(new() { Height = GridLength.Auto });
        Chart.ColumnDefinitions.Add(new() { Width = new GridLength(32) });

        var step = NiceStep(days.Max(d => d.Stats.Total));
        var max = step * 2;
        foreach (var value in new[] { 0, step, max })
        {
            var bottom = (double)value / max * PlotHeight;
            var label = Muted(value.ToString());
            (label.VerticalAlignment, label.HorizontalAlignment, label.Margin) = (VerticalAlignment.Bottom, HorizontalAlignment.Right, new Thickness(0, 0, 8, bottom - 8));
            Chart.Children.Add(label);
            var line = new Border { Height = 1, Background = Res("Line"), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, bottom) };
            Grid.SetColumn(line, 1);
            Grid.SetColumnSpan(line, DayCount);
            Chart.Children.Add(line);
        }

        for (var i = 0; i < days.Count; i++)
        {
            var (date, s) = days[i];
            Chart.ColumnDefinitions.Add(new());
            var bars = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Width = 22 };
            // Oben „falsch“, darunter „richtig“. Nur das obere Ende ist abgerundet.
            if (s.Wrong > 0) bars.Children.Add(Bar(Wrong, s.Wrong, top: true));
            if (s.Correct > 0) bars.Children.Add(Bar(Right, s.Correct, top: s.Wrong == 0, gap: s.Wrong > 0));
            var cell = new Border
            {
                Background = Brushes.Transparent, Child = bars, // die ganze Spalte reagiert auf die Maus
                ToolTip = $"{date.ToString("dddd, d. MMMM", _store.Culture)}\n{s.Correct} richtig\n{s.Wrong} falsch oder nicht gewusst"
            };
            ToolTipService.SetInitialShowDelay(cell, 100);
            Grid.SetColumn(cell, i + 1);
            Chart.Children.Add(cell);

            var day = Muted(date == Today ? "Heute" : date.ToString("d.M.", _store.Culture));
            (day.HorizontalAlignment, day.Margin) = (HorizontalAlignment.Center, new Thickness(0, 6, 0, 0));
            Grid.SetColumn(day, i + 1);
            Grid.SetRow(day, 1);
            Chart.Children.Add(day);
        }

        Border Bar(Brush color, int value, bool top, bool gap = false) => new()
        {
            Background = color, Height = Math.Max(2, (double)value / max * PlotHeight - (gap ? 2 : 0)),
            CornerRadius = top ? new CornerRadius(4, 4, 0, 0) : default, Margin = new Thickness(0, gap ? 2 : 0, 0, 0)
        };
    }

    /// <summary>Glatte Achsenschritte: 5, 10, 20, 50, 100 …</summary>
    private static int NiceStep(int highest)
    {
        for (var unit = 5; ; unit *= 10)
            foreach (var step in new[] { unit, unit * 2, unit * 4 })
                if (step * 2 >= highest) return step;
    }

    private void DrawTable(List<(DateOnly Date, DayStats Stats)> days)
    {
        Table.Children.Clear();
        Table.RowDefinitions.Clear();
        Table.ColumnDefinitions.Clear();
        foreach (var width in new[] { 150, 90, 90 }) Table.ColumnDefinitions.Add(new() { Width = new GridLength(width) });
        AddRow(FontWeights.SemiBold, "Tag", "Richtig", "Falsch");
        foreach (var (date, s) in days.AsEnumerable().Reverse())
            AddRow(FontWeights.Normal, date.ToString("ddd, d. MMMM", _store.Culture), s.Correct.ToString(), s.Wrong.ToString());

        void AddRow(FontWeight weight, params string[] cells)
        {
            Table.RowDefinitions.Add(new() { Height = GridLength.Auto });
            for (var c = 0; c < cells.Length; c++)
            {
                var t = new TextBlock { Text = cells[c], FontWeight = weight, Margin = new Thickness(0, 2, 0, 2), TextAlignment = c == 0 ? TextAlignment.Left : TextAlignment.Right };
                Grid.SetColumn(t, c);
                Grid.SetRow(t, Table.RowDefinitions.Count - 1);
                Table.Children.Add(t);
            }
        }
    }

    private void DrawTopics()
    {
        TopicsPanel.Children.Clear();
        foreach (var exam in _store.Data.Exams.OrderBy(e => e.Date < Today).ThenBy(e => e.Date))
        {
            if (_store.Studies.Load(exam.Id) is not { } set || !set.Cards.Any(c => c.Card.IsQuestion)) continue;
            TopicsPanel.Children.Add(new TextBlock { Text = $"{_store.NameOf(exam)} ({Ui.DaysText(exam.DaysUntil(Today))})", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 4), TextWrapping = TextWrapping.Wrap });
            foreach (var topic in set.Topics)
            {
                if (set.Mastery(topic.Name, _popups.Progress) is not { } share) continue;
                var count = set.Cards.Count(c => c.Topic == topic.Name && c.Card.IsQuestion);
                var head = new DockPanel();
                var number = Muted($"{Math.Round(share * count)} von {count} Fragen");
                DockPanel.SetDock(number, Dock.Right);
                head.Children.Add(number);
                head.Children.Add(new TextBlock { Text = topic.Name, TextTrimming = TextTrimming.CharacterEllipsis });
                TopicsPanel.Children.Add(head);
                var meter = new Grid { Height = 6, Margin = new Thickness(0, 4, 0, 12) };
                meter.ColumnDefinitions.Add(new() { Width = new GridLength(share, GridUnitType.Star) });
                meter.ColumnDefinitions.Add(new() { Width = new GridLength(1 - share, GridUnitType.Star) });
                var track = new Border { Background = Track, CornerRadius = new CornerRadius(3) };
                Grid.SetColumnSpan(track, 2);
                meter.Children.Add(track);
                if (share > 0) meter.Children.Add(new Border { Background = Right, CornerRadius = new CornerRadius(3) });
                TopicsPanel.Children.Add(meter);
            }
        }
        TopicsPanel.Children.Add(Muted(TopicsPanel.Children.Count == 0
            ? "Sobald du unter „Lernplan“ Karten hast, siehst du hier deinen Stand pro Thema."
            : "Eine Frage sitzt, wenn du sie zweimal hintereinander richtig hattest."));
    }

    private void DrawWeak()
    {
        WeakPanel.Children.Clear();
        var cards = _store.Data.Exams.SelectMany(e => _store.Studies.Load(e.Id)?.Cards ?? [])
            .Concat(Storage.LoadCards().Select(c => new StudyCard(c, c.Subject, "")));
        foreach (var (card, wrong) in Statistics.Weakest(cards, _popups.Progress, 5))
        {
            var box = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            box.Children.Add(new TextBlock { Text = card.Card.Text, TextWrapping = TextWrapping.Wrap });
            box.Children.Add(new TextBlock { Text = "Antwort: " + card.Card.Options![card.Card.CorrectIndex], FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            box.Children.Add(Muted($"{card.Topic} · {wrong}-mal falsch oder nicht gewusst"));
            WeakPanel.Children.Add(box);
        }
        if (WeakPanel.Children.Count == 0) WeakPanel.Children.Add(Muted("Gerade nichts. Hier landen Fragen, die du falsch hattest und die noch nicht sitzen."));
    }

    private Border Tile(string label, string value)
    {
        var text = new StackPanel();
        text.Children.Add(Muted(label));
        text.Children.Add(new TextBlock { Text = value, FontSize = 28, FontWeight = FontWeights.SemiBold });
        return new Border
        {
            Background = Brushes.White, BorderBrush = Res("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(16, 10, 16, 10), Margin = new Thickness(0, 0, 12, 0), Child = text
        };
    }

    private StackPanel LegendItem(Brush color, string text) => new()
    {
        Orientation = Orientation.Horizontal, Margin = new Thickness(16, 0, 0, 0),
        Children =
        {
            new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = color, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center },
            Muted(text)
        }
    };

    private TextBlock Muted(string text) => new() { Text = text, FontSize = 12, Foreground = Res("Muted"), TextWrapping = TextWrapping.Wrap };
    private Brush Res(string key) => (Brush)FindResource(key);

    private static Brush Frozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
