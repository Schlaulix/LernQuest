using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LernQuest.Core;

namespace LernQuest.App;

/// <summary>Start, Status und Einstellungen der Ingame-Pop-ups.</summary>
public partial class PopupView : UserControl, IDisposable
{
    // F12 fehlt absichtlich: Windows reserviert die Taste für Debugger.
    private static readonly Key[] AllowedKeys =
    [
        Key.F1, Key.F2, Key.F3, Key.F4, Key.F5, Key.F6, Key.F7, Key.F8, Key.F9, Key.F10, Key.F11,
        Key.NumPad0, Key.NumPad1, Key.NumPad2, Key.NumPad3, Key.NumPad4,
        Key.NumPad5, Key.NumPad6, Key.NumPad7, Key.NumPad8, Key.NumPad9, Key.Enter
    ];

    private static readonly Dictionary<Corner, string> CornerNames = new()
    {
        [Corner.ObenRechts] = "Oben rechts", [Corner.ObenLinks] = "Oben links",
        [Corner.UntenRechts] = "Unten rechts", [Corner.UntenLinks] = "Unten links"
    };

    private readonly AppSettings _settings;
    private readonly SchoolStore _store;
    private readonly ProgressState _progress = Storage.Load<ProgressState>("fortschritt.json");
    private readonly PopupController _controller;
    private readonly ComboBox[] _keyBoxes;
    private string? _settingsWarning;
    private bool _loading = true;

    public PopupView(SchoolStore store)
    {
        InitializeComponent();
        _store = store;
        _settings = Storage.Load<AppSettings>("einstellungen.json");
        _settings.Repair();
        Appearance.Apply(_settings.Theme);
        ThemeBox.ItemsSource = new Dictionary<Theme, string> { [Theme.System] = "Wie Windows", [Theme.Hell] = "Hell", [Theme.Dunkel] = "Dunkel" };
        ThemeBox.SelectedValue = _settings.Theme;
        _controller = new PopupController(_settings, Scheduler());
        _controller.Changed += Refresh;
        _controller.BeforePopup += () => _controller.UseCards(Scheduler());
        store.Changed += RefreshDecks;
        store.Studies.Changed += RefreshDecks;

        CornerBox.ItemsSource = CornerNames;
        CornerBox.DisplayMemberPath = "Value";
        CornerBox.SelectedValuePath = "Key";
        CornerBox.SelectedValue = _settings.Corner;

        foreach (var _ in _settings.AnswerKeys)
        {
            var box = new ComboBox { Margin = new Thickness(0, 0, 4, 0) };
            box.SelectionChanged += OnKeyChanged;
            KeyPanel.Children.Add(box);
        }
        _keyBoxes = [.. KeyPanel.Children.Cast<ComboBox>(), ContinueBox];
        foreach (var box in _keyBoxes) box.ItemsSource = AllowedKeys;
        ShowSettings();
        _loading = false;
        RefreshDecks();
        ShowOptions();
        Refresh();
        IsVisibleChanged += (_, _) => { if (IsVisible) RefreshDecks(); };
        // Ohne Klick starten, denn ein automatischer Klick würde dem Hauptfenster den Fokus geben.
        if (TestMode.Active) _controller.ShowIn(TimeSpan.FromSeconds(3));
    }

    private sealed record Deck(Guid? ExamId, string Text);

    public ProgressState Progress => _progress;
    public AppSettings Settings => _settings;
    public bool Running => _controller.Running;
    /// <summary>Zu dieser Arbeit sollen Karten angelegt werden.</summary>
    public event Action<Guid>? CardsWanted;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public void SaveSettings() => Storage.Save("einstellungen.json", _settings);

    public void Start()
    {
        if (!Running) _controller.Start();
    }

    public void Toggle()
    {
        if (Running) _controller.Stop(); else _controller.Start();
    }

    public List<Suggestion> Suggestions() =>
        Reminders.Suggest(_store.Data, _store.Studies.Load, _progress, Today, _settings.LeadDays);

    private void ShowSuggestion()
    {
        var s = Suggestions().FirstOrDefault();
        SuggestionTitle.Text = s is null ? "Nichts Dringendes" : $"{_store.NameOf(s.Exam)} {Ui.DaysText(s.Days)}";
        SuggestionText.Text = s is null ? "Trag im Kalender deine nächste Arbeit ein, dann bekommst du hier Vorschläge." : ReminderService.Describe(s);
        SuggestionButton.Content = s?.Kind == SuggestionKind.KartenFehlen ? "Karten anlegen" : "Damit lernen";
        SuggestionButton.Visibility = s is null ? Visibility.Collapsed : Visibility.Visible;
        SuggestionButton.Tag = s;
    }

    private void OnSuggestion(object sender, RoutedEventArgs e)
    {
        if (SuggestionButton.Tag is not Suggestion s) return;
        if (s.Kind == SuggestionKind.KartenFehlen) { CardsWanted?.Invoke(s.Exam.Id); return; }
        ChooseExam(s.Exam.Id);
        Start();
    }

    private void OnOptionChanged(object sender, RoutedEventArgs e)
    {
        _settings.Reminders = RemindersBox.IsChecked == true;
        _settings.StartPopups = StartPopupsBox.IsChecked == true;
        _settings.CloseToTray = CloseToTrayBox.IsChecked == true;
        if (int.TryParse(LeadBox.Text, out var lead)) _settings.LeadDays = lead;
        _settings.Repair();
        SaveSettings();
        ShowOptions();
        ShowSuggestion();
    }

    private void OnAutostartChanged(object sender, RoutedEventArgs e)
    {
        try { Autostart.Enabled = AutostartBox.IsChecked == true; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            _settingsWarning = "Windows lässt den Autostart nicht ändern: " + ex.Message;
            Refresh();
        }
        ShowOptions();
    }

