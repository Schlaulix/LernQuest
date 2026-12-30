using System.Globalization;
using System.Windows;
using System.Windows.Media;
using LernQuest.Core;

namespace LernQuest.App;

/// <summary>Hält Fächer, Arbeiten und Noten und speichert jede Änderung sofort.</summary>
public sealed class SchoolStore
{
    private const string FileName = "schule.json";

    /// <summary>Helle Blöcke mit dunkler Schrift, wie Stunden in einem Stundenplan.</summary>
    public static readonly Brush[] Palette =
        [.. new[] { "#F9B26B", "#8FC5EE", "#A5D88C", "#F2A3A0", "#CFB2EC", "#F1DC6B", "#86D3C6", "#C6CBD2" }.Select(Brush)];

    public StudyStore Studies { get; } = new();
    public SchoolData Data { get; } = Storage.Load<SchoolData>(FileName);
    public event Action? Changed;

    public SchoolStore() =>
        Data.System ??= RegionInfo.CurrentRegion.TwoLetterISORegionName == "AT"
            ? SchoolSystem.Oesterreich
            : SchoolSystem.DeutschlandNoten;

    public SchoolSystem System => Data.System!.Value;

    // Damit der Kalender in Österreich „Jänner“ sagt.
    public CultureInfo Culture => CultureInfo.GetCultureInfo(System == SchoolSystem.Oesterreich ? "de-AT" : "de-DE");

    public Brush ColorOf(Guid subjectId) =>
        Data.SubjectOf(subjectId) is { } s ? Palette[Math.Abs(s.ColorIndex) % Palette.Length] : Brushes.Gray;

    public string NameOf(Exam exam) => $"{Data.SubjectOf(exam.SubjectId)?.Name}: {exam.Title}";

    public void Update(Action<SchoolData> change)
    {
        var exams = Data.Exams.Select(e => e.Id).ToList();
        change(Data);
        Storage.Save(FileName, Data);
        // Zu gelöschten Arbeiten gehören auch keine Unterlagen und Karten mehr.
        foreach (var id in exams.Where(id => Data.Exams.All(e => e.Id != id))) Studies.Delete(id);
        Changed?.Invoke();
    }

    private static Brush Brush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}

public static class Ui
{
    /// <summary>Austauschbar, damit Tests nicht an einem Dialog hängen bleiben.</summary>
    public static Func<string, bool> Confirm { get; set; } = text =>
        MessageBox.Show(text, "LernQuest", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    public static Action<Window, DependencyObject> ShowDialog { get; set; } = (dialog, owner) =>
    {
        Appearance.Track(dialog);
        dialog.Owner = Window.GetWindow(owner);
        dialog.ShowDialog();
    };

    /// <summary>Liest Zahlen mit Komma oder Punkt. Leer ergibt null und ist gültig.</summary>
    public static bool TryNumber(string text, out double? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v))
            return false;
        value = v;
        return true;
    }

    public static Func<string[]> PickFiles { get; set; } = () =>
    {
        var types = string.Join(";", TextExtractor.Extensions.Select(e => "*" + e));
        var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Unterlagen auswählen", Filter = $"Unterlagen|{types}|Alle Dateien|*.*" };
        return dialog.ShowDialog() == true ? dialog.FileNames : [];
    };

    public static Func<List<string>, string[]> PickTeamsFiles { get; set; } = TeamsFolders.Pick;

    public static string DaysText(int days) => days switch
    {
        0 => "heute", 1 => "morgen", -1 => "gestern", < 0 => $"vor {-days} Tagen", _ => $"in {days} Tagen"
    };
}
