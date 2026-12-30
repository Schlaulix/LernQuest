using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LernQuest.Core;

namespace LernQuest.App;

/// <summary>Unterlagen hochladen, Lernplan erstellen und ansehen.</summary>
public partial class PlanView : UserControl
{
    private sealed record ExamItem(Exam Exam, string Text);

    private readonly SchoolStore _store;
    private readonly PopupView _popups;
    private CancellationTokenSource? _running;
    private bool _refreshing, _importing;
    private bool Busy => _running is not null || _importing;
    private readonly HashSet<string> _open = []; // aufgeklappte Themen
    private bool _selecting;
    private readonly HashSet<string> _picked = []; // Ids der angehakten Karten
    private readonly List<(CheckBox Box, List<string> Ids)> _topicChecks = [];
    private readonly List<CheckBox> _cardChecks = [];

    /// <summary>Läuft gerade eine Erstellung, lässt sich hier auf ihr Ende warten.</summary>
    public Task Work { get; private set; } = Task.CompletedTask;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    private Exam? Selected => (ExamBox.SelectedItem as ExamItem)?.Exam;

    public PlanView(SchoolStore store, PopupView popups)
    {
        InitializeComponent();
        (_store, _popups) = (store, popups);
        store.Changed += Refresh;
        IsVisibleChanged += (_, _) => { if (IsVisible) Refresh(); };
        Refresh();
    }

    public void Select(Guid examId)
    {
        if (!Busy && ExamBox.Items.Cast<ExamItem>().FirstOrDefault(i => i.Exam.Id == examId) is { } item) ExamBox.SelectedItem = item;
    }

    public void Cancel() => _running?.Cancel();

    private StudySet SetOf(Exam exam) => _store.Studies.Load(exam.Id) ?? new StudySet { ExamId = exam.Id };

    private void Refresh()
    {
        _refreshing = true;
        var before = Selected?.Id;
        var items = _store.Data.Exams.Where(e => e.Date >= Today || _store.Studies.Has(e.Id)).OrderBy(e => e.Date < Today).ThenBy(e => e.Date)
            .Select(e => new ExamItem(e, $"{_store.Data.SubjectOf(e.SubjectId)?.Name}: {e.Title} ({Ui.DaysText(e.DaysUntil(Today))})")).ToList();
        ExamBox.ItemsSource = items;
        ExamBox.SelectedItem = items.FirstOrDefault(i => i.Exam.Id == before) ?? items.FirstOrDefault();
        _refreshing = false;
        ShowExam();
    }

    private void ShowExam()
    {
        var exam = Selected;
        var busy = Busy;
        var set = exam is null ? new StudySet() : SetOf(exam);
        if (exam is not null && set.Topics.Count > 0 && set.PlannedFor != exam.Date)
        {
            // Termin wurde verschoben: Tage neu verteilen, Karten bleiben.
            (set.Days, set.PlannedFor) = (StudySet.Schedule(set.Topics, Today, exam.Date), exam.Date);
            _store.Studies.Save(set);
        }

        ExamBox.IsEnabled = !busy;
        AddFilesButton.IsEnabled = TeamsButton.IsEnabled = OneNoteButton.IsEnabled = FocusBox.IsEnabled = AiButton.IsEnabled = exam is not null && !busy;
        AddCardButton.IsEnabled = exam is not null && !busy;
        if (busy || set.Cards.Count == 0) _selecting = false;
        if (!_selecting) _picked.Clear();
        _picked.IntersectWith(set.Cards.Select(c => c.Card.Id));
        SelectButton.IsEnabled = !busy;
        SelectButton.Visibility = set.Cards.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        SelectButton.Content = _selecting ? "Fertig" : "Auswählen";
        SelectPanel.Visibility = _selecting ? Visibility.Visible : Visibility.Collapsed;
        _topicChecks.Clear();
        _cardChecks.Clear();
        CreateButton.IsEnabled = !busy && set.Materials.Any(m => m.Characters > 0);
        CreateButton.Content = set.Cards.Any(c => !c.Own) ? "Mit KI neu erstellen" : "Mit KI erstellen";
        ProgressPanel.Visibility = _running is not null ? Visibility.Visible : Visibility.Collapsed;
        AiText.Text = AiSettings.Load().Description;
        FocusBox.Text = set.Focus;

        FilesPanel.Children.Clear();
        foreach (var m in set.Materials) FilesPanel.Children.Add(FileRow(set, m, busy));
        DropHint.Visibility = set.Materials.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        ResultPanel.Children.Clear();
        EmptyText.Text = exam is null ? "Trag zuerst im Kalender eine Arbeit ein. Dann kannst du hier Karten dazu anlegen."
            : set.Cards.Count == 0 && set.Materials.Count > 0 ? "Klick auf „Karte anlegen“. Deine Unterlagen stehen dann daneben, und du kannst markierte Stellen und Zeichnungen übernehmen."
            : set.Cards.Count == 0 ? "Leg mit „Karte anlegen“ deine ersten Fragen an. LernQuest verteilt die Themen auf die Tage bis zur Arbeit und fragt dich beim Spielen ab." : "";
        if (exam is not null && set.Cards.Count > 0) ShowPlan(set);
        ShowSelection();
    }