    private void ShowOptions()
    {
        RemindersBox.IsChecked = _settings.Reminders;
        LeadBox.Text = _settings.LeadDays.ToString();
        LeadBox.IsEnabled = _settings.Reminders;
        AutostartBox.IsChecked = Autostart.Enabled;
        StartPopupsBox.IsChecked = _settings.StartPopups;
        StartPopupsBox.IsEnabled = Autostart.Enabled;
        CloseToTrayBox.IsChecked = _settings.CloseToTray;
    }

    public void ChooseExam(Guid examId)
    {
        _settings.StudyExamId = examId;
        Storage.Save("einstellungen.json", _settings);
        RefreshDecks();
    }

    private List<Card> CurrentCards() =>
        _settings.StudyExamId is { } id && _store.Studies.Load(id) is { Cards.Count: > 0 } set
            ? set.CardsFor(Today)
            : Storage.LoadCards();

    private CardScheduler Scheduler() => new(CurrentCards(), _progress, Random.Shared);

    private void RefreshDecks()
    {
        _loading = true;
        var decks = _store.Data.Exams.OrderBy(e => e.Date)
            .Select(e => (Exam: e, Count: _store.Studies.Load(e.Id)?.Cards.Count ?? 0)).Where(x => x.Count > 0)
            .Select(x => new Deck(x.Exam.Id, $"{_store.Data.SubjectOf(x.Exam.SubjectId)?.Name}: {x.Exam.Title} ({x.Count} Karten)"))
            .Append(new Deck(null, "Testfragen")).ToList();
        DeckBox.ItemsSource = decks;
        DeckBox.SelectedItem = decks.FirstOrDefault(d => d.ExamId == _settings.StudyExamId) ?? decks[^1];
        DeckText.Text = decks.Count == 1 ? "Eigene Karten legst du unter „Lernplan“ an."
            : ((Deck)DeckBox.SelectedItem).ExamId is null ? "Das sind nur Beispiele zum Ausprobieren."
            : $"Heute sind {CurrentCards().Count} Karten dran, passend zu deinem Lernplan.";
        _controller.UseCards(Scheduler());
        ShowSuggestion();
        _loading = false;
    }

    private void OnDeckChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || DeckBox.SelectedItem is not Deck deck) return;
        _settings.StudyExamId = deck.ExamId;
        Storage.Save("einstellungen.json", _settings);
        RefreshDecks();
    }

    public void Dispose() => _controller.Dispose();

    private void ShowSettings()
    {
        MinBox.Text = _settings.MinMinutes.ToString();
        MaxBox.Text = _settings.MaxMinutes.ToString();
        for (var i = 0; i < _settings.AnswerKeys.Length; i++) _keyBoxes[i].SelectedItem = _settings.AnswerKeys[i];
        ContinueBox.SelectedItem = _settings.ContinueKey;
    }

    private void Refresh()
    {
        var left = _controller.Remaining;
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        StatusText.Text = !_controller.Running ? "Pausiert"
            : _controller.PopupOpen ? "Pop-up ist offen"
            : $"Nächstes Pop-up in {(int)left.TotalMinutes}:{left.Seconds:00}";
        var cards = _progress.Cards.Values;
        StatsText.Text = $"{cards.Sum(c => c.Correct)} richtig · {cards.Sum(c => c.Wrong)} falsch oder nicht gewusst";
        StartButton.Content = _controller.Running ? "Pause" : "Starten";
        TestButton.IsEnabled = !_controller.PopupOpen;
        WarningText.Text = _settingsWarning ?? _controller.Warning ?? "";
        WarningText.Visibility = WarningText.Text == "" ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnStartStop(object sender, RoutedEventArgs e)
    {
        if (_controller.Running) _controller.Stop(); else _controller.Start();
    }

    private void OnTest(object sender, RoutedEventArgs e) => _controller.ShowIn(TimeSpan.FromSeconds(10));

    private void OnIntervalChanged(object sender, RoutedEventArgs e)
    {
        var before = (_settings.MinMinutes, _settings.MaxMinutes);
        if (int.TryParse(MinBox.Text, out var min) && int.TryParse(MaxBox.Text, out var max))
        {
            _settings.MinMinutes = Math.Min(min, max);
            _settings.MaxMinutes = Math.Max(min, max);
            _settings.Repair();
        }
        ShowSettings();
        if (before == (_settings.MinMinutes, _settings.MaxMinutes)) return;
        Storage.Save("einstellungen.json", _settings);
        if (_controller.Running && !_controller.PopupOpen) _controller.ScheduleNext();
        Refresh();
    }

    private void OnCornerChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _settings.Corner = (Corner)CornerBox.SelectedValue;
        Storage.Save("einstellungen.json", _settings);
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading) SetTheme((Theme)ThemeBox.SelectedValue);
    }

    /// <summary>Für die Auswahl hier und den Schalter oben im Fenster.</summary>
    public void SetTheme(Theme theme)
    {
        if (_settings.Theme == theme) return;
        _settings.Theme = theme;
        ThemeBox.SelectedValue = theme;
        SaveSettings();
        Appearance.Apply(theme);
    }

    private void OnKeyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        var keys = _keyBoxes.Select(b => (Key)b.SelectedItem).ToArray();
        if (keys.Distinct().Count() != keys.Length)
            _settingsWarning = "Jede Taste darf nur einmal vorkommen. Bis dahin gelten die alten Tasten.";
        else
        {
            _settingsWarning = null;
            _settings.AnswerKeys = keys[..^1];
            _settings.ContinueKey = keys[^1];
            Storage.Save("einstellungen.json", _settings);
        }
        Refresh();
    }
}
