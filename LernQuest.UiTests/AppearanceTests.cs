using System.IO;
using System.Net.Http;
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
        ConnectUntis(main, store: main.Store);
        main.Popups.ChooseExam(exam.Id);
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
                if (tab.Content is PlanView select)
                {
                    Click(select.SelectButton);
                    Click(select.AllButton);
                    Check((FrameworkElement)main.Content, 1024, 680, $"{theme}_Auswahl");
                    Click(select.SelectButton);
                }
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
                (new AiDialog(), 330), (new ExamDialog(store, exam.Date, exam), 620), (new GradeDialog(store, subject.Id), 330), (new TopicDialog(new StudyTopic { Name = "Zelle", Goal = "Du kennst die Zelle." }, (_, _, _) => true, () => true), 370),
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

        // Trennen löscht alles vom PC
        Ui.Confirm = _ => true;
        Click(options.UntisDisconnect);
        Assert.False(Storage.Exists("untis.json"));
        Assert.Empty(new UntisService().Lessons);
        Assert.Equal((false, Visibility.Visible), (main.Untis.Connected, ((TimetableView)main.TimetableTab.Content).EmptyPanel.Visibility));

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
    public void PlanCanBeEdited() => Host.Run(() =>
    {
        var store = new SchoolStore();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var exam = new Exam { SubjectId = store.Data.AddSubject("Physik " + Guid.NewGuid().ToString("N")[..6], 8).Id, Title = "Test", Date = today.AddDays(9),
            Topics = [new() { Name = "Licht", Done = true }, new() { Name = "Schall" }] };
        store.Update(d => d.SaveExam(exam));
        string[] topics = ["Licht", "Schall", "Kraft"];
        store.Studies.Save(new StudySet
        {
            ExamId = exam.Id, PlannedFor = exam.Date, Topics = [.. topics.Select(t => new StudyTopic { Name = t })],
            Days = StudySet.Schedule(topics.Select(t => new StudyTopic { Name = t }), today, exam.Date),
            Cards = [.. topics.SelectMany(t => Enumerable.Range(0, 3).Select(i => new StudyCard(new Card(t + i, t, $"{t} {i}?", ["a", "b"]), t, "", Own: i == 0)))]
        });
        using var popups = new PopupView(store);
        var view = new PlanView(store, popups);
        view.Select(exam.Id);
        StudySet Set() => store.Studies.Load(exam.Id)!;
        List<CheckBox> Boxes(DependencyObject o) => [.. LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>().SelectMany(c => c is CheckBox b ? [b] : Boxes(c))];
        void Tick(CheckBox b, bool on) { b.IsChecked = on; Click(b); }
        var show = Ui.ShowDialog;
        var confirm = Ui.Confirm;
        try
        {
            // Häkchen im Tagesplan: ohne „Auswählen“, die Leiste kommt von selbst
            List<CheckBox> Days() => [.. view.ResultPanel.Children.OfType<Border>().SelectMany(Boxes)];
            List<CheckBox> CardBoxes() => [.. view.ResultPanel.Children.OfType<Expander>().SelectMany(Boxes)];
            Assert.Equal((3, 0, Visibility.Collapsed), (Days().Count, CardBoxes().Count, view.SelectPanel.Visibility));
            Tick(Days()[1], true);
            Assert.Equal(("3 Karten ausgewählt", Visibility.Visible), (view.SelectText.Text, view.SelectPanel.Visibility));
            Assert.Equal([false, true, false], Days().Select(b => b.IsChecked == true));
            Tick(CardBoxes()[5], false); // eine Karte von „Schall“ doch nicht
            Assert.Null(Days()[1].IsChecked);
            Click(view.SelectButton);
            Assert.All(Days(), b => Assert.False(b.IsChecked)); // „Fertig“ hebt die Auswahl auf

            Click(view.SelectButton);
            Assert.False(view.DeleteButton.IsEnabled);
            var boxes = CardBoxes(); // je Thema: Thema, dann drei Karten
            Assert.Equal(12, boxes.Count);
            Tick(boxes[0], true);
            Assert.All(boxes[1..4], b => Assert.True(b.IsChecked));
            Tick(boxes[1], false);
            Assert.Null(boxes[0].IsChecked);
            Assert.Equal("2 Karten ausgewählt", view.SelectText.Text);

            // Abbrechen löscht nichts und behält die Auswahl
            string? question = null;
            Ui.Confirm = q => { question = q; return false; };
            Click(view.DeleteButton);
            Assert.Equal((9, "2 Karten ausgewählt"), (Set().Cards.Count, view.SelectText.Text));
            Assert.DoesNotContain("selbst angelegt", question);
            Tick(CardBoxes()[1], true);
            Ui.Confirm = q => { question = q; return true; };
            Click(view.DeleteButton);
            Assert.Contains("ist 1 Karte, die du selbst", question);
            Assert.Contains("fällt: Licht", question);
            Assert.Equal(["Schall", "Kraft"], Set().Topics.Select(t => t.Name));
            Assert.Equal(["Schall"], exam.Topics.Select(t => t.Name));

            // Verschieben
            boxes = CardBoxes();
            Tick(boxes[1], true);
            Click(view.MoveButton);
            view.MoveButton.ContextMenu.Items.Cast<MenuItem>().Last().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal((2, 4), (Set().Cards.Count(c => c.Topic == "Schall"), Set().Cards.Count(c => c.Topic == "Kraft")));
            Click(view.SelectButton);
            Assert.Equal(Visibility.Collapsed, view.SelectPanel.Visibility);

            // Thema umbenennen, dann löschen
            List<Button> Edits() => [.. Buttons(view.ResultPanel).Where(b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("Thema "))];
            Ui.ShowDialog = (w, _) =>
            {
                var d = (TopicDialog)w;
                d.NameBox.Text = "kraft"; Click(d.SaveButton);
                Assert.Contains("gibt es schon", d.ErrorText.Text);
                d.NameBox.Text = "Akustik"; Click(d.SaveButton);
            };
            Click(Edits()[0]);
            Assert.Equal(("Akustik", "Akustik"), (Set().Topics[0].Name, exam.Topics.Single().Name));
            Ui.ShowDialog = (w, _) => Click(((TopicDialog)w).DeleteButton);
            Click(Edits()[0]);
            Assert.Equal(["Kraft"], Set().Topics.Select(t => t.Name));
            Assert.Empty(exam.Topics);
            Assert.Equal(["Kraft"], new StudyStore().Load(exam.Id)!.Topics.Select(t => t.Name)); // gespeichert
        }
        finally { (Ui.ShowDialog, Ui.Confirm) = (show, confirm); }
        store.Update(d => d.RemoveSubject(exam.SubjectId));
    });

    private static IEnumerable<Button> Buttons(DependencyObject o) =>
        LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>().SelectMany(c => c is Button b ? [b] : Buttons(c));

    [Fact]
    public void WholeMaterialOrOnlyToday() => Host.Run(() =>
    {
        var store = new SchoolStore();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var exam = new Exam { SubjectId = store.Data.AddSubject("Chemie " + Guid.NewGuid().ToString("N")[..6], 8).Id, Title = "Test", Date = today.AddDays(9) };
        store.Update(d => d.SaveExam(exam));
        string[] topics = ["Ethen", "PVC", "Licht"];
        store.Studies.Save(new StudySet
        {
            ExamId = exam.Id, Topics = [.. topics.Select(t => new StudyTopic { Name = t })], PlannedFor = exam.Date,
            Days = [.. topics.Select((t, i) => new StudyDay(today.AddDays(i * 3), [t]))],
            Cards = [.. topics.SelectMany(t => Enumerable.Range(0, 10).Select(i => new StudyCard(new Card(t + i, t, "?", ["a", "b"]), t, "")))]
        });
        using var view = new PopupView(store);
        Assert.Equal(Visibility.Collapsed, view.ScopePanel.Visibility); // Testfragen haben keinen Lernplan
        view.ChooseExam(exam.Id);
        Assert.Equal((Visibility.Visible, true, "Nur was heute dran ist (10 Karten)", "Den ganzen Stoff (30 Karten)"),
            (view.ScopePanel.Visibility, view.TodayButton.IsChecked, view.TodayButton.Content, view.WholeButton.Content));
        Assert.Equal(["Ethen"], view.CurrentCards().Select(c => c.Subject).Distinct());

        view.WholeButton.IsChecked = true; Click(view.WholeButton);
        Assert.Equal(30, view.CurrentCards().Count);
        using (var again = new PopupView(store)) Assert.Equal((30, true), (again.CurrentCards().Count, again.WholeButton.IsChecked)); // nach einem Neustart

        view.TodayButton.IsChecked = true; Click(view.TodayButton);
        Assert.Equal(10, view.CurrentCards().Count);
        view.Settings.StudyExamId = null;
        view.SaveSettings();
        store.Update(d => d.RemoveSubject(exam.SubjectId));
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

    private sealed class FakeUntis(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(answer(request));
    }

    private static void ConnectUntis(MainWindow main, SchoolStore store)
    {
        const string secret = "geheim-4711";
        var monday = DateTime.Today.AddDays(-(((int)DateTime.Today.DayOfWeek + 6) % 7));
        var events = new List<string>();
        void Add(int day, string from, string to, string name, string more = "LOCATION:R 12") =>
            events.Add($"BEGIN:VEVENT\r\nDTSTART:{monday.AddDays(day):yyyyMMdd}T{from}00\r\nDTEND:{monday.AddDays(day):yyyyMMdd}T{to}00\r\nSUMMARY:{name}\r\n{more}\r\nEND:VEVENT\r\n");
        for (var d = 0; d < 5; d++) { Add(d, "0800", "0850", "Mathe"); Add(d, "0855", "0945", "Biologie"); Add(d, "1000", "1050", d % 2 == 0 ? "Englisch" : "Deutsch"); }
        Add(1, "1055", "1145", "Mathe", "DESCRIPTION:Schularbeit"); Add(2, "1055", "1145", "Biologie", "STATUS:CANCELLED");
        Add(3, "1055", "1145", "Religion"); Add(3, "1055", "1145", "Ethik"); Add(4, "1200", "1340", "Sport", "LOCATION:Turnsaal");
        events.Add($"BEGIN:VEVENT\r\nDTSTART;VALUE=DATE:{monday.AddDays(4):yyyyMMdd}\r\nSUMMARY:Sprechtag\r\nEND:VEVENT\r\n");
        var status = System.Net.HttpStatusCode.Forbidden;
        UntisService.Create = () => new(new FakeUntis(_ => new(status) { Content = new StringContent("BEGIN:VCALENDAR\r\n" + string.Concat(events) + "END:VCALENDAR") }));
        var options = main.Options;
        var view = (TimetableView)main.TimetableTab.Content;
        Assert.Equal((Visibility.Visible, Visibility.Collapsed), (view.EmptyPanel.Visibility, view.PlanPanel.Visibility));

        // Abgelehnter Link: Meldung ohne den Link, nichts gespeichert
        options.UntisBox.Password = $"https://schule.webuntis.com/ical?token={secret}";
        Click(options.UntisButton);
        Assert.Equal(Visibility.Visible, options.UntisWarning.Visibility);
        Assert.DoesNotContain(secret, options.UntisWarning.Text);
        Assert.False(Storage.Exists("untis.json"));

        status = System.Net.HttpStatusCode.OK;
        Click(options.UntisButton);
        Assert.True(main.Untis.Connected);
        Assert.Equal("", options.UntisBox.Password);
        var file = System.Text.Encoding.UTF8.GetString(Storage.LoadBytes("untis.json"));
        foreach (var word in new[] { secret, "webuntis", "Mathe", "Turnsaal" }) Assert.DoesNotContain(word, file, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(main.Untis.Lessons, new UntisService().Lessons); // nach einem Neustart noch da

        // Bekannte Fächer werden nicht doppelt angelegt
        string? question = null;
        Ui.Confirm = q => { question = q; return true; };
        Click(view.SubjectsButton);
        Assert.EndsWith("Deutsch, Englisch, Ethik, Religion, Sport", question);
        Assert.Equal(7, store.Data.Subjects.Count);
        Assert.Equal(Visibility.Collapsed, view.SubjectsButton.Visibility);

        // Klick auf die Schularbeit: Fach und Datum sind schon ausgefüllt
        var show = Ui.ShowDialog;
        try
        {
            ExamDialog? dialog = null;
            Ui.ShowDialog = (w, _) => dialog = (ExamDialog)w;
            Click(Blocks(view.WeekGrid).Single(b => ((Lesson)b.Tag).LooksLikeExam));
            Assert.Equal(("Mathe", monday.AddDays(1)), (((Subject)dialog!.SubjectBox.SelectedItem).Name, dialog.DateBox.SelectedDate!.Value));
        }
        finally { Ui.ShowDialog = show; }
    }

    private static IEnumerable<Button> Blocks(DependencyObject o) =>
        LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>().SelectMany(c => c is Button { Tag: Lesson } b ? [b] : Blocks(c));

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