    private DockPanel FileRow(StudySet set, Material m, bool busy)
    {
        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
        var remove = SmallButton("Entfernen", () => { set.Materials.Remove(m); _store.Studies.Save(set); ShowExam(); });
        remove.IsEnabled = !busy;
        DockPanel.SetDock(remove, Dock.Right);
        row.Children.Add(remove);
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = m.Name, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = m.Name });
        text.Children.Add(Muted($"{m.Characters:N0} Zeichen" + (m.EmptySections == 0 ? "" : $", {m.EmptySections} Seiten ohne lesbaren Text")
            + m.Pictures.Count switch { 0 => "", 1 => ", 1 Bild", var n => $", {n} Bilder" }));
        row.Children.Add(text);
        return row;
    }

    private void ShowPlan(StudySet set)
    {
        if (set.Cards.Any(c => !c.Own)) ResultPanel.Children.Add(Muted($"Erstellt mit {set.CreatedWith}. KI kann Fehler machen: Ändere oder entferne Karten, die nicht stimmen.", new Thickness(0, 0, 0, 10)));
        foreach (var day in set.Days)
        {
            var box = new StackPanel();
            box.Children.Add(new TextBlock
            {
                Text = $"{day.Date.ToString("dddd, d. MMMM", _store.Culture)} · {Ui.DaysText(day.Date.DayNumber - Today.DayNumber)}",
                FontWeight = FontWeights.SemiBold
            }.Paint(TextBlock.ForegroundProperty, day.Date == Today ? "AccentText" : "Text"));
            if (day.Review) box.Children.Add(new TextBlock { Text = "Alles wiederholen", Margin = new Thickness(0, 4, 0, 0) });
            else
                foreach (var topic in set.Topics.Where(t => day.Topics.Contains(t.Name)))
                {
                    var mastery = set.Mastery(topic.Name, _popups.Progress);
                    var line = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
                    var state = Muted(mastery is { } v ? $"{Math.Round(v * 100)} % sitzt" : "");
                    var change = SmallButton("Ändern", () => EditTopic(topic.Name));
                    change.IsEnabled = !Busy;
                    System.Windows.Automation.AutomationProperties.SetName(change, $"Thema {topic.Name} ändern");
                    state.Margin = new Thickness(8, 3, 0, 0);
                    DockPanel.SetDock(change, Dock.Right);
                    DockPanel.SetDock(state, Dock.Right);
                    line.Children.Add(change);
                    line.Children.Add(state);
                    var ids = set.Cards.Where(c => c.Topic == topic.Name).Select(c => c.Card.Id).ToList();
                    var check = new CheckBox { Tag = topic.Name, IsEnabled = !Busy, VerticalContentAlignment = VerticalAlignment.Center, Content = new TextBlock { Text = topic.Name, TextWrapping = TextWrapping.Wrap } };
                    check.Click += (_, _) => PickTopic(topic.Name, ids, check.IsChecked == true);
                    _topicChecks.Add((check, ids));
                    line.Children.Add(check);
                    box.Children.Add(line);
                    if (topic.Goal != "") box.Children.Add(Muted(topic.Goal, new Thickness(23, 0, 0, 0)));
                }
            ResultPanel.Children.Add(new Border
            {
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 8, 12, 10), Margin = new Thickness(0, 0, 0, 8), Child = box
            }.Paint(Border.BackgroundProperty, "Surface").Paint(Border.BorderBrushProperty, "Line"));
        }

        ResultPanel.Children.Add(new TextBlock { Text = $"Karten ({set.Cards.Count})", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 6) });
        foreach (var topic in set.Topics)
        {
            var cards = set.Cards.Where(c => c.Topic == topic.Name).ToList();
            var list = new StackPanel { Margin = new Thickness(24, 4, 0, 8) };
            foreach (var c in cards)
            {
                var row = CardRow(set, c);
                if (_selecting)
                {
                    var check = new CheckBox { Tag = c.Card.Id, Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Top };
                    System.Windows.Automation.AutomationProperties.SetName(check, c.Card.Text);
                    check.Click += (_, _) => Pick([c.Card.Id], check.IsChecked == true);
                    row.Children.Insert(0, check);
                    _cardChecks.Add(check);
                }
                list.Children.Add(row);
            }
            object header = $"{topic.Name} ({cards.Count})";
            if (_selecting)
            {
                var all = new CheckBox { Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                System.Windows.Automation.AutomationProperties.SetName(all, $"Alle Karten zu {topic.Name}");
                all.Click += (_, _) => Pick(cards.Select(c => c.Card.Id), all.IsChecked == true);
                header = new StackPanel { Orientation = Orientation.Horizontal, Children = { all, new TextBlock { Text = (string)header, VerticalAlignment = VerticalAlignment.Center } } };
                _topicChecks.Add((all, [.. cards.Select(c => c.Card.Id)]));
            }
            var expander = new Expander { Header = header, Content = list, Margin = new Thickness(0, 0, 0, 4), IsExpanded = _open.Contains(topic.Name) };
            expander.Expanded += (_, _) => _open.Add(topic.Name);
            expander.Collapsed += (_, _) => _open.Remove(topic.Name);
            ResultPanel.Children.Add(expander);
        }
    }

    private void Pick(IEnumerable<string> ids, bool on)
    {
        if (on) _picked.UnionWith(ids); else _picked.ExceptWith(ids);
        ShowSelection();
    }

    /// <summary>Ein Häkchen im Tagesplan schaltet die Auswahl von selbst ein.</summary>
    private void PickTopic(string topic, List<string> ids, bool on)
    {
        if (on) _picked.UnionWith(ids); else _picked.ExceptWith(ids);
        if (_selecting) { ShowSelection(); return; }
        _selecting = true;
        ShowExam();
        _topicChecks.FirstOrDefault(c => topic.Equals(c.Box.Tag)).Box?.Focus(); // die Ansicht ist neu, die Tastatur bleibt am selben Thema
    }

    private void ShowSelection()
    {
        foreach (var c in _cardChecks) c.IsChecked = _picked.Contains((string)c.Tag);
        foreach (var (box, ids) in _topicChecks)
        {
            var on = ids.Count(_picked.Contains);
            box.IsChecked = on == 0 ? false : on == ids.Count ? true : null;
        }
        SelectText.Text = _picked.Count == 0 ? "Hake Karten oder ganze Themen an." : $"{Cards(_picked.Count)} ausgewählt";
        DeleteButton.IsEnabled = MoveButton.IsEnabled = _picked.Count > 0;
        AllButton.Content = _picked.Count > 0 && _picked.Count == _cardChecks.Count ? "Keine" : "Alle";
    }

    private static string Cards(int count) => count == 1 ? "1 Karte" : $"{count} Karten";

    /// <summary>Fragt nach und löscht. Themen ohne Karten verschwinden aus dem Lernplan und aus der Arbeit im Kalender.</summary>
    private bool Delete(string what, HashSet<string> ids)
    {
        if (Selected is not { } exam || Busy) return false;
        var set = SetOf(exam);
        var own = set.Cards.Count(c => c.Own && ids.Contains(c.Card.Id));
        var gone = set.Cards.GroupBy(c => c.Topic).Where(g => g.All(c => ids.Contains(c.Card.Id))).Select(g => g.Key).ToList();
        if (!Ui.Confirm($"{what} löschen? Das lässt sich nicht rückgängig machen."
            + (own > 0 ? $"\n\nDarunter {(own == 1 ? "ist 1 Karte" : $"sind {own} Karten")}, die du selbst angelegt oder geändert hast." : "")
            + (gone.Count > 0 ? $"\n\nGanz aus dem Lernplan {(gone.Count == 1 ? "fällt" : "fallen")}: {string.Join(", ", gone)}." : ""))) return false;
        gone = set.RemoveCards(ids, Today, exam.Date);
        _store.Studies.Save(set);
        // Sonst würde die KI das Thema beim nächsten Mal als Wunsch verstehen.
        if (exam.Topics.Any(t => gone.Contains(t.Name))) _store.Update(_ => exam.Topics.RemoveAll(t => gone.Contains(t.Name)));
        ShowExam();
        return true;
    }

    private void EditTopic(string name)
    {
        if (Selected is not { } exam || Busy) return;
        var set = SetOf(exam);
        if (set.Topics.FirstOrDefault(t => t.Name == name) is not { } topic) return;
        Ui.ShowDialog(new TopicDialog(topic, (newName, goal, priority) =>
        {
            if (!set.EditTopic(topic, newName, goal, priority, Today, exam.Date)) return false;
            _store.Studies.Save(set);
            if (_open.Remove(name)) _open.Add(newName);
            if (newName != name && exam.Topics.Any(t => t.Name == name))
                _store.Update(_ => { foreach (var t in exam.Topics.Where(t => t.Name == name)) t.Name = newName; });
            return true;
        }, () => Delete($"Das Thema „{name}“ mit {(set.Cards.Count(c => c.Topic == name) is var n && n == 1 ? "1 Karte" : $"{n} Karten")}",
            [.. set.Cards.Where(c => c.Topic == name).Select(c => c.Card.Id)])), this);
        ShowExam();
    }

    private void OnSelect(object sender, RoutedEventArgs e)
    {
        _selecting = !_selecting;
        ShowExam();
    }

    private void OnSelectAll(object sender, RoutedEventArgs e) =>
        Pick(_cardChecks.Select(c => (string)c.Tag).ToList(), (string)AllButton.Content == "Alle");

    private void OnDeleteSelected(object sender, RoutedEventArgs e) => Delete(Cards(_picked.Count), [.. _picked]);

    private void OnMoveSelected(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } exam) return;
        var set = SetOf(exam);
        var menu = new ContextMenu { PlacementTarget = MoveButton };
        foreach (var topic in set.Topics.Select(t => t.Name))
        {
            var item = new MenuItem { Header = new TextBlock { Text = topic } }; // als Text, sonst verschluckt das Menü Unterstriche
            item.Click += (_, _) =>
            {
                set.MoveCards(_picked, topic, Today, exam.Date);
                _store.Studies.Save(set);
                _open.Add(topic);
                _picked.Clear();
                ShowExam();
            };
            menu.Items.Add(item);
        }
        MoveButton.ContextMenu = menu;
        menu.IsOpen = MoveButton.IsVisible; // im Test ohne Fenster bleibt es zu
    }

    private DockPanel CardRow(StudySet set, StudyCard c)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var remove = SmallButton("Entfernen", () =>
        {
            set.RemoveCard(c.Card.Id, Today, Selected!.Date);
            _store.Studies.Save(set);
            ShowExam();
        });
        var edit = SmallButton("Ändern", () => EditCard(c));
        remove.Visibility = _selecting ? Visibility.Collapsed : Visibility.Visible;
        remove.IsEnabled = edit.IsEnabled = !Busy;
        DockPanel.SetDock(remove, Dock.Right);
        DockPanel.SetDock(edit, Dock.Right);
        row.Children.Add(remove);
        row.Children.Add(edit);
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = c.Card.Text, TextWrapping = TextWrapping.Wrap });
        if (c.Card.IsQuestion)
            text.Children.Add(new TextBlock { Text = "Antwort: " + c.Card.Options![c.Card.CorrectIndex], FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(Muted(c.Card.Image is null ? c.Source : c.Source + " · mit Bild"));
        row.Children.Add(text);
        return row;
    }

    private void EditCard(StudyCard? existing)
    {
        if (Selected is not { } exam) return;
        var set = SetOf(exam);
        var topics = exam.Topics.Select(t => t.Name).Concat(set.Topics.Select(t => t.Name)).Distinct(StringComparer.CurrentCultureIgnoreCase);
        Ui.ShowDialog(new CardDialog(topics, set.Materials, png => StudyStore.SavePicture(exam.Id, png), card =>
        {
            set.SaveCard(card, Today, exam.Date);
            _store.Studies.Save(set);
            // Mit der ersten eigenen Karte lösen echte Fragen die Testfragen ab.
            if (_popups.Settings.StudyExamId is null) _popups.ChooseExam(exam.Id);
        }, existing), this);
        ShowExam();
    }

    private sealed record Import(Material Material, List<byte[]> Pictures);

    private Task AddFilesAsync(string[] paths) => paths.Length == 0 ? Task.CompletedTask : ImportAsync("Unterlagen werden gelesen …", (add, _) =>
    {
        foreach (var path in paths) add(Path.GetFileName(path), () => new Import(TextExtractor.Extract(path), []));
    });

    /// <summary>Liest im Hintergrund und speichert danach alles auf einmal. Fehler bei einer Unterlage halten die anderen nicht auf.</summary>
    private async Task ImportAsync(string text, Action<Action<string, Func<Import>>, IProgress<string>> read)
    {
        if (Selected is not { } exam || Busy) return;
        var errors = new List<string>();
        var imports = new List<Import>();
        _importing = true;
        ShowExam();
        Message(text); // Dateien aus Teams müssen oft erst geladen werden
        var progress = new Progress<string>(t => { if (_importing) Message(t); });
        void Add(string name, Func<Import> open)
        {
            try { imports.Add(open()); }
            catch (ExtractionException ex) { if (ex.Message != "") errors.Add(ex.Message); }
            catch (Exception ex) { errors.Add($"„{name}“ konnte nicht übernommen werden: {ex.Message}"); }
        }
        try
        {
            await Task.Run(() => read(Add, progress));
        }
        catch (ExtractionException ex) { errors.Add(ex.Message); }
        catch (Exception ex) { errors.Add("Die Unterlagen konnten nicht gelesen werden: " + ex.Message); }

        try
        {
            if (imports.Count > 0 && _store.Data.Exams.Any(e => e.Id == exam.Id)) // sonst wurde die Arbeit inzwischen gelöscht
            {
                var set = SetOf(exam);
                foreach (var (material, pictures) in imports)
                {
                    material.Pictures = [.. pictures.Select(p => StudyStore.SavePicture(exam.Id, p))];
                    set.Materials.RemoveAll(m => m.Name == material.Name); // neue Fassung ersetzt die alte
                    set.Materials.Add(material);
                }
                _store.Studies.Save(set);
            }
        }
        catch (Exception ex) { errors.Add("Speichern hat nicht geklappt: " + ex.Message); }
        _importing = false;
        ShowExam();
        Message(string.Join("\n", errors), error: true);
    }

    /// <summary>Holt Text, Seitenbilder und angehängte Dateien der gewählten OneNote-Seiten.</summary>
    private Task AddOneNoteAsync(IReadOnlyList<OneNotePick> picks) => picks.Count == 0 ? Task.CompletedTask : ImportAsync("OneNote wird gelesen …", (add, progress) =>
    {
        var folder = Path.Combine(Path.GetTempPath(), "LernQuest", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            using var app = OneNoteClient.Create();
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < picks.Count; i++)
            {
                var (id, name) = picks[i];
                if (picks.Count > 1) progress.Report($"OneNote: Seite {i + 1} von {picks.Count}");
                OneNotePage? page = null;
                add(name, () =>
                {
                    page = OneNoteXml.Page(app.PageXml(id));
                    var material = page.ToMaterial(name);
                    List<byte[]> pictures = [];
                    if (page.HasPictures)
                        try
                        {
                            var file = Path.Combine(folder, i + ".xps");
                            app.ExportXps(id, file);
                            pictures = Pictures.FromXps(file);
                        }
                        catch (Exception ex) when (material.Characters > 0) // dann wenigstens den Text behalten
                        {
                            add(name, () => throw new ExtractionException($"Von „{name}“ kam nur der Text an, die Bilder nicht: {ex.Message}"));
                        }
                    // Eine Seite, die nur Dateien enthält, ist kein Fehler. Der Seitentitel allein ist noch kein Inhalt.
                    if (material.Characters == 0 && pictures.Count == 0)
                        throw new ExtractionException(page.Attachments.Count > 0 ? "" : $"Die Seite „{name}“ ist in OneNote leer.");
                    return new Import(material, pictures);
                });
                foreach (var file in page?.Attachments ?? [])
                {
                    var title = files.Add(file.Name) ? file.Name : $"{Path.GetFileNameWithoutExtension(file.Name)} ({name}){Path.GetExtension(file.Name)}";
                    add(title, () => file.CachePath is { } path && File.Exists(path) ? new Import(TextExtractor.Extract(path, title), [])
                        : throw new ExtractionException($"„{file.Name}“ ist in OneNote noch nicht geladen. Öffne dort einmal die Seite „{name}“ und versuch es noch einmal."));
                }
            }
        }
        finally
        {
            try { Directory.Delete(folder, true); }
            catch (IOException) { } // bleibt im Temp-Ordner, stört nicht
        }
    });

    internal async Task AddDroppedAsync(IDataObject data)
    {
        if (Selected is null || Busy) return;
        if (data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) { await AddFilesAsync(files); return; }

        var folder = Path.Combine(Path.GetTempPath(), "LernQuest", Guid.NewGuid().ToString("N"));
        try
        {
            if (DroppedFiles.Has(data) && DroppedFiles.Save(data, folder) is { Count: > 0 } saved) await AddFilesAsync([.. saved]);
            else Message("Dieses Programm gibt beim Ziehen keine Datei weiter, sondern nur Text oder einen Link. Nimm dafür „Aus Teams“ oder „Aus OneNote“.", error: true);
        }
        catch (Exception ex) { Message("Die Datei ließ sich nicht herüberziehen: " + ex.Message, error: true); }
        finally
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
            catch (IOException) { } // bleibt im Temp-Ordner, stört nicht
        }
    }

    private async Task CreateAsync()
    {
        if (Selected is not { } exam) return;
        SaveFocus();
        var old = SetOf(exam);
        var replaced = old.Cards.Count(c => !c.Own);
        if (replaced > 0 && !Ui.Confirm($"Der neue Lernplan ersetzt {replaced} KI-Karten und den Lernstand dazu. Deine eigenen Karten bleiben. Weiter?")) return;

        using var cancel = _running = new CancellationTokenSource();
        Message("");
        ShowExam();
        ProgressText.Text = "KI wird gestartet";
        Progress.Value = 0;
        IAiClient? ai = null;
        try
        {
            ai = await AiSettings.Create(AiSettings.Load(), cancel.Token);
            var progress = new Progress<GenerationProgress>(p => { Progress.Value = p.Fraction; ProgressText.Text = p.Text; });
            var request = new StudyRequest(_store.Data.SubjectOf(exam.SubjectId)?.Name ?? "", exam.Title, 
                // Themen aus dem letzten Lernplan zählen nicht als Vorgabe, sonst würde neuer Stoff aussortiert.
                [.. exam.Topics.Select(t => t.Name).Where(n => old.Topics.All(t => t.Name != n))],
                old.Focus, old.Materials, Today, exam.Date);
            var generator = new StudyGenerator(ai, Random.Shared);
            var (set, report) = await Task.Run(() => generator.RunAsync(request, progress, cancel.Token));
            if (_store.Data.Exams.All(e => e.Id != exam.Id)) return; // Arbeit wurde inzwischen gelöscht

            set.ExamId = exam.Id;
            set.KeepOwnCards(old, Today, exam.Date);
            _store.Studies.Save(set);
            _popups.ChooseExam(exam.Id);
            if (exam.Topics.Count == 0)
                _store.Update(_ => exam.Topics = [.. set.Topics.Where(t => t.Priority > 0).Select(t => new Topic { Name = t.Name })]);
            Message($"Fertig: {report.Created} Karten. Sie kommen ab jetzt in den Pop-ups."
                + (report.Rejected > 0 ? $" {report.Rejected} unsichere wurden aussortiert." : "")
                + (report.SkippedParts > 0 ? $" Achtung: Bei {report.SkippedParts} Schritten kam keine brauchbare Antwort, dort kann Stoff fehlen." : ""));
        }
        catch (OperationCanceledException) { Message("Abgebrochen. Es wurde nichts geändert."); }
        catch (AiException ex) { Message(ex.Message, error: true); }
        catch (Exception ex) { Message("Unerwarteter Fehler: " + ex.Message, error: true); }
        finally
        {
            _running = null;
            ShowExam();
            if (ai is IAsyncDisposable d) await d.DisposeAsync();
            else (ai as IDisposable)?.Dispose();
        }
    }

    private void SaveFocus()
    {
        if (Selected is not { } exam || SetOf(exam) is var set && set.Focus == FocusBox.Text.Trim()) return;
        set.Focus = FocusBox.Text.Trim();
        _store.Studies.Save(set);
    }

    private void Message(string text, bool error = false)
    {
        MessageText.Text = text;
        MessageText.Paint(TextBlock.ForegroundProperty, error ? "Danger" : "Text");
    }

    private void OnExamChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshing) return;
        _selecting = false;
        Message("");
        ShowExam();
    }

    private void OnAddFiles(object sender, RoutedEventArgs e) => Work = AddFilesAsync(Ui.PickFiles());
    private void OnAddCard(object sender, RoutedEventArgs e) => EditCard(null);
    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        Work = AddDroppedAsync(e.Data);
    }
    private void OnTeams(object sender, RoutedEventArgs e)
    {
        var folders = TeamsFolders.Find();
        if (folders.Count == 0) Message(TeamsFolders.HowTo);
        else Work = AddFilesAsync(Ui.PickTeamsFiles(folders));
    }
    private void OnOneNote(object sender, RoutedEventArgs e)
    {
        var dialog = new OneNoteDialog();
        Ui.ShowDialog(dialog, this);
        Work = AddOneNoteAsync(dialog.Result);
    }
    private void OnCreate(object sender, RoutedEventArgs e) => Work = CreateAsync();
    private void OnCancel(object sender, RoutedEventArgs e) => Cancel();
    private void OnFocusLost(object sender, RoutedEventArgs e) => SaveFocus();
    private void OnAiSettings(object sender, RoutedEventArgs e) => ChooseAi();

    public void ChooseAi()
    {
        Ui.ShowDialog(new AiDialog(), this);
        AiText.Text = AiSettings.Load().Description;
    }

    private static Button SmallButton(string text, Action click)
    {
        var b = new Button { Content = text, FontSize = 12, Padding = new Thickness(8, 3, 8, 3), VerticalAlignment = VerticalAlignment.Top, Style = (Style)Application.Current.FindResource("Quiet") };
        b.Click += (_, _) => click();
        return b;
    }

    private TextBlock Muted(string text, Thickness margin = default) =>
        new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = margin }.Paint(TextBlock.ForegroundProperty, "Muted");
}
