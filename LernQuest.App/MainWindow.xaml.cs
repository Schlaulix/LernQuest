using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace LernQuest.App;

public partial class MainWindow : Window
{
    private readonly PlanView _plan;
    private bool _quitting;

    public SchoolStore Store { get; } = new();
    public PopupView Popups { get; }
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
        CalendarTab.Content = new CalendarView(Store);
        SubjectsTab.Content = new SubjectsView(Store);
        StatsTab.Content = new StatsView(Store, Popups);
        Popups.CardsWanted += OpenPlan;
        void ShowTheme() => ThemeSwitch.IsChecked = Appearance.Dark;
        Appearance.Changed += ShowTheme;
        ShowTheme();
        Closed += (_, _) => { Appearance.Changed -= ShowTheme; _plan.Cancel(); Popups.Dispose(); };
    }

    private void OnThemeSwitch(object sender, RoutedEventArgs e) => Popups.SetTheme(ThemeSwitch.IsChecked == true ? Theme.Dunkel : Theme.Hell);

    public void Open()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (ShowActivated) Activate(); // im Testmodus keinen Fokus nehmen
    }

    public void OpenPlan(Guid examId)
    {
        Open();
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
