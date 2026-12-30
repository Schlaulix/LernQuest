using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace LernQuest.App;

/// <summary>Alle Einstellungen an einem Ort. Jede Änderung gilt und speichert sofort.</summary>
public partial class SettingsView : UserControl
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

    private readonly PopupView _popups;
    private readonly AppSettings _settings;
    private readonly UntisService _untis;
    private readonly ComboBox[] _keyBoxes;
    private bool _loading = true;

    public event Action? CloseWanted, AiWanted;

    public SettingsView(PopupView popups, UntisService untis)
    {
        InitializeComponent();
        _popups = popups;
        _settings = popups.Settings;
        _untis = untis;
        untis.Changed += ShowUntisState;

        CornerBox.ItemsSource = CornerNames;
        CornerBox.DisplayMemberPath = "Value";
        CornerBox.SelectedValuePath = "Key";
        foreach (var _ in _settings.AnswerKeys)
        {
            var box = new ComboBox { Margin = new Thickness(0, 0, 4, 0) };
            box.SelectionChanged += OnKeyChanged;
            KeyPanel.Children.Add(box);
        }
        _keyBoxes = [.. KeyPanel.Children.Cast<ComboBox>(), ContinueBox];
        foreach (var box in _keyBoxes) box.ItemsSource = AllowedKeys;
        Reload();
    }

    /// <summary>Zeigt den gespeicherten Stand, z. B. beim Öffnen.</summary>
    public void Reload()
    {
        _loading = true;
        CornerBox.SelectedValue = _settings.Corner;
        for (var i = 0; i < _settings.AnswerKeys.Length; i++) _keyBoxes[i].SelectedItem = _settings.AnswerKeys[i];
        ContinueBox.SelectedItem = _settings.ContinueKey;
        _loading = false;
        Warn(KeyWarning, "");
        Warn(AutostartWarning, "");
        ShowInterval();
        ShowOptions();
        ShowTheme();
        UntisBox.Clear();
        ShowUntisState();
        AiText.Text = AiSettings.Load().Description;
    }

    public void ShowTheme()
    {
        DarkSwitch.IsChecked = Appearance.Dark;
        SystemThemeBox.IsChecked = _settings.Theme == Theme.System;
    }

    private void SetTheme(Theme theme)
    {
        _settings.Theme = theme;
        _popups.SaveSettings();
        Appearance.Apply(theme);
        ShowTheme();
    }

    private void ShowInterval() => (MinBox.Text, MaxBox.Text) = (_settings.MinMinutes.ToString(), _settings.MaxMinutes.ToString());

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

    private static void Warn(TextBlock box, string text)
    {
        box.Text = text;
        box.Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible;
    }

    // Wer selbst umschaltet, will nicht mehr der Windows-Einstellung folgen.
    private void OnDarkSwitch(object sender, RoutedEventArgs e) => SetTheme(DarkSwitch.IsChecked == true ? Theme.Dunkel : Theme.Hell);

    private void OnSystemTheme(object sender, RoutedEventArgs e) =>
        SetTheme(SystemThemeBox.IsChecked == true ? Theme.System : Appearance.Dark ? Theme.Dunkel : Theme.Hell);

    private void OnIntervalChanged(object sender, RoutedEventArgs e)
    {
        var before = (_settings.MinMinutes, _settings.MaxMinutes);
        if (int.TryParse(MinBox.Text, out var min) && int.TryParse(MaxBox.Text, out var max))
        {
            _settings.MinMinutes = Math.Min(min, max);
            _settings.MaxMinutes = Math.Max(min, max);
            _settings.Repair();
        }
        ShowInterval();
        if (before == (_settings.MinMinutes, _settings.MaxMinutes)) return;
        _popups.SaveSettings();
        _popups.IntervalChanged();
    }

    private void OnCornerChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _settings.Corner = (Corner)CornerBox.SelectedValue;
        _popups.SaveSettings();
    }

    private void OnKeyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        var keys = _keyBoxes.Select(b => (Key)b.SelectedItem).ToArray();
        if (keys.Distinct().Count() != keys.Length)
        {
            Warn(KeyWarning, "Jede Taste darf nur einmal vorkommen. Bis dahin gelten die alten Tasten.");
            return;
        }
        Warn(KeyWarning, "");
        _settings.AnswerKeys = keys[..^1];
        _settings.ContinueKey = keys[^1];
        _popups.SaveSettings();
        _popups.OptionsChanged();
    }

    private void OnOptionChanged(object sender, RoutedEventArgs e)
    {
        _settings.Reminders = RemindersBox.IsChecked == true;
        _settings.StartPopups = StartPopupsBox.IsChecked == true;
        _settings.CloseToTray = CloseToTrayBox.IsChecked == true;
        if (int.TryParse(LeadBox.Text, out var lead)) _settings.LeadDays = lead;
        _settings.Repair();
        _popups.SaveSettings();
        ShowOptions();
        _popups.OptionsChanged();
    }

    private void OnAutostartChanged(object sender, RoutedEventArgs e)
    {
        Warn(AutostartWarning, "");
        try { Autostart.Enabled = AutostartBox.IsChecked == true; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            Warn(AutostartWarning, "Windows lässt den Autostart nicht ändern: " + ex.Message);
        }
        ShowOptions();
    }

    public void ShowUntis()
    {
        UpdateLayout();
        UntisButton.BringIntoView();
        UntisBox.Focus();
    }

    private void ShowUntisState()
    {
        UntisText.Text = _untis.Connected
            ? "Verbunden. Link und Stundenplan sind verschlüsselt auf diesem PC gespeichert. LernQuest liest nur und schickt nichts davon an die KI."
            : "Öffne WebUntis im Browser und klick links unten auf dein Profil. Wähle unter „Freigaben“ die Option „Kalender publizieren“, dann „Standard“, und kopiere den Link hierher. Der Link ist geheim wie ein Passwort: Gib ihn niemandem weiter.";
        UntisConnect.Visibility = _untis.Connected ? Visibility.Collapsed : Visibility.Visible;
        UntisDisconnect.Visibility = _untis.Connected ? Visibility.Visible : Visibility.Collapsed;
        UntisButton.IsEnabled = UntisBox.IsEnabled = !_untis.Busy;
        UntisButton.Content = _untis.Busy ? "Verbinde …" : "Verbinden";
        Warn(UntisWarning, _untis.Error);
    }

    private async void OnUntisConnect(object sender, RoutedEventArgs e)
    {
        if (UntisBox.Password.Trim() == "") { Warn(UntisWarning, "Füge zuerst den Link ein."); return; }
        await _untis.ConnectAsync(UntisBox.Password);
        if (_untis.Connected) UntisBox.Clear();
    }

    private void OnUntisKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        OnUntisConnect(sender, e);
    }

    private void OnUntisDisconnect(object sender, RoutedEventArgs e)
    {
        if (Ui.Confirm("Link und Stundenplan von diesem PC löschen? Deine Fächer und Arbeiten bleiben.")) _untis.Disconnect();
    }

    private void OnAi(object sender, RoutedEventArgs e)
    {
        AiWanted?.Invoke();
        AiText.Text = AiSettings.Load().Description;
    }

    private void OnClose(object sender, RoutedEventArgs e) => CloseWanted?.Invoke();
}
