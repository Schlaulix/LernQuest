using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using LernQuest.Core;

namespace LernQuest.App;

/// <summary>Arbeit mit Termin, Themen und später dem Ergebnis.</summary>
public partial class ExamDialog : Window
{
    private readonly SchoolStore _store;
    private readonly Exam? _existing;

    public ExamDialog(SchoolStore store, DateOnly date, Exam? existing = null, Subject? subject = null)
    {
        InitializeComponent();
        (_store, _existing) = (store, existing);
        Language = XmlLanguage.GetLanguage(store.Culture.Name);
        Title = existing is null ? "Neue Arbeit" : "Arbeit bearbeiten";
        SubjectBox.ItemsSource = store.Data.Subjects.OrderBy(s => s.Name).ToList();
        SubjectBox.SelectedItem = existing is null ? subject : store.Data.SubjectOf(existing.SubjectId);
        if (store.Data.Subjects.Count == 1) SubjectBox.SelectedIndex = 0;
        TitleBox.Text = existing?.Title ?? (store.System == SchoolSystem.Oesterreich ? "Schularbeit" : "Klassenarbeit");
        DateBox.SelectedDate = (existing?.Date ?? date).ToDateTime(default);
        foreach (var t in existing?.Topics ?? []) AddTopicRow(t.Name, t.Done);
        DeleteButton.Visibility = existing is null ? Visibility.Collapsed : Visibility.Visible;
        Editor.Load(store.System, existing is null ? null : store.Data.ResultOf(existing), optional: true);
    }

    private void AddTopicRow(string name, bool done)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
        var remove = new Button { Content = "Entfernen", FontSize = 12, Padding = new Thickness(8, 3, 8, 3), Style = (Style)FindResource("Quiet") };
        remove.Click += (_, _) => TopicsPanel.Children.Remove(row);
        DockPanel.SetDock(remove, Dock.Right);
        row.Children.Add(remove);
        row.Children.Add(new CheckBox
        {
            IsChecked = done, VerticalContentAlignment = VerticalAlignment.Center,
            Content = new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap }
        });
        TopicsPanel.Children.Add(row);
    }

    private void OnAddTopic(object sender, RoutedEventArgs e)
    {
        var name = TopicBox.Text.Trim();
        if (name == "") return;
        AddTopicRow(name, false);
        TopicBox.Clear();
        TopicBox.Focus();
    }

    private void OnTopicKey(object sender, KeyEventArgs e)
    {
        // Enter fügt das Thema hinzu, statt gleich den ganzen Dialog zu speichern.
        if (e.Key != Key.Enter || TopicBox.Text.Trim() == "") return;
        OnAddTopic(sender, e);
        e.Handled = true;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        OnAddTopic(sender, e); // noch nicht hinzugefügten Text nicht verlieren
        var title = TitleBox.Text.Trim();
        var error = SubjectBox.SelectedItem is null ? "Bitte wähle ein Fach."
            : title == "" ? "Bitte gib einen Titel ein."
            : DateBox.SelectedDate is null ? "Bitte wähle ein Datum."
            : Editor.HasPointsWithoutGrade ? "Bitte wähle zu den Testpunkten auch eine Note."
            : null;

        var exam = new Exam { Title = title };
        var grade = new GradeEntry();
        if (_existing is not null)
        {
            exam.Id = _existing.Id;
            grade.Id = _store.Data.ResultOf(_existing)?.Id ?? grade.Id;
        }
        if (error is null && Editor.HasGrade) error = Editor.Apply(grade);
        if (error is not null) { ErrorText.Text = error; return; }

        exam.SubjectId = ((Subject)SubjectBox.SelectedItem!).Id;
        exam.Date = DateOnly.FromDateTime(DateBox.SelectedDate!.Value);
        exam.Topics = [.. TopicsPanel.Children.Cast<DockPanel>().Select(r => (CheckBox)r.Children[1])
            .Select(c => new Topic { Name = ((TextBlock)c.Content).Text, Done = c.IsChecked == true })];
        _store.Update(d =>
        {
            d.Grades.RemoveAll(g => g.ExamId == exam.Id);
            if (Editor.HasGrade)
            {
                grade.ExamId = exam.Id;
                d.SaveGrade(grade);
            }
            d.SaveExam(exam);
        });
        Close();
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        var withGrade = _store.Data.ResultOf(_existing!) is null ? "" : " Die eingetragene Note wird mit gelöscht.";
        var withStudy = _store.Studies.Has(_existing!.Id) ? " Unterlagen, Lernplan und Karten dazu auch." : "";
        if (!Ui.Confirm($"„{_existing!.Title}“ löschen?{withGrade}{withStudy}")) return;
        _store.Update(d => d.RemoveExam(_existing.Id));
        Close();
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();
}
