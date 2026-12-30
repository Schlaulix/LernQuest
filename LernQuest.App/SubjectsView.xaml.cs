using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LernQuest.Core;

namespace LernQuest.App;

public partial class SubjectsView : UserControl
{
    private readonly SchoolStore _store;
    private Guid? _selected;
    private bool _refreshing;

    public SubjectsView(SchoolStore store)
    {
        InitializeComponent();
        _store = store;
        SystemBox.ItemsSource = Enum.GetValues<SchoolSystem>().ToDictionary(s => s, s => GradeScale.For(s).Name);
        store.Changed += Refresh;
        Refresh();
    }

    private void Refresh()
    {
        _refreshing = true;
        var data = _store.Data;
        var scale = GradeScale.For(_store.System);
        SystemBox.SelectedValue = _store.System;
        OverallText.Text = data.OverallAverage(_store.System) is { } all ? "Gesamt " + scale.FormatAverage(all) : "Noch keine Noten";

        var subjects = data.Subjects.OrderBy(s => s.Name).ToList();
        if (subjects.All(s => s.Id != _selected)) _selected = subjects.FirstOrDefault()?.Id;
        SubjectList.Items.Clear();
        foreach (var s in subjects)
        {
            var average = data.Average(s.Id, _store.System);
            var row = new DockPanel { Margin = new Thickness(4, 6, 4, 6) };
            var value = new TextBlock { Text = average is { } a ? scale.FormatAverage(a) : "", Foreground = Res("Muted") };
            DockPanel.SetDock(value, Dock.Right);
            row.Children.Add(value);
            row.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = _store.ColorOf(s.Id), Margin = new Thickness(0, 0, 8, 0) });
            row.Children.Add(new TextBlock { Text = s.Name, TextTrimming = TextTrimming.CharacterEllipsis });
            SubjectList.Items.Add(new ListBoxItem { Content = row, Tag = s.Id, IsSelected = s.Id == _selected });
        }
        _refreshing = false;
        ShowDetail();
    }

    private void ShowDetail()
    {
        var subject = _selected is { } id ? _store.Data.SubjectOf(id) : null;
        DetailPanel.Visibility = subject is null ? Visibility.Collapsed : Visibility.Visible;
        EmptyText.Text = subject is null ? "Leg links dein erstes Fach an, z. B. Mathe." : "";
        GradesPanel.Children.Clear();
        if (subject is null) return;

        SubjectTitle.Text = subject.Name;
        var grades = _store.Data.Grades.Where(g => g.SubjectId == subject.Id).OrderByDescending(g => g.Date).ToList();
        foreach (var g in grades) GradesPanel.Children.Add(GradeRow(g));
        DetailHint.Text = grades.Count == 0
                ? "Noch keine Noten. Noten von Arbeiten trägst du im Kalender bei der Arbeit ein, alles andere hier."
            : grades.Any(g => g.System != _store.System)
                ? "Noten aus einem anderen Schulsystem bleiben erhalten, zählen aber nicht zum Schnitt."
                : "Klick auf eine Note, um sie zu ändern.";
    }

    private Button GradeRow(GradeEntry g)
    {
        var active = g.System == _store.System;
        var details = new List<string> { g.Date.ToString("d. MMMM yyyy", _store.Culture) };
        if (g.Percent is { } pct) details.Add($"{g.Points:0.##} von {g.MaxPoints:0.##} Punkten ({Math.Round(pct)} %)");
        if (Math.Abs(g.Weight - 1) > 0.001) details.Add($"zählt {g.Weight:0.##}-fach");
        if (!active) details.Add("zählt nicht: " + GradeScale.For(g.System).Name);

        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = g.Title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = string.Join(" · ", details), Foreground = Res("Muted"), FontSize = 12, TextWrapping = TextWrapping.Wrap });
        var row = new DockPanel();
        row.Children.Add(new TextBlock
        {
            Text = GradeScale.For(g.System).Find(g.Value)?.Short ?? "?", FontSize = 20, FontWeight = FontWeights.SemiBold,
            Width = 58, VerticalAlignment = VerticalAlignment.Center, Foreground = active ? Brushes.Black : Res("Muted")
        });
        row.Children.Add(text);
        var button = new Button
        {
            Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, BorderBrush = Res("Line"),
            Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 6)
        };
        button.Click += (_, _) =>
        {
            var exam = _store.Data.Exams.FirstOrDefault(e => e.Id == g.ExamId);
            Ui.ShowDialog(exam is null ? new GradeDialog(_store, g.SubjectId, g) : new ExamDialog(_store, exam.Date, exam), this);
        };
        return button;
    }

    private void OnSystemChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_refreshing) _store.Update(d => d.System = (SchoolSystem)SystemBox.SelectedValue);
    }

    private void OnSubjectSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshing || SubjectList.SelectedItem is not ListBoxItem item) return;
        _selected = (Guid)item.Tag;
        ShowDetail();
    }

    private void OnAddSubject(object sender, RoutedEventArgs e)
    {
        var name = NewSubjectBox.Text.Trim();
        SubjectError.Text = name == "" ? "Bitte gib einen Namen ein."
            : _store.Data.SubjectNameTaken(name) ? $"„{name}“ gibt es schon." : "";
        if (SubjectError.Text != "") return;
        NewSubjectBox.Clear();
        _store.Update(d => _selected = d.AddSubject(name, SchoolStore.Palette.Length).Id);
    }

    private void OnNewSubjectChanged(object sender, TextChangedEventArgs e) => SubjectError.Text = "";

    private void OnNewSubjectKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnAddSubject(sender, e);
    }

    private void OnDeleteSubject(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } id || _store.Data.SubjectOf(id) is not { } subject) return;
        var exams = _store.Data.Exams.Count(x => x.SubjectId == id);
        var grades = _store.Data.Grades.Count(g => g.SubjectId == id);
        if (Ui.Confirm($"„{subject.Name}“ löschen? Arbeiten ({exams}) und Noten ({grades}) dieses Fachs werden mit gelöscht, auch Unterlagen und Lernpläne."))
            _store.Update(d => d.RemoveSubject(id));
    }

    private void OnAddGrade(object sender, RoutedEventArgs e)
    {
        if (_selected is { } id) Ui.ShowDialog(new GradeDialog(_store, id), this);
    }

    private Brush Res(string key) => (Brush)FindResource(key);
}
