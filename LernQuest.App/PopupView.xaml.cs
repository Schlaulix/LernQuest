using System.Windows;
using System.Windows.Controls;
using LernQuest.Core;

namespace LernQuest.App;

/// <summary>Start, Status und Einstellungen der Ingame-Pop-ups.</summary>
public partial class PopupView : UserControl, IDisposable
{
    private readonly AppSettings _settings;
    private readonly SchoolStore _store;
    private readonly ProgressState _progress = Storage.Load<ProgressState>("fortschritt.json");
    private readonly PopupController _controller;
    private bool _loading = true;

    public PopupView(SchoolStore store)
    {
        InitializeComponent();
        _store = store;
        _settings = Storage.Load<AppSettings>("einstellungen.json");
        _settings.Repair();
        Appearance.Apply(_settings.Theme);
        _controller = new PopupController(_settings, Scheduler());
        _controller.Changed += Refresh;
        _controller.BeforePopup += () => _controller.UseCards(Scheduler());
        store.Changed += RefreshDecks;
        store.Studies.Changed += RefreshDecks;

        _loading = false;
        RefreshDecks();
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

    /// <summary>Tasten oder Erinnerungen wurden geändert.</summary>
    public void OptionsChanged()
    {
        ShowSuggestion();
        Refresh();
    }

    public void IntervalChanged()
    {
        if (_controller.Running && !_controller.PopupOpen) _controller.ScheduleNext();
        Refresh();
    }

    public void ChooseExam(Guid examId)
    {
        _settings.StudyExamId = examId;
        Storage.Save("einstellungen.json", _settings);
        RefreshDecks();
    }

    private StudySet? CurrentSet() =>
        _settings.StudyExamId is { } id && _store.Studies.Load(id) is { Cards.Count: > 0 } set ? set : null;

    internal List<Card> CurrentCards() =>
        CurrentSet() is not { } set ? Storage.LoadCards()
            : _settings.WholeMaterial ? [.. set.Cards.Select(c => c.Card)]
            : set.CardsFor(Today);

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
            : _settings.WholeMaterial ? "Alle Themen kommen gemischt dran, egal was heute im Lernplan steht."
            : "Das sind die Themen, die laut Lernplan bis heute dran sind.";
        var set = CurrentSet();
        ScopePanel.Visibility = set is null ? Visibility.Collapsed : Visibility.Visible;
        if (set is not null)
        {
            TodayButton.Content = $"Nur was heute dran ist ({Count(set.CardsFor(Today).Count)})";
            WholeButton.Content = $"Den ganzen Stoff ({Count(set.Cards.Count)})";
            (TodayButton.IsChecked, WholeButton.IsChecked) = (!_settings.WholeMaterial, _settings.WholeMaterial);
        }
        _controller.UseCards(Scheduler());
        ShowSuggestion();
        _loading = false;
    }

    private static string Count(int cards) => cards == 1 ? "1 Karte" : $"{cards} Karten";

    private void OnScope(object sender, RoutedEventArgs e)
    {
        _settings.WholeMaterial = WholeButton.IsChecked == true;
        SaveSettings();
        RefreshDecks();
    }

    private void OnDeckChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || DeckBox.SelectedItem is not Deck deck) return;
        _settings.StudyExamId = deck.ExamId;
        Storage.Save("einstellungen.json", _settings);
        RefreshDecks();
    }

    public void Dispose() => _controller.Dispose();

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
        KeysText.Text = $"Antworten mit {string.Join(", ", _settings.AnswerKeys)}, weiter mit {_settings.ContinueKey}. Die Tasten sind nur belegt, solange ein Pop-up offen ist. "
            + "Stell dein Spiel am besten auf „Randlos“ oder „Fenstermodus“.";
        WarningText.Text = _controller.Warning ?? "";
        WarningText.Visibility = WarningText.Text == "" ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnStartStop(object sender, RoutedEventArgs e)
    {
        if (_controller.Running) _controller.Stop(); else _controller.Start();
    }

    private void OnTest(object sender, RoutedEventArgs e) => _controller.ShowIn(TimeSpan.FromSeconds(10));
}
