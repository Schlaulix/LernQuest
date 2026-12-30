using System.Windows;
using System.Windows.Markup;
using LernQuest.Core;

namespace LernQuest.App;

/// <summary>Einzelne Note ohne Arbeit im Kalender, z. B. Mitarbeit oder Referat.</summary>
public partial class GradeDialog : Window
{
    private readonly SchoolStore _store;
    private readonly Guid _subjectId;
    private readonly GradeEntry? _existing;

    public GradeDialog(SchoolStore store, Guid subjectId, GradeEntry? existing = null)
    {
        InitializeComponent();
        (_store, _subjectId, _existing) = (store, subjectId, existing);
        Language = XmlLanguage.GetLanguage(store.Culture.Name);
        Title = (existing is null ? "Neue Note in " : "Note in ") + store.Data.SubjectOf(subjectId)?.Name;
        TitleBox.Text = existing?.Title ?? "Mitarbeit";
        DateBox.SelectedDate = (existing?.Date ?? DateOnly.FromDateTime(DateTime.Today)).ToDateTime(default);
        DeleteButton.Visibility = existing is null ? Visibility.Collapsed : Visibility.Visible;
        Editor.Load(store.System, existing, optional: false);
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var grade = new GradeEntry { SubjectId = _subjectId, Title = TitleBox.Text.Trim() };
        if (_existing is not null) grade.Id = _existing.Id;
        var error = grade.Title == "" ? "Bitte gib an, wofür die Note ist."
            : DateBox.SelectedDate is null ? "Bitte wähle ein Datum."
            : Editor.Apply(grade);
        if (error is not null) { ErrorText.Text = error; return; }
        grade.Date = DateOnly.FromDateTime(DateBox.SelectedDate!.Value);
        _store.Update(d => d.SaveGrade(grade));
        Close();
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (!Ui.Confirm($"Note „{_existing!.Title}“ löschen?")) return;
        _store.Update(d => d.Grades.RemoveAll(g => g.Id == _existing.Id));
        Close();
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();
}
