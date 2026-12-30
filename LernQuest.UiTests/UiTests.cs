using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LernQuest.App;
using LernQuest.Core;

namespace LernQuest.UiTests;

/// <summary>Bedient die echte Oberfläche außerhalb des sichtbaren Bereichs, ohne Fokus oder Maus zu brauchen.</summary>
[Collection(Host.Collection)]
public class UiTests
{
    private static string Folder => Host.Folder;
    private static readonly string? Shots = Environment.GetEnvironmentVariable("LERNQUEST_SHOTS");
    private static string TestKey => Host.RunKey;
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    [Fact]
    public void WholeFlow() => Host.Run(Run);

    private static void Run()
    {
        var main = new MainWindow();
        ShowHidden(main);
        var cal = (CalendarView)main.CalendarTab.Content;
        var sub = (SubjectsView)main.SubjectsTab.Content;

        // Leerer Start
        main.Tabs.SelectedItem = main.CalendarTab; Idle();
        Assert.False(cal.AddButton.IsEnabled);
        main.Tabs.SelectedItem = main.SubjectsTab; Idle();
        Shot(main, "faecher_leer");

        // Schulsystem und Fächer
        sub.SystemBox.SelectedValue = SchoolSystem.Oesterreich;
        foreach (var name in new[] { "Mathe", "Englisch", "Biologie" }) { sub.NewSubjectBox.Text = name; Click(sub.AddSubjectButton); }
        sub.NewSubjectBox.Text = "mathe"; Click(sub.AddSubjectButton);
        Assert.Contains("gibt es schon", sub.SubjectError.Text);
        Assert.Equal(3, Load().Subjects.Count);
        sub.NewSubjectBox.Text = "";
        Assert.Equal("", sub.SubjectError.Text);

        // Arbeit: Fehler, dann mit Themen speichern
        main.Tabs.SelectedItem = main.CalendarTab; Idle();
        Dialog<ExamDialog>(() => Click(cal.AddButton), d =>
        {
            Click(d.SaveButton);
            Assert.Contains("Fach", d.ErrorText.Text);
            Assert.Equal("Schularbeit", d.TitleBox.Text);
            d.SubjectBox.SelectedItem = d.SubjectBox.Items.Cast<Subject>().First(s => s.Name == "Mathe");
            d.TopicBox.Text = "Bruchrechnen"; Click(d.AddTopicButton);
            ((CheckBox)((DockPanel)d.TopicsPanel.Children[0]).Children[1]).IsChecked = true;
            d.TopicBox.Text = "Gleichungen"; // absichtlich nicht hinzugefügt
            Shot(d, "arbeit");
            Click(d.SaveButton);
        });
        var exam = Assert.Single(Load().Exams);
        Assert.Equal(Today.AddDays(7), exam.Date);
        Assert.Equal([("Bruchrechnen", true), ("Gleichungen", false)], exam.Topics.Select(t => (t.Name, t.Done)));

        // Klick auf einen Tag übernimmt das Datum, drei Arbeiten an einem Tag passen
        foreach (var name in new[] { "Englisch", "Biologie", "Mathe" })
            Dialog<ExamDialog>(() => Click(DayButton(cal, Today)), d =>
            {
                d.SubjectBox.SelectedItem = d.SubjectBox.Items.Cast<Subject>().First(s => s.Name == name);
                d.TitleBox.Text = "Test";
                Click(d.SaveButton);
            });
        Assert.Equal(3, Load().Exams.Count(e => e.Date == Today));
        Shot(main, "kalender");

        // Kalender zeigt immer den richtigen Monat ab Montag
        var before = cal.MonthText.Text;
        for (var i = 0; i < 14; i++)
        {
            Click(cal.NextButton);
            Assert.Equal(DayOfWeek.Monday, Days(cal).First().DayOfWeek);
            Assert.Contains(Days(cal), d => d.Day == 28);
        }
        Click(cal.TodayButton);
        Assert.Equal(before, cal.MonthText.Text);

        // Ergebnis eintragen: Punkte ohne Note werden abgelehnt
        Dialog<ExamDialog>(() => Click(Chip(cal, exam.Id, exam.Date)), d =>
        {
            d.Editor.PointsBox.Text = "34"; d.Editor.MaxBox.Text = "48";
            Assert.Equal("= 71 %", d.Editor.PercentText.Text);
            Click(d.SaveButton);
            Assert.Contains("auch eine Note", d.ErrorText.Text);
            d.Editor.ValueBox.SelectedIndex = 3; // „noch keine“, 1, 2, 3
            d.Editor.WeightBox.Text = "2";
            Click(d.SaveButton);
        });
        var result = Assert.Single(Load().Grades);
        Assert.Equal((3, 2, 34), (result.Value, result.Weight, result.Points));

        // Einzelne Note mit falscher und richtiger Gewichtung
        main.Tabs.SelectedItem = main.SubjectsTab; Idle();
        sub.SubjectList.SelectedItem = sub.SubjectList.Items.Cast<ListBoxItem>().Single(i => (Guid)i.Tag == exam.SubjectId);
        Dialog<GradeDialog>(() => Click(sub.AddGradeButton), d =>
        {
            d.Editor.ValueBox.SelectedIndex = 0;
            d.Editor.WeightBox.Text = "0"; Click(d.SaveButton);
            Assert.Contains("größer als 0", d.ErrorText.Text);
            d.Editor.WeightBox.Text = "0,5";
            Shot(d, "note");
            Click(d.SaveButton);
        });
        Assert.Equal("Gesamt Ø 2,60", sub.OverallText.Text); // (3·2 + 1·0,5) / 2,5
        Shot(main, "faecher");

        // Systemwechsel: alte Noten bleiben, zählen aber nicht
        sub.SystemBox.SelectedValue = SchoolSystem.DeutschlandPunkte;
        Assert.Equal("Noch keine Noten", sub.OverallText.Text);
        Dialog<GradeDialog>(() => Click(sub.AddGradeButton), d =>
        {
            Assert.Equal(16, d.Editor.ValueBox.Items.Count);
            d.Editor.ValueBox.SelectedIndex = 4;
            Click(d.SaveButton);
        });
        Assert.Equal("Gesamt Ø 11,00 P", sub.OverallText.Text);
        Assert.Equal(3, Load().Grades.Count);
        Shot(main, "faecher_punkte");
        sub.SystemBox.SelectedValue = SchoolSystem.Oesterreich;
        Assert.Equal("Gesamt Ø 2,60", sub.OverallText.Text);

        // Neustart liest denselben Stand
        var again = new SubjectsView(new SchoolStore());
        Assert.Equal("Gesamt Ø 2,60", again.OverallText.Text);

        Study(main, exam);
        OwnCards(main, exam);
        RemindersAndStats(main);

        // Löschen nur nach Bestätigung
        var question = "";
        Ui.Confirm = t => { question = t; return false; };
        Click(sub.DeleteSubjectButton);
        Assert.Contains("Arbeiten (2) und Noten (3)", question);
        Assert.Equal(3, Load().Subjects.Count);
        Ui.Confirm = _ => true;
        Click(sub.DeleteSubjectButton);
        Assert.False(File.Exists(Path.Combine(Folder, "lernen", exam.Id.ToString("N") + ".json")));
        Assert.Equal((2, 2, 0), (Load().Subjects.Count, Load().Exams.Count, Load().Grades.Count));

        // Pop-up-Einstellungen über die Auswahlfelder
        main.Tabs.SelectedItem = main.PopupTab; Idle();
        var pop = (PopupView)main.PopupTab.Content;
        main.Options.MinBox.Text = "20"; main.Options.MaxBox.Text = "5";
        main.Options.MaxBox.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
        main.Options.CornerBox.SelectedValue = Corner.UntenLinks;
        main.Options.ContinueBox.SelectedItem = Key.Enter;
        var s = Storage.Load<AppSettings>("einstellungen.json");
        Assert.Equal((5, 20, Corner.UntenLinks, Key.Enter), (s.MinMinutes, s.MaxMinutes, s.Corner, s.ContinueKey));
        main.Options.ContinueBox.SelectedItem = Key.F6; // schon als Antworttaste vergeben
        Assert.Contains("nur einmal", main.Options.KeyWarning.Text);
        Assert.Equal(Key.Enter, Storage.Load<AppSettings>("einstellungen.json").ContinueKey);
        Shot(main, "lernen");

        // Autostart und Tray
        main.Options.AutostartBox.IsChecked = true; Click(main.Options.AutostartBox);
        Assert.True(Autostart.Enabled);
        Assert.True(main.Options.StartPopupsBox.IsEnabled);
        using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(TestKey, writable: true)!)
        {
            Assert.EndsWith("\" --autostart", (string)key.GetValue("LernQuest")!);
            key.SetValue("LernQuest", "\"C:\\gibt\\es\\nicht.exe\" --autostart");
            Autostart.RepairPath();
            Assert.Contains(Environment.ProcessPath!, (string)key.GetValue("LernQuest")!);
        }
        main.Options.AutostartBox.IsChecked = false; Click(main.Options.AutostartBox);
        Assert.False(Autostart.Enabled);

