using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace LernQuest.App;

public partial class MainWindow : Window
{
    private readonly PlanView _plan;
    private bool _quitting;

    public SchoolStore Store { get; } = new();
    public PopupView Popups { get; }
    public SettingsView Options { get; }
    public UntisService Untis { get; } = new();
    /// <summary>Nur gesetzt, wenn es ein Tray-Symbol gibt. Sonst käme man an das versteckte Fenster nicht mehr heran.</summary>
    public bool CloseToTray { get; set; }
    /// <summary>Wird nur beim ersten Verstecken ausgelöst, damit man weiß, wo die App geblieben ist.</summary>
    public event Action? HiddenToTray;

    public MainWindow()
    {
        InitializeComponent();
        Appearance.Track(this);
        if (TestMode.Active) MoveToSecondScreen();

        PopupTab.Content = Popups = new PopupView(Store);
        PlanTab.Content = _plan = new PlanView(Store, Popups);
        var timetable = new TimetableView(Store, Untis);
        timetable.ConnectWanted += () => { ShowSettings(true); Options!.ShowUntis(); };
        TimetableTab.Content = timetable;
        CalendarTab.Content = new CalendarView(Store);
        SubjectsTab.Content = new SubjectsView(Store);
        StatsTab.Content = new StatsView(Store, Popups);
        Popups.CardsWanted += OpenPlan;
        SettingsHost.Child = Options = new SettingsView(Popups, Untis);
        Options.CloseWanted += () => ShowSettings(false);
        Options.AiWanted += _plan.ChooseAi;
        Appearance.Changed += Options.ShowTheme;
        SizeChanged += (_, _) => FitToScreen();
        StateChanged += (_, _) => FitToScreen();
        Closed += (_, _) => { Appearance.Changed -= Options.ShowTheme; _plan.Cancel(); Untis.Dispose(); Popups.Dispose(); };
    }

    public void ShowSettings(bool show)
    {
        if (show) Options.Reload();
        else if (Keyboard.FocusedElement is TextBox box && Options.IsAncestorOf(box)) SettingsButton.Focus(); // letzte Eingabe übernehmen
        SettingsLayer.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) Options.CloseButton.Focus();
    }

    /// <summary>Maximiert ragt ein Fenster ohne Titelleiste ein paar Pixel über den Bildschirm hinaus. Das gleicht der Rand aus.</summary>
    private void FitToScreen()
    {
        var maximized = WindowState == WindowState.Maximized;
        MaximizeButton.Content = maximized ? "\uE923" : "\uE922";
        MaximizeButton.ToolTip = maximized ? "Verkleinern" : "Maximieren";
        var handle = new WindowInteropHelper(this).Handle;
        var info = new Native.MONITORINFO { Size = Marshal.SizeOf<Native.MONITORINFO>() };
        Root.Margin = maximized && Native.GetWindowRect(handle, out var r) && Native.GetMonitorInfo(Native.MonitorFromWindow(handle, 2), ref info)
            ? Overhang(r, info.Work, VisualTreeHelper.GetDpi(this).DpiScaleX) : default;
    }

    internal static Thickness Overhang(Native.RECT window, Native.RECT screen, double scale) => new(
        Math.Max(0, screen.Left - window.Left) / scale, Math.Max(0, screen.Top - window.Top) / scale,
        Math.Max(0, window.Right - screen.Right) / scale, Math.Max(0, window.Bottom - screen.Bottom) / scale);

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        // Bei offener Auswahlliste schließt Esc nur die Liste.
        if (e.Key != Key.Escape || !SettingsLayer.IsVisible || Keyboard.FocusedElement is ComboBox { IsDropDownOpen: true } or ComboBoxItem) return;
        ShowSettings(false);
        e.Handled = true;
    }

    private void OnSettings(object sender, RoutedEventArgs e) => ShowSettings(SettingsLayer.Visibility != Visibility.Visible);
    private void OnSettingsBackdrop(object sender, MouseButtonEventArgs e) => ShowSettings(false);
    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnCloseButton(object sender, RoutedEventArgs e) => Close();

    public void Open()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (ShowActivated) Activate(); // im Testmodus keinen Fokus nehmen
    }

    public void OpenPlan(Guid examId)
    {
        Open();
        ShowSettings(false);
        Tabs.SelectedItem = PlanTab;
        _plan.Select(examId);
    }

    public void Quit()
    {
        _quitting = true;
        Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_quitting || !CloseToTray || !Popups.Settings.CloseToTray) return;
        e.Cancel = true;
        Hide();
        if (Popups.Settings.TrayHintShown) return;
        Popups.Settings.TrayHintShown = true;
        Popups.SaveSettings();
        HiddenToTray?.Invoke();
    }

    private void MoveToSecondScreen()
    {
        ShowActivated = false;
        SourceInitialized += (_, _) =>
        {
            var info = new Native.MONITORINFO { Size = Marshal.SizeOf<Native.MONITORINFO>() };
            Native.GetMonitorInfo(TestMode.SecondMonitor(), ref info);
            Native.SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, info.Work.Left + 440, info.Work.Top + 200,
                0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        };
        WindowStartupLocation = WindowStartupLocation.Manual;
    }
}
