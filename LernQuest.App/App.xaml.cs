using System.Windows;
using System.Windows.Threading;

namespace LernQuest.App;

public partial class App : Application
{
    private const string InstanceName = "LernQuest.App.SingleInstance", ShowName = "LernQuest.App.Show";
    private Mutex? _single;
    private EventWaitHandle? _show;
    private TrayIcon? _tray;
    private ReminderService? _reminders;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var autostart = e.Args.Contains(Autostart.Argument);
        _single = new Mutex(true, InstanceName, out var isFirst);
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName);
        if (!isFirst && !TestMode.Active)
        {
            // Die laufende Instanz nach vorne holen, statt eine zweite zu starten.
            if (!autostart) _show.Set();
            Shutdown();
            return;
        }
        try
        {
            var main = new MainWindow();
            main.Closed += (_, _) => Shutdown();
            if (TestMode.Active) { main.Show(); return; }

            SessionEnding += (_, _) => main.CloseToTray = false; // Windows beim Herunterfahren nicht aufhalten
            Autostart.RepairPath();
            _tray = new TrayIcon(main.Open, main.Popups, main.Quit);
            main.CloseToTray = true;
            main.HiddenToTray += () => _tray.Notify("LernQuest läuft weiter", "Du findest es neben der Uhr. Dort kannst du es auch beenden.", main.Open);
            _reminders = new ReminderService(main.Store, main.Popups, (title, text, exam) => _tray.Notify(title, text, () => main.OpenPlan(exam)));
            ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => Dispatcher.BeginInvoke(main.Open), null, -1, false);

            if (!autostart) main.Show();
            else if (main.Popups.Settings.StartPopups) main.Popups.Start();
            Dispatcher.BeginInvoke(_reminders.Check, DispatcherPriority.ApplicationIdle);
        }
        catch (Exception ex)
        {
            MessageBox.Show("LernQuest konnte nicht starten:\n" + ex.Message, "LernQuest");
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _reminders?.Dispose();
        _tray?.Dispose();
        base.OnExit(e);
    }
}
