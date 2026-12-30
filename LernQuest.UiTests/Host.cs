using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;
using LernQuest.App;

namespace LernQuest.UiTests;

/// <summary>Ein gemeinsamer Oberflächen-Thread, denn WPF erlaubt nur eine Application pro Prozess.</summary>
internal static class Host
{
    public const string Collection = "Oberfläche"; // Tests nacheinander, sie teilen sich Ordner und Thread
    public static readonly string Folder = Path.Combine(Path.GetTempPath(), "LernQuestUiTests", Guid.NewGuid().ToString("N"));
    private static readonly string TestKey = @"Software\LernQuestUiTests-" + Guid.NewGuid().ToString("N");
    public static readonly string RunKey = TestKey + @"\Run", SyncKey = TestKey + @"\Sync";
    private static readonly Lazy<Dispatcher> Ui = new(Start);

    public static void Run(Action test)
    {
        Environment.SetEnvironmentVariable("LERNQUEST_DATA", Folder);
        // Echter Autostart und echte Teams-Ordner bleiben außen vor.
        (Autostart.KeyPath, TeamsFolders.KeyPath) = (RunKey, SyncKey);
        Directory.CreateDirectory(Folder);
        ExceptionDispatchInfo? error = null;
        try
        {
            var done = Ui.Value.BeginInvoke(() =>
            {
                try { test(); }
                catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
            });
            Assert.True(done.Task.Wait(TimeSpan.FromSeconds(25)), "Oberfläche hängt");
            error?.Throw();
        }
        finally
        {
            Directory.Delete(Folder, true);
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(TestKey, throwOnMissingSubKey: false);
        }
    }

    private static Dispatcher Start()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            // Bewusst nicht die App-Klasse: Die würde beim Start ein echtes Fenster öffnen.
            new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }.Resources.Source =
                new Uri("pack://application:,,,/LernQuest.App;component/Theme.xaml");
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.Result;
    }
}
