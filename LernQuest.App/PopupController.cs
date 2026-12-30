using System.Windows.Input;
using System.Windows.Threading;
using LernQuest.Core;

namespace LernQuest.App;

/// <summary>Steuert Zufallstimer, Pop-up und Tasten.</summary>
public sealed class PopupController : IDisposable
{
    // Schutz davor, dass ein Tastendruck fürs Spiel aus Versehen als Antwort zählt.
    private static readonly TimeSpan InputGuard = TimeSpan.FromMilliseconds(600);

    private readonly AppSettings _settings;
    private CardScheduler _scheduler;
    private readonly HotkeyService _hotkeys = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    private PopupWindow? _popup;
    private Card? _card;
    private bool _answered;
    private DateTime _dueAt, _shownAt;
    private Key[] _keys = [];

    public bool Running { get; private set; }
    public bool PopupOpen => _popup is not null;
    public TimeSpan Remaining => _dueAt - DateTime.UtcNow;
    public string? Warning { get; private set; }
    public event Action? Changed;
    /// <summary>Letzte Gelegenheit, die Karten zu aktualisieren, z. B. weil ein neuer Lerntag begonnen hat.</summary>
    public event Action? BeforePopup;

    public PopupController(AppSettings settings, CardScheduler scheduler)
    {
        _settings = settings;
        _scheduler = scheduler;
        _hotkeys.Pressed += OnKey;
        _timer.Tick += (_, _) =>
        {
            if (!PopupOpen && Remaining <= TimeSpan.Zero) ShowPopup();
            Changed?.Invoke();
        };
    }

    public void Start()
    {
        Running = true;
        ScheduleNext();
        _timer.Start();
        Changed?.Invoke();
    }

    public void Stop()
    {
        Running = false;
        _timer.Stop();
        ClosePopup();
        Changed?.Invoke();
    }

    public void ShowIn(TimeSpan delay)
    {
        if (PopupOpen) return;
        Running = true;
        _dueAt = DateTime.UtcNow + delay;
        _timer.Start();
        Changed?.Invoke();
    }

    /// <summary>Neue Zeitspanne sofort übernehmen.</summary>
    public void ScheduleNext() =>
        _dueAt = DateTime.UtcNow + IntervalPicker.Next(_settings.MinMinutes, _settings.MaxMinutes, Random.Shared);

    /// <summary>Wechselt die Karten. Ein offenes Pop-up bleibt gültig, der Lernstand ist gemeinsam.</summary>
    public void UseCards(CardScheduler scheduler) => _scheduler = scheduler;

    private void ShowPopup()
    {
        BeforePopup?.Invoke();
        if (_scheduler.Next() is not { } next) { Stop(); return; }

        _keys = [.. _settings.AnswerKeys, _settings.ContinueKey];
        // Ohne funktionierende Tasten ließe sich das Pop-up im Spiel nicht mehr schließen.
        if (_hotkeys.Register(_keys) is { } blocked)
        {
            Warning = $"{blocked} ist von einem anderen Programm belegt. Wähle bitte eine andere Taste.";
            ScheduleNext();
            return;
        }

        Warning = Native.IsD3DFullscreen()
            ? "Das letzte Pop-up kam bei echtem Vollbild. Falls du es nicht gesehen hast: Stell das Spiel auf „Randlos“."
            : null;
        _card = next.Shuffled(Random.Shared);
        _answered = !_card.IsQuestion;
        _popup = new PopupWindow(_card, _settings);
        _popup.Show();
        _shownAt = DateTime.UtcNow;
    }

    private void OnKey(int index)
    {
        if (_popup is null || _card is null || DateTime.UtcNow - _shownAt < InputGuard) return;
        var isContinue = index == _keys.Length - 1;

        if (!_answered)
        {
            if (!isContinue && index >= _card.Options!.Length) return;
            int? chosen = isContinue ? null : index;
            _answered = true;
            _scheduler.RecordAnswer(_card, chosen == _card.CorrectIndex);
            Storage.Save("fortschritt.json", _scheduler.State);
            _popup.ShowResult(chosen, _keys[^1]);
        }
        else if (isContinue)
        {
            if (!_card.IsQuestion)
            {
                _scheduler.RecordInfo(_card);
                Storage.Save("fortschritt.json", _scheduler.State);
            }
            ClosePopup();
            ScheduleNext();
        }
        Changed?.Invoke();
    }

    private void ClosePopup()
    {
        _hotkeys.Unregister();
        _popup?.Close();
        _popup = null;
        _card = null;
    }

    public void Dispose()
    {
        Stop();
        _hotkeys.Dispose();
    }
}
