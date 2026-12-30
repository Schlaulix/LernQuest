using System.Globalization;
using System.Windows.Controls;
using LernQuest.Core;

namespace LernQuest.App;

/// <summary>Eingabe von Note, Testpunkten und Gewichtung. Wird für Arbeiten und einzelne Noten genutzt.</summary>
public partial class GradeEditor : UserControl
{
    private SchoolSystem _system;

    public GradeEditor() => InitializeComponent();

    public void Load(SchoolSystem current, GradeEntry? grade, bool optional)
    {
        // Alte Noten behalten ihr Schulsystem, auch wenn inzwischen ein anderes gewählt ist.
        _system = grade?.System ?? current;
        ValueLabel.Text = _system == SchoolSystem.DeutschlandPunkte ? "Notenpunkte" : "Note";
        var options = GradeScale.For(_system).Options;
        ValueBox.ItemsSource = optional ? options.Prepend(new GradeOption(double.NaN, "", "noch keine")) : options;
        ValueBox.SelectedItem = grade is null ? null : GradeScale.For(_system).Find(grade.Value);
        if (grade is null && optional) ValueBox.SelectedIndex = 0;
        PointsBox.Text = Text(grade?.Points);
        MaxBox.Text = Text(grade?.MaxPoints);
        WeightBox.Text = Text(grade?.Weight ?? 1);
    }

    public bool HasGrade => ValueBox.SelectedItem is GradeOption o && !double.IsNaN(o.Value);

    /// <summary>Schreibt die Eingaben in die Note oder gibt eine Fehlermeldung zurück.</summary>
    public string? Apply(GradeEntry grade)
    {
        if (Validate() is { } error) return error;
        Ui.TryNumber(PointsBox.Text, out var points);
        Ui.TryNumber(MaxBox.Text, out var max);
        Ui.TryNumber(WeightBox.Text, out var weight);
        (grade.System, grade.Value) = (_system, ((GradeOption)ValueBox.SelectedItem).Value);
        (grade.Points, grade.MaxPoints, grade.Weight) = (points, max, weight!.Value);
        return null;
    }

    private string? Validate()
    {
        if (!HasGrade) return "Bitte wähle eine Note.";
        if (!Ui.TryNumber(PointsBox.Text, out var points) || !Ui.TryNumber(MaxBox.Text, out var max) ||
            points is null != max is null || max is <= 0)
            return "Bitte gib bei den Testpunkten beide Zahlen an, z. B. 34 von 48.";
        if (!Ui.TryNumber(WeightBox.Text, out var weight) || weight is null or <= 0)
            return "Die Gewichtung muss größer als 0 sein.";
        return null;
    }

    /// <summary>Punkte ohne Note würden sonst stillschweigend verloren gehen.</summary>
    public bool HasPointsWithoutGrade => !HasGrade && (PointsBox.Text.Trim() != "" || MaxBox.Text.Trim() != "");

    private void OnPointsChanged(object sender, TextChangedEventArgs e) =>
        PercentText.Text = Ui.TryNumber(PointsBox.Text, out var p) && Ui.TryNumber(MaxBox.Text, out var m) && p is not null && m is > 0
            ? $"= {Math.Round(p.Value / m.Value * 100)} %" : "";

    private static string Text(double? v) => v?.ToString("0.##", CultureInfo.GetCultureInfo("de-DE")) ?? "";
}
