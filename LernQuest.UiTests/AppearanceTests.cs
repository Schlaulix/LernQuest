using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LernQuest.App;
using LernQuest.Core;

namespace LernQuest.UiTests;

/// <summary>Farben und Bildschirmwahl. Zeigt kein einziges Fenster.</summary>
[Collection(Host.Collection)]
public class AppearanceTests
{
    [Fact]
    public void EverythingIsReadableInBothThemes() => Host.Run(() =>
    {
        var store = new SchoolStore();
        var subject = new Subject { Name = "Biologie" };
        var today = DateOnly.FromDateTime(DateTime.Today);
        var exam = new Exam { SubjectId = subject.Id, Title = "Test", Date = today.AddDays(5), Topics = [new() { Name = "Zelle", Done = true }] };
        store.Update(d => { d.Subjects.Add(subject); d.Subjects.Add(new() { Name = "Mathe", ColorIndex = 1 }); d.SaveExam(exam); });
        store.Studies.Save(new StudySet
        {
            ExamId = exam.Id, Materials = [new() { Name = "Zelle.txt", Sections = [new("Seite 1", "Der Zellkern enthält das Erbgut.")] }],
            Topics = [new() { Name = "Zelle", Goal = "Du kennst die Zelle.", Priority = 3 }], Days = [new(today, ["Zelle"])],
            Cards = [new(new Card("a", "Zelle", "Was enthält das Erbgut?", ["Zellkern", "Vakuole"], 0), "Zelle", "Zelle.txt")], PlannedFor = exam.Date, CreatedWith = "Test"
        });
        Storage.Save("fortschritt.json", new ProgressState { Cards = { ["a"] = new() { Box = 1, Correct = 4, Wrong = 2 } }, Days = { [today] = new() { Correct = 4, Wrong = 2 } } });

        var main = new MainWindow();
        var options = main.Options;
        foreach (var (theme, dark) in new[] { (Theme.Hell, false), (Theme.Dunkel, true) })
        {
            options.DarkSwitch.IsChecked = dark; Click(options.DarkSwitch);
            Assert.False(options.SystemThemeBox.IsChecked);
            Assert.Equal((theme, dark), (Storage.Load<AppSettings>("einstellungen.json").Theme, Appearance.Dark));
            foreach (TabItem tab in main.Tabs.Items)
            {
                main.Tabs.SelectedItem = tab;
                (tab.Content as StatsView)?.Refresh(); // füllt sich sonst erst, wenn man sie sieht
                if (tab.Content is PlanView plan)
                    foreach (var topic in plan.ResultPanel.Children.OfType<Expander>()) topic.IsExpanded = true;
                Check((FrameworkElement)main.Content, 1024, 680, $"{theme}_{tab.Name}");
            }
            main.Tabs.SelectedIndex = 0;
            Assert.Equal(Visibility.Collapsed, main.SettingsLayer.Visibility);
            Click(main.SettingsButton);
            Assert.Equal(Visibility.Visible, main.SettingsLayer.Visibility);
            for (var i = 0; i < 30; i++) { Thread.Sleep(10); main.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); } // Schalter gleitet
            Check((FrameworkElement)main.Content, 1024, 720, $"{theme}_Einstellungen");
            Click(options.CloseButton);
            Assert.Equal(Visibility.Collapsed, main.SettingsLayer.Visibility);

            foreach (var (dialog, height) in new (Window, int)[]
            {
                (new AiDialog(), 330), (new ExamDialog(store, exam.Date, exam), 620), (new GradeDialog(store, subject.Id), 330),
                (new CardDialog(["Zelle"], store.Studies.Load(exam.Id)!.Materials, _ => "", _ => { }), 640)
            })
                Check((FrameworkElement)dialog.Content, double.IsNaN(dialog.Width) ? 984 : (int)dialog.Width, height, $"{theme}_{dialog.GetType().Name}");

            // Aufklappende Teile gibt es sonst nur in echten Fenstern
            var tree = new TreeViewItem { Header = "Notizbuch", IsExpanded = true, Items = { new TreeViewItem { Header = new CheckBox { Content = "Seite", IsChecked = null } } } };
            var parts = new StackPanel { Children = { new System.Windows.Controls.Calendar { SelectedDate = DateTime.Today.AddDays(1) }, new ComboBoxItem { Content = "Auswahl", IsSelected = true },
                new TreeView { Items = { tree } }, new RadioButton { Content = "Punkt", IsChecked = true }, new System.Windows.Controls.Primitives.ScrollBar { Height = 60, Maximum = 10, ViewportSize = 5 } } };
            var host = new Window { Content = parts };
            host.SetResourceReference(Control.ForegroundProperty, "Text");
            Check(parts, 300, 480, $"{theme}_Teile");
        }

        // „Wie Windows“ richtet sich nach der Einstellung von Windows
        foreach (var dark in new[] { true, false })
        {
            Appearance.WindowsIsDark = () => dark;
            options.SystemThemeBox.IsChecked = true; Click(options.SystemThemeBox);
            Assert.Equal((dark, dark, Theme.System), (Appearance.Dark, options.DarkSwitch.IsChecked == true, Storage.Load<AppSettings>("einstellungen.json").Theme));
        }

        // Titelleiste: Das Fenster entsteht, bleibt aber unsichtbar
        var handle = new WindowInteropHelper(main).EnsureHandle();
        foreach (var theme in new[] { Theme.Dunkel, Theme.Hell })
        {
            Appearance.Apply(theme);
            Assert.Equal(0, DwmGetWindowAttribute(handle, 20, out var value, 4));
            Assert.Equal(theme == Theme.Dunkel, value != 0);
        }
        Assert.False(main.IsVisible);
        main.Close();
    });

    [Fact]
    public void PopupMovesToTheMonitorInUse() => Host.Run(() =>
    {
        var monitors = new List<IntPtr>();
        Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr _, IntPtr _, IntPtr _) => { monitors.Add(m); return true; }, IntPtr.Zero);
        Assert.Contains(Native.FocusedMonitor(), monitors.Append(IntPtr.Zero));

        var original = PopupWindow.Monitor;
        try
        {
            foreach (var corner in Enum.GetValues<Corner>())
            {
                PopupWindow.Monitor = () => monitors[0];
                var popup = new PopupWindow(new Card("a", "Mathe", "Frage?", ["1", "2"]), new AppSettings { Corner = corner });
                var handle = new WindowInteropHelper(popup).EnsureHandle(); // unsichtbar
                foreach (var monitor in monitors.Concat(monitors.AsEnumerable().Reverse()))
                {
                    PopupWindow.Monitor = () => monitor;
                    popup.Place();
                    Assert.Equal(monitor, Native.MonitorFromWindow(handle, 0));
                    PopupWindow.Monitor = () => IntPtr.Zero; // Fensterwechsel: bleibt, wo es ist
                    popup.Place();
                    Assert.Equal(monitor, Native.MonitorFromWindow(handle, 0));
                }
                Assert.False(popup.IsVisible);
                popup.Close();
            }
        }
        finally { PopupWindow.Monitor = original; }
        Console.WriteLine($"Bildschirme: {monitors.Count}");
    });

    [Fact]
    public void MaximizedWindowFitsTheScreen()
    {
        // Zweiter Bildschirm links, 150 %, Fenster ragt 12 Pixel über, unten liegt die Taskleiste
        var margin = MainWindow.Overhang(new() { Left = -1932, Top = -12, Right = 12, Bottom = 1044 }, new() { Left = -1920, Top = 0, Right = 0, Bottom = 1032 }, 1.5);
        Assert.Equal(new Thickness(8), margin);
        Assert.Equal(default, MainWindow.Overhang(new() { Right = 800, Bottom = 600 }, new() { Right = 1920, Bottom = 1080 }, 1));
    }

    private static void Click(System.Windows.Controls.Primitives.ButtonBase b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    /// <summary>Jeder Text muss sich genug vom Hintergrund abheben.</summary>
    private static void Check(FrameworkElement view, int width, int height, string name)
    {
        void Layout()
        {
            view.Measure(new Size(width, height));
            view.Arrange(new Rect(0, 0, width, height));
            view.UpdateLayout();
        }
        Layout();
        view.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Layout();
        var window = ((SolidColorBrush)Application.Current.FindResource("Window")).Color;
        var problems = new List<string>();
        var texts = 0;
        Walk(view, window, 1);
        Assert.True(texts > 1, name + ": kein Text gefunden");
        Assert.True(problems.Count == 0, $"{name}: {string.Join(" | ", problems)}");

        if (Environment.GetEnvironmentVariable("LERNQUEST_SHOTS") is not { } folder) return;
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var back = new DrawingVisual();
        using (var dc = back.RenderOpen()) dc.DrawRectangle(new SolidColorBrush(window), null, new Rect(0, 0, width, height));
        bitmap.Render(back);
        bitmap.Render(view);
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } }.Save(file);

        void Walk(DependencyObject o, Color behind, double opacity)
        {
            if (o is UIElement { Visibility: not Visibility.Visible }) return;
            if (o is UIElement u) opacity *= u.Opacity;
            var own = o switch { Border b => b.Background, Panel p => p.Background, _ => null };
            if (own is SolidColorBrush { Color.A: 255 } s) behind = s.Color;
            if (own is GradientBrush g) behind = g.GradientStops[^1].Color;
            var (text, brush) = o switch
            {
                TextBlock t => (t.Text, t.Foreground),
                TextBox t => (t.Text, t.Foreground),
                _ => ("", null)
            };
            if (text != "" && opacity > 0.9 && brush is SolidColorBrush f)
            {
                texts++;
                var faint = f.Color == ((SolidColorBrush)Application.Current.FindResource("Faint")).Color; // Tage anderer Monate
                if (Contrast(f.Color, behind) < (faint ? 3 : 4.5)) problems.Add($"„{text}“ {f.Color} auf {behind}");
            }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) Walk(VisualTreeHelper.GetChild(o, i), behind, opacity);
        }
    }

    private static double Contrast(Color a, Color b)
    {
        static double L(Color c)
        {
            static double P(byte v) { var x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
            return 0.2126 * P(c.R) + 0.7152 * P(c.G) + 0.0722 * P(c.B);
        }
        var (x, y) = (L(a), L(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }
}