        var hints = 0;
        main.HiddenToTray += () => hints++;
        main.CloseToTray = true;
        for (var i = 0; i < 2; i++)
        {
            main.Close(); Idle();
            Assert.False(main.IsVisible);
            main.Open(); Idle();
            Assert.True(main.IsVisible);
        }
        Assert.Equal(1, hints);
        var closed = false;
        main.Closed += (_, _) => closed = true;
        main.Quit();
        Assert.True(closed);
    }

    private sealed class FakeAi(Func<Task>? wait = null) : IAiClient
    {
        public string Name => "Test-KI";
        public int ChunkCharacters => 6000;
        public async Task<string> CompleteAsync(string system, string user, object schema, CancellationToken ct)
        {
            if (wait is not null) await wait().WaitAsync(ct);
            var s = JsonSerializer.Serialize(schema);
            string[] names = ["Brüche addieren", "Brüche kürzen"];
            return JsonSerializer.Serialize<object>(
                s.Contains("\"facts\"") ? new { topics = names.Select(n => new { name = n, facts = new[] { "Fakt" } }) }
                : s.Contains("\"priority\"") ? new { topics = names.Select((n, i) => new { name = n, priority = 3 - i, goal = $"Du kannst {n}." }) }
                : s.Contains("\"questions\"") ? new
                {
                    questions = Enumerable.Range(0, 6).Select(i => new
                    {
                        topic = names[i % 2], quote = i == 5 ? "steht nirgends im Skript" : "Brüche addiert man mit gleichem Nenner",
                        question = $"Beispielfrage {i}: Was brauchst du zum Addieren?", correct = "Gleiche Nenner",
                        wrong = new[] { "Gleiche Zähler", "Eine Primzahl", "Nichts davon" }, explanation = "Nur gleich große Teile kann man zählen."
                    }),
                    infos = Array.Empty<object>()
                }
                : new
                {
                    answers = user.Split('\n').Select(l => l.Trim()).Where(l => l.EndsWith(") Gleiche Nenner"))
                        .Select((l, i) => new { number = i + 1, answer = l[..1] })
                });
        }
    }

    /// <summary>Unterlagen, Lernplan und Übergabe an die Pop-ups.</summary>
    private static void Study(MainWindow main, Exam exam)
    {
        main.Tabs.SelectedItem = main.PlanTab; Idle();
        var plan = (PlanView)main.PlanTab.Content;
        var pop = (PopupView)main.PopupTab.Content;
        plan.ExamBox.SelectedItem = plan.ExamBox.Items.Cast<object>().Single(i => i.ToString()!.Contains("Mathe: Schularbeit"));
        Assert.False(plan.CreateButton.IsEnabled);
        Shot(main, "plan_leer");

        var good = Path.Combine(Folder, "Brueche.txt");
        File.WriteAllText(good, "Brüche addiert man mit gleichem Nenner. Dafür erweitert man sie auf den Hauptnenner.");
        Ui.PickFiles = () => [good, Path.Combine(Folder, "alt.doc")];
        Click(plan.AddFilesButton); Wait(plan);
        Assert.Contains("altes Office-Format", plan.MessageText.Text);
        Assert.Single(plan.FilesPanel.Children);

        plan.FocusBox.Text = "Addieren";
        plan.FocusBox.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));

        // Fehler der KI wird angezeigt, danach geht es weiter
        AiSettings.Create = (_, _) => throw new AiException("Kein Modell");
        Click(plan.CreateButton); Wait(plan);
        Assert.Equal("Kein Modell", plan.MessageText.Text);
        Assert.True(plan.CreateButton.IsEnabled);

        // Abbrechen ändert nichts
        AiSettings.Create = (_, _) => Task.FromResult<IAiClient>(new FakeAi(() => Task.Delay(-1)));
        Click(plan.CreateButton);
        Assert.False(plan.CreateButton.IsEnabled);
        Assert.Equal(Visibility.Visible, plan.ProgressPanel.Visibility);
        Shot(main, "plan_laeuft");
        Click(plan.CancelButton); Wait(plan);
        Assert.StartsWith("Abgebrochen", plan.MessageText.Text);
        Assert.Contains("Testfragen", pop.DeckBox.SelectedItem.ToString());

        // Erfolg: Karten landen in den Pop-ups
        AiSettings.Create = (_, _) => Task.FromResult<IAiClient>(new FakeAi());
        Click(plan.CreateButton); Wait(plan);
        Assert.Equal("Fertig: 5 Karten. Sie kommen ab jetzt in den Pop-ups. 1 unsichere wurden aussortiert.", plan.MessageText.Text);
        Assert.Contains("Mathe: Schularbeit (5 Karten)", pop.DeckBox.SelectedItem.ToString());
        Assert.Equal(["Bruchrechnen", "Gleichungen"], Load().Exams.Single(e => e.Id == exam.Id).Topics.Select(t => t.Name)); // eigene bleiben
        var first = plan.ResultPanel.Children.OfType<Expander>().First();
        first.IsExpanded = true;
        Shot(main, "plan");
        var row = (DockPanel)((Panel)first.Content).Children[0];
        Click((Button)row.Children[0]);
        Assert.Contains("(4 Karten)", pop.DeckBox.SelectedItem.ToString());

        // Neu erstellen fragt nach, ein neuer SchoolStore liest denselben Stand
        Ui.Confirm = _ => false;
        Click(plan.CreateButton); Wait(plan);
        var saved = new SchoolStore().Studies.Load(exam.Id)!;
        Assert.Equal((4, "Addieren", "Test-KI", exam.Date), (saved.Cards.Count, saved.Focus, saved.CreatedWith, saved.PlannedFor));
        Assert.Equal(Today, saved.Days[0].Date);

        // Key wird nur verschlüsselt gespeichert
        Dialog<AiDialog>(() => Click(plan.AiButton), d =>
        {
            d.ProviderBox.SelectedValue = AiProvider.Claude;
            Click(d.SaveButton);
            Assert.Contains("API-Key", d.ErrorText.Text);
            d.KeyBox.Password = "test-schluessel";
            Shot(d, "ki");
            Click(d.SaveButton);
        });
        Assert.DoesNotContain("test-schluessel", File.ReadAllText(Path.Combine(Folder, "ki.json")));
        Assert.Equal("test-schluessel", AiSettings.Unprotect(AiSettings.Load().ClaudeKeyProtected));
        Assert.Contains("an Anthropic geschickt", plan.AiText.Text);
        Dialog<AiDialog>(() => Click(plan.AiButton), d =>
        {
            d.ProviderBox.SelectedValue = AiProvider.OpenRouter;
            Assert.Equal(("", "openrouter/free"), (d.KeyBox.Password, d.ModelBox.Text));
            d.KeyBox.Password = "zweiter-schluessel";
            Shot(d, "ki_openrouter");
            Click(d.SaveButton);
        });
        Assert.Equal(("test-schluessel", "zweiter-schluessel"),
            (AiSettings.Unprotect(AiSettings.Load().ClaudeKeyProtected), AiSettings.Unprotect(AiSettings.Load().OpenRouterKeyProtected)));
        Assert.Contains("an OpenRouter", plan.AiText.Text);
        main.Tabs.SelectedItem = main.PopupTab;
        Shot(main, "lernen_karten");
        main.Tabs.SelectedItem = main.SubjectsTab; Idle();
    }

    private static void OwnCards(MainWindow main, Exam exam)
    {
        main.Tabs.SelectedItem = main.PlanTab; Idle();
        var plan = (PlanView)main.PlanTab.Content;
        StudySet Saved() => new SchoolStore().Studies.Load(exam.Id)!;

        Dialog<CardDialog>(() => Click(plan.AddCardButton), d =>
        {
            Click(d.SaveButton);
            Assert.Contains("Thema", d.ErrorText.Text);
            d.TopicBox.Text = "Prozent";
            d.TextBox.Text = "Wie viel sind 50 % von 80?";
            d.CorrectBox.Text = "40";
            Click(d.SaveButton);
            Assert.Contains("falsche Antwort", d.ErrorText.Text);
            d.Wrong1Box.Text = "40"; Click(d.SaveButton);
            Assert.Contains("nur einmal", d.ErrorText.Text);
            d.Wrong1Box.Text = "50";
            Shot(d, "karte");
            Click(d.NextButton);
            Assert.Equal(("", "", "Prozent"), (d.TextBox.Text, d.CorrectBox.Text, d.TopicBox.Text));
            d.InfoRadio.IsChecked = true;
            d.TextBox.Text = "Prozent heißt „von hundert“.";
            Click(d.SaveButton);
        });
        Assert.Equal((6, 2), (Saved().Cards.Count, Saved().Cards.Count(c => c.Own)));
        Assert.Contains(Saved().Days, x => x.Topics.Contains("Prozent"));

        // Ändern ersetzt die Karte
        var open = plan.ResultPanel.Children.OfType<Expander>().Last();
        Assert.Equal("Prozent (2)", open.Header);
        open.IsExpanded = true; Idle();
        Dialog<CardDialog>(() => Click((Button)((DockPanel)((Panel)open.Content).Children[0]).Children[1]), d =>
        {
            Assert.Equal(("40", "50"), (d.CorrectBox.Text, d.Wrong1Box.Text));
            d.Wrong2Box.Text = "30";
            Click(d.SaveButton);
        });
        Assert.Equal(3, Saved().Cards.Single(c => c.Own && c.Card.IsQuestion).Card.Options!.Length);
        Assert.True(plan.ResultPanel.Children.OfType<Expander>().Last().IsExpanded);
        Shot(main, "plan_eigene");

        // Ein neuer KI-Plan lässt eigene Karten stehen
        Ui.Confirm = t => { Assert.Contains("4 KI-Karten", t); return true; };
        Click(plan.CreateButton); Wait(plan);
        Assert.Equal((7, 2), (Saved().Cards.Count, Saved().Cards.Count(c => c.Own)));
    }

    private static void RemindersAndStats(MainWindow main)
    {
        var pop = (PopupView)main.PopupTab.Content;
        var sent = new List<(string Title, string Text, Guid Exam)>();
        using var service = new ReminderService(main.Store, pop, (a, b, c) => sent.Add((a, b, c)));
        service.Check(); service.Check(); // zweimal am selben Tag meldet nur einmal
        var note = Assert.Single(sent);
        Assert.EndsWith("Test heute", note.Title);
        Assert.Equal("Dazu fehlen noch Karten oder Unterlagen. Dazu kommen 2 weitere Arbeiten.", note.Text);

        main.Tabs.SelectedItem = main.PopupTab; Idle();
        Assert.Equal(note.Title, pop.SuggestionTitle.Text);
        Shot(main, "lernen_vorschlag");
        Click(pop.SuggestionButton);
        Assert.Same(main.PlanTab, main.Tabs.SelectedItem);
        Assert.Contains("Test (heute)", ((PlanView)main.PlanTab.Content).ExamBox.SelectedItem.ToString());

        main.Tabs.SelectedItem = main.StatsTab; Idle();
        Shot(main, "statistik_leer");
        main.Tabs.SelectedItem = main.PopupTab; Idle();
        var cards = main.Store.Data.Exams.SelectMany(e => main.Store.Studies.Load(e.Id)?.Cards ?? []).Select(c => c.Card).Where(c => c.IsQuestion).ToList();
        var play = new CardScheduler(cards, pop.Progress, new Random(1));
        foreach (var (ago, right, wrong) in new[] { (12, 3, 4), (9, 6, 2), (6, 2, 0), (5, 0, 3), (2, 9, 3), (0, 8, 1) })
        {
            for (var i = 0; i < wrong; i++) play.RecordAnswer(cards[i % 2], false, Today.AddDays(-ago));
            for (var i = 0; i < right; i++) play.RecordAnswer(cards[2 + i % 3], true, Today.AddDays(-ago));
        }
        main.Tabs.SelectedItem = main.StatsTab; Idle();
        var stats = (StatsView)main.StatsTab.Content;
        Assert.Equal(["26", "73 %", "6"], stats.Tiles.Children.Cast<Border>().Select(b => ((TextBlock)((Panel)b.Child).Children[1]).Text));
        Assert.Equal(2, stats.WeakPanel.Children.Count);
        Shot(main, "statistik");
        stats.TableExpander.IsExpanded = true; Idle();
        Shot(main, "statistik_tabelle");
        main.Tabs.SelectedItem = main.SubjectsTab; Idle();
    }

    private static void Wait(PlanView plan)
    {
        for (var i = 0; i < 500 && !plan.Work.IsCompleted; i++) { Thread.Sleep(10); Idle(); }
        Assert.True(plan.Work.IsCompletedSuccessfully);
        Idle();
    }

    private static SchoolData Load() =>
        JsonSerializer.Deserialize<SchoolData>(File.ReadAllText(Path.Combine(Folder, "schule.json")), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    private static void Dialog<T>(Action open, Action<T> use) where T : Window
    {
        var shown = false;
        Ui.ShowDialog = (w, _) =>
        {
            shown = true;
            var closed = false;
            w.Closed += (_, _) => closed = true;
            ShowHidden(w);
            use((T)w);
            Assert.True(closed, "Dialog blieb offen: " + (w.FindName("ErrorText") as TextBlock)?.Text);
        };
        open();
        Assert.True(shown);
        Idle();
    }

    private static IEnumerable<Button> CellButtons(CalendarView c) =>
        c.DaysGrid.Children.Cast<Border>().Select(b => (Button)((Grid)b.Child).Children[0]);
    private static IEnumerable<DateOnly> Days(CalendarView c) => CellButtons(c).Select(b => (DateOnly)b.Tag);
    private static Button DayButton(CalendarView c, DateOnly d) => CellButtons(c).Single(b => (DateOnly)b.Tag == d);

    private static Button Chip(CalendarView c, Guid exam, DateOnly date)
    {
        if (!Days(c).Contains(date)) Click(c.NextButton);
        return c.DaysGrid.Children.Cast<Border>().SelectMany(b => ((StackPanel)((Grid)b.Child).Children[1]).Children.Cast<Button>())
            .Single(b => b.Tag is Guid g && g == exam);
    }

    private static void Click(ButtonBase b)
    {
        Assert.True(b.IsEnabled);
        b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Idle();
    }

    private static void ShowHidden(Window w)
    {
        (w.ShowActivated, w.ShowInTaskbar, w.WindowStartupLocation) = (false, false, WindowStartupLocation.Manual);
        (w.Left, w.Top) = (-20000, -20000);
        w.Show();
        Idle();
    }

    private static void Idle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void Shot(Window w, string name)
    {
        if (Shots is null) return;
        Idle();
        var root = (FrameworkElement)w.Content;
        var size = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(w.Background, null, size);
            dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, size);
        }
        var bmp = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bmp) } };
        using var file = File.Create(Path.Combine(Shots, name + ".png"));
        png.Save(file);
    }
}
