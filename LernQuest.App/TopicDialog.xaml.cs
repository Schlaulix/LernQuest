using System.Windows;
using LernQuest.Core;

namespace LernQuest.App;

/// <summary>Name, Ziel und Wichtigkeit eines Themas im Lernplan.</summary>
public partial class TopicDialog : Window
{
    private readonly Func<string, string, int, bool> _save;
    private readonly Func<bool> _delete;

    /// <param name="save">Bekommt Name, Ziel und Wichtigkeit. False heißt, dass es den Namen schon gibt.</param>
    /// <param name="delete">False heißt, dass doch nicht gelöscht wurde.</param>
    public TopicDialog(StudyTopic topic, Func<string, string, int, bool> save, Func<bool> delete)
    {
        InitializeComponent();
        (_save, _delete) = (save, delete);
        (NameBox.Text, GoalBox.Text) = (topic.Name, topic.Goal);
        PriorityBox.ItemsSource = new[] { "Sehr wichtig", "Wichtig", "Randthema" };
        PriorityBox.SelectedIndex = 3 - Math.Clamp(topic.Priority, 1, 3);
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        if (name == "") { ErrorText.Text = "Bitte gib dem Thema einen Namen."; return; }
        if (_save(name, GoalBox.Text.Trim(), 3 - PriorityBox.SelectedIndex)) Close();
        else ErrorText.Text = "Ein Thema mit diesem Namen gibt es schon. Mit „Auswählen“ kannst du die Karten dorthin verschieben.";
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (_delete()) Close();
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();
}
