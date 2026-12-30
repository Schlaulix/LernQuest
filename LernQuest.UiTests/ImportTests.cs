using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LernQuest.App;
using LernQuest.Core;
using ComData = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace LernQuest.UiTests;

/// <summary>Import aus Teams, OneNote und per Ziehen. Öffnet kein einziges Fenster.</summary>
[Collection(Host.Collection)]
public class ImportTests
{
    private const string Ns = "xmlns:one=\"http://schemas.microsoft.com/office/onenote/2013/onenote\"";
    private const string Content = "Der Zellkern enthält das Erbgut und steuert alle Vorgänge in der Zelle.";
    private static string Folder => Host.Folder;

    [Fact]
    public void ImportFlow() => Host.Run(Run);

    [Fact]
    public void OpenRouterSettings() => Host.Run(() =>
    {
        var d = new AiDialog();
        d.ProviderBox.SelectedValue = AiProvider.OpenRouter;
        Assert.Equal("openrouter/free", d.ModelBox.Text);
        Click(d.SaveButton);
        Assert.Contains("API-Key", d.ErrorText.Text);
        d.KeyBox.Password = "test-schluessel";
        Shot((FrameworkElement)d.Content, 480, 330, "ki_openrouter");
        Click(d.SaveButton);
        Assert.DoesNotContain("test-schluessel", File.ReadAllText(Path.Combine(Folder, "ki.json")));
        var saved = AiSettings.Load();
        Assert.Equal((AiProvider.OpenRouter, "test-schluessel"), (saved.Provider, AiSettings.Unprotect(saved.OpenRouterKeyProtected)));
        Assert.Contains("an OpenRouter", saved.Description);
        Assert.Equal("test-schluessel", new AiDialog().KeyBox.Password);
        Assert.IsType<OpenRouterClient>(AiSettings.Create(saved, default).Result);
    });

    private static void Run()
    {
        var store = new SchoolStore();
        using var popups = new PopupView(store);
        var plan = new PlanView(store, popups);
        Assert.False(plan.TeamsButton.IsEnabled || plan.OneNoteButton.IsEnabled); // ohne Arbeit
        var subject = new Subject { Name = "Biologie" };
        var exam = new Exam { SubjectId = subject.Id, Title = "Test", Date = DateOnly.FromDateTime(DateTime.Today).AddDays(5) };
        store.Update(d => { d.Subjects.Add(subject); d.SaveExam(exam); });
        string[] Names() => [.. (store.Studies.Load(exam.Id)?.Materials ?? []).Select(m => m.Name)];

        // Teams: erst Anleitung, dann nur vorhandene Team-Ordner, OneDrive der Schule danach, privates OneDrive nie
        Click(plan.TeamsButton); Wait(plan);
        Assert.Contains("Synchronisieren", plan.MessageText.Text);
        var team = Directory.CreateDirectory(Path.Combine(Folder, "5b - Dateien")).FullName;
        var school = Directory.CreateDirectory(Path.Combine(Folder, "OneDrive Schule")).FullName;
        foreach (var (name, type, path) in new[] { ("a", "personal", Folder), ("b", "mysite", school), ("c", "teamsite", team), ("d", "teamsite", team), ("e", "teamsite", team + "weg") })
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(TeamsFolders.KeyPath + "\\" + name);
            key.SetValue("LibraryType", type); key.SetValue("MountPoint", path);
        }
        var file = Path.Combine(team, "Zelle.txt");
        File.WriteAllText(file, Content);
        List<string>? offered = null;
        Ui.PickTeamsFiles = f => { offered = f; return [file]; };
        Click(plan.TeamsButton); Wait(plan);
        Assert.Equal([team, school], offered);
        Assert.Equal(["Zelle.txt"], Names());
        Assert.Equal("", plan.MessageText.Text);

        // OneNote: Seite mit Text, Seite nur mit Dateien, eine davon noch nicht geladen
        var cache = Path.Combine(Folder, "0001.bin");
        File.WriteAllText(cache, Content);
        var fake = new FakeOneNote(new()
        {
            ["p1"] = $"<one:Page {Ns}><one:T><![CDATA[{Content}]]></one:T></one:Page>",
            ["p2"] = $"<one:Page {Ns}><one:InsertedFile preferredName=\"Blatt.txt\" pathCache=\"{cache}\"/><one:InsertedFile preferredName=\"Folien.pptx\"/></one:Page>",
            ["z1"] = $"<one:Page {Ns}><one:T><![CDATA[Skizze]]></one:T><one:InkDrawing/></one:Page>",
            ["z2"] = $"<one:Page {Ns}><one:InkDrawing/></one:Page>",
            ["leer"] = $"<one:Page {Ns}><one:Title><one:T><![CDATA[]]></one:T></one:Title></one:Page>"
        });
        OneNoteClient.Create = () => fake;
        Ui.ShowDialog = (w, _) =>
        {
            var d = (OneNoteDialog)w;
            WaitFor(d.Loading);
            Assert.Equal("", d.StatusText.Text);
            Assert.False(d.ImportButton.IsEnabled);
            Pick(d, "p1");
            d.SearchBox.Text = "arbeits";
            Assert.Equal(["p2"], Pages(d).Select(b => (string)b.Tag));
            Pick(d, "p2");
            d.SearchBox.Text = "gibt es nicht";
            Assert.Equal("Keine Seite gefunden.", d.StatusText.Text);
            d.SearchBox.Text = "";
            Assert.Equal(["p1", "p2"], Pages(d).Where(b => b.IsChecked == true).Select(b => (string)b.Tag)); // Auswahl übersteht die Suche
            Assert.Equal("2 Seiten übernehmen", d.ImportButton.Content);
            foreach (TreeViewItem i in d.Tree.Items) i.ExpandSubtree();
            Shot((FrameworkElement)d.Content, 500, 560, "onenote");
            Click(d.ImportButton);
        };
        Click(plan.OneNoteButton); Wait(plan);
        Assert.Equal(["Zelle.txt", "Zellkern (Zellen)", "Blatt.txt"], Names());
        Assert.Contains("„Folien.pptx“ ist in OneNote noch nicht geladen", plan.MessageText.Text);
        Shot(plan, 1024, 640, "plan_import");
        Assert.Equal(2, fake.Disposed); // OneNote bleibt nicht im Hintergrund offen

        TakeFromSource(plan, store, exam);
        Drawings(plan, store, exam);

        // Fehler in OneNote erscheint im Fenster, Abbrechen ändert nichts
        OneNoteClient.Create = () => throw new ExtractionException("OneNote fehlt");
        Ui.ShowDialog = (w, _) => { WaitFor(((OneNoteDialog)w).Loading); Assert.Equal("OneNote fehlt", ((OneNoteDialog)w).StatusText.Text); };
        Click(plan.OneNoteButton); Wait(plan);
        Assert.Equal(3, Names().Length);

        // Ziehen ohne echte Datei auf der Festplatte: beide Übertragungsarten, gefährlicher Pfad, fremdes Format
        var before = TempFolders();
        Wait(plan.AddDroppedAsync(new DataObject(new FakeDrop(("Teams.txt", Content, true), (@"..\..\boese.txt", Content, false), ("Film.mp4", "x", true)))));
        Assert.Equal(["Zelle.txt", "Zellkern (Zellen)", "Blatt.txt", "Teams.txt", "boese.txt"], Names());
        Assert.Contains("„Film.mp4“ kann LernQuest nicht lesen", plan.MessageText.Text);
        Assert.Equal(before, TempFolders());
        Wait(plan.AddDroppedAsync(new DataObject(DataFormats.FileDrop, new[] { file })));
        Assert.Equal(5, Names().Length); // gleiche Datei ersetzt sich
        Wait(plan.AddDroppedAsync(new DataObject(DataFormats.UnicodeText, "https://schule.sharepoint.com/x")));
        Assert.Contains("keine Datei weiter", plan.MessageText.Text);
    }

    private static void Drawings(PlanView plan, SchoolStore store, Exam exam)
    {
        string[] Files() => Directory.GetFiles(Path.Combine(Folder, "lernen", exam.Id.ToString("N")));
        var before = store.Studies.Load(exam.Id)!.Materials.Count;

        // Ganzer Abschnitt mit nur einer Seite, dazu zwei gleichnamige Seiten, eine davon leer
        Ui.ShowDialog = (w, _) =>
        {
            var d = (OneNoteDialog)w;
            WaitFor(d.Loading);
            CheckBox Section(string name) => Boxes(d.Tree).Single(b => b.Tag is null && ((TextBlock)b.Content).Text == name);
            Click(Section("Einzeln (1)"));
            Assert.Equal("1 Seite übernehmen", d.ImportButton.Content);
            Click(Section("Gleich (2)"));
            Assert.All(Pages(d).Skip(2), b => Assert.True(b.IsChecked));
            var page = Pages(d).Last();
            page.IsChecked = false; Click(page);
            Assert.Null(Section("Gleich (2)").IsChecked);
            Click(Section("Gleich (2)")); // teilweise gewählt wird zu ganz gewählt
            Assert.Equal("3 Seiten übernehmen", d.ImportButton.Content);
            Click(d.ImportButton);
        };
        Click(plan.OneNoteButton); Wait(plan);
        Assert.Equal("Die Seite „Neu 2 (Gleich)“ ist in OneNote leer.", plan.MessageText.Text);
        var added = store.Studies.Load(exam.Id)!.Materials.Skip(before).ToList();
        Assert.Equal([("Skizze (Einzeln)", 6, 1), ("Neu (Gleich)", 0, 1)], added.Select(m => (m.Name, m.Characters, m.Pictures.Count)));
        var picture = Pictures.Load(added[0].Pictures[0])!;
        Assert.InRange(picture.PixelWidth, 170, 190); // Rand abgeschnitten: 150 Punkte Zeichnung plus Abstand
        Assert.Equal(2, Files().Length);

        // Ausschnitt auf die Karte, im Pop-up sichtbar
        Ui.ShowDialog = (w, _) =>
        {
            var d = (CardDialog)w;
            d.MaterialBox.SelectedItem = added[0];
            Assert.True(d.PictureRadio.IsChecked);
            Assert.Equal((Visibility.Visible, Visibility.Collapsed), (d.TakePicturePanel.Visibility, d.TakeTextPanel.Visibility));
            Click(d.TakePictureButton);
            Assert.Contains("Rahmen", d.ErrorText.Text);
            Shot((FrameworkElement)d.Content, 984, 600, "karte_bild_leer");
            d.SelectArea(0, new Rect(0.05, 0.05, 0.5, 0.9));
            Click(d.TakePictureButton);
            Assert.Equal(Visibility.Visible, d.CardImagePanel.Visibility);
            (d.TopicBox.Text, d.TextBox.Text, d.CorrectBox.Text, d.Wrong1Box.Text) = ("Formen", "Was ist das?", "Rechteck", "Kreis");
            Shot((FrameworkElement)d.Content, 984, 640, "karte_bild");
            Click(d.SaveButton);
        };
        Click(plan.AddCardButton);
        var card = store.Studies.Load(exam.Id)!.Cards.Single(c => c.Card.Image is not null);
        Assert.Equal("Skizze (Einzeln), OneNote-Seite", card.Source);
        Assert.Equal(3, Files().Length);
        var popup = new PopupWindow(card.Card.Shuffled(new Random(1)), new AppSettings());
        Assert.Equal(Visibility.Visible, popup.ImageBox.Visibility);
        Shot((FrameworkElement)popup.Content, 380, 330, "popup_bild");
        Assert.Equal(Visibility.Collapsed, new PopupWindow(card.Card with { Image = "lernen/fehlt.png" }, new AppSettings()).ImageBox.Visibility);

        // Aufräumen: Unterlage weg heißt Seitenbild weg, das Kartenbild bleibt bis zur Karte
        var set = store.Studies.Load(exam.Id)!;
        set.Materials.RemoveRange(before, 2);
        store.Studies.Save(set);
        Assert.Equal(card.Card.Image, "lernen/" + exam.Id.ToString("N") + "/" + Path.GetFileName(Assert.Single(Files())));
        set.RemoveCard(card.Card.Id, DateOnly.FromDateTime(DateTime.Today), exam.Date);
        store.Studies.Save(set);
        Assert.Empty(Files());
    }

    private static void TakeFromSource(PlanView plan, SchoolStore store, Exam exam)
    {
        var set = store.Studies.Load(exam.Id)!;
        set.Materials.Add(new Material { Name = "Zelle.pdf", Sections = [new("Seite 1", "Die Zelle ist die kleinste Einheit des Lebens."),
            new("Seite 2", "Mitochondrien liefern\ndie Energie der Zelle.\nRibosomen bauen Eiweiße. Die Zellmembran umschließt die Zelle. Der Zellkern steuert sie. " + new string('x', 130))] });
        store.Studies.Save(set);
        Ui.ShowDialog = (w, _) =>
        {
            var d = (CardDialog)w;
            Assert.Equal(Visibility.Visible, d.SourcePanel.Visibility);
            d.MaterialBox.SelectedIndex = d.MaterialBox.Items.Count - 1;
            void Mark(string from, string to)
            {
                var start = d.SourceBox.Text.IndexOf(from, StringComparison.Ordinal);
                d.SourceBox.Select(start, d.SourceBox.Text.IndexOf(to, start, StringComparison.Ordinal) + to.Length - start);
            }

            Click(d.TakeTextButton);
            Assert.Contains("Markiere zuerst", d.ErrorText.Text);
            Mark("xxx", new string('x', 130)); Click(d.TakeCorrectButton);
            Assert.Contains("130 Zeichen, hier passen 120", d.ErrorText.Text);
            Assert.Equal("", d.CorrectBox.Text);

            d.TopicBox.Text = "Zelle";
            d.TextBox.Text = "Was liefert die Energie der Zelle?";
            Mark("Mitochondrien", "Mitochondrien"); Click(d.TakeCorrectButton);
            foreach (var wrong in new[] { "Ribosomen", "Zellmembran", "Zellkern" }) { Mark(wrong, wrong); Click(d.TakeWrongButton); }
            Assert.Equal(("Ribosomen", "Zellmembran", "Zellkern"), (d.Wrong1Box.Text, d.Wrong2Box.Text, d.Wrong3Box.Text));
            Click(d.TakeWrongButton);
            Assert.Contains("schon ausgefüllt", d.ErrorText.Text);
            Mark("Mitochondrien", "Energie der Zelle."); Click(d.TakeExplanationButton); // über einen Zeilenumbruch hinweg
            Assert.Equal("Mitochondrien liefern die Energie der Zelle.", d.ExplanationBox.Text);
            Shot((FrameworkElement)d.Content, 984, 600, "karte_text");
            Click(d.NextButton);
            Assert.Equal("", d.ErrorText.Text);

            d.InfoRadio.IsChecked = true;
            Assert.Equal((Visibility.Collapsed, "Kurzinfo"), (d.TakeAnswerPanel.Visibility, (string)d.TakeTextButton.Content));
            Mark("Die Zelle", "Einheit des Lebens."); Click(d.TakeTextButton);
            Shot((FrameworkElement)d.Content, 984, 500, "karte_info");
            Click(d.NextButton);
            d.TextBox.Text = "Ganz von Hand geschrieben.";
            Click(d.SaveButton);
        };
        Click(plan.AddCardButton);
        Assert.Equal(["Zelle.pdf, Seite 2", "Zelle.pdf, Seite 1", CardDialog.OwnSource], store.Studies.Load(exam.Id)!.Cards.Select(c => c.Source));

        // Beim Ändern bleibt die Fundstelle, die passende Unterlage ist gleich offen
        set = store.Studies.Load(exam.Id)!;
        StudyCard? changed = null;
        var edit = new CardDialog([], set.Materials, _ => "", c => changed = c, set.Cards[0]);
        Assert.Equal("Zelle.pdf", ((Material)edit.MaterialBox.SelectedItem).Name);
        Click(edit.SaveButton);
        Assert.Equal("Zelle.pdf, Seite 2", changed!.Source);
        Assert.Equal(Visibility.Collapsed, new CardDialog([], [], _ => "", _ => { }).SourcePanel.Visibility);

        set.Materials.RemoveAt(set.Materials.Count - 1);
        store.Studies.Save(set);
    }

    /// <summary>Zeichnet ohne Fenster, nur wenn LERNQUEST_SHOTS gesetzt ist.</summary>
    private static void Shot(FrameworkElement view, int width, int height, string name)
    {
        if (Environment.GetEnvironmentVariable("LERNQUEST_SHOTS") is not { } folder) return;
        view.Measure(new Size(width, height));
        view.Arrange(new Rect(0, 0, width, height));
        view.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view);
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } }.Save(file);
    }

    private static int TempFolders()
    {
        var path = Path.Combine(Path.GetTempPath(), "LernQuest");
        return Directory.Exists(path) ? Directory.GetDirectories(path).Length : 0;
    }

    private static IEnumerable<CheckBox> Boxes(ItemsControl parent) =>
        parent.Items.Cast<TreeViewItem>().SelectMany(i => (i.Header is CheckBox c ? new[] { c } : []).Concat(Boxes(i)));
    private static IEnumerable<CheckBox> Pages(OneNoteDialog d) => Boxes(d.Tree).Where(b => b.Tag is string);
    private static void Pick(OneNoteDialog d, string id)
    {
        var box = Pages(d).Single(b => (string)b.Tag == id);
        box.IsChecked = true;
        Click(box);
    }
    private static void Click(ButtonBase b) { Assert.True(b.IsEnabled); b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
    private static void Wait(PlanView plan) => WaitFor(plan.Work);
    private static void Wait(Task task) => WaitFor(task);
    private static void WaitFor(Task task)
    {
        for (var i = 0; i < 500 && !task.IsCompleted; i++) { Thread.Sleep(10); Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); }
        if (task.IsFaulted) throw task.Exception!;
        Assert.True(task.IsCompletedSuccessfully);
    }

    private sealed class FakeOneNote(Dictionary<string, string> pages) : IOneNote
    {
        public int Disposed;
        public string HierarchyXml() => $"<one:Notebooks {Ns}><one:Notebook name=\"Bio\" ID=\"n\"><one:Section name=\"Zellen\" ID=\"s\">"
            + "<one:Page ID=\"p1\" name=\"Zellkern\"/><one:Page ID=\"p2\" name=\"Arbeitsblätter\"/></one:Section>"
            + "<one:Section name=\"Einzeln\" ID=\"s2\"><one:Page ID=\"z1\" name=\"Skizze\"/></one:Section>"
            + "<one:Section name=\"Gleich\" ID=\"s3\"><one:Page ID=\"z2\" name=\"Neu\"/><one:Page ID=\"leer\" name=\"Neu\"/></one:Section></one:Notebook></one:Notebooks>";
        public string PageXml(string pageId) => pages[pageId];
        public void ExportXps(string pageId, string path)
        {
            // Echte XPS-Datei mit einem roten Rechteck, zeichnen geht nur in einem STA-Thread.
            var thread = new Thread(() =>
            {
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen()) dc.DrawRectangle(Brushes.Red, null, new Rect(200, 300, 100, 50));
                using var doc = new System.Windows.Xps.Packaging.XpsDocument(path, FileAccess.ReadWrite);
                System.Windows.Xps.Packaging.XpsDocument.CreateXpsDocumentWriter(doc).Write(visual);
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
        }
        public void Dispose() => Disposed++;
    }

    /// <summary>Verhält sich wie ein fremdes Programm, das Dateien nur im Speicher anbietet.</summary>
    private sealed class FakeDrop(params (string Name, string Text, bool AsStream)[] files) : ComData
    {
        private static readonly short Names = (short)DataFormats.GetDataFormat("FileGroupDescriptorW").Id, Contents = (short)DataFormats.GetDataFormat("FileContents").Id;

        public void GetData(ref FORMATETC format, out STGMEDIUM medium)
        {
            medium = new STGMEDIUM { tymed = TYMED.TYMED_HGLOBAL };
            if (format.cfFormat == Names)
            {
                var bytes = new byte[4 + files.Length * 592];
                BitConverter.GetBytes(files.Length).CopyTo(bytes, 0);
                for (var i = 0; i < files.Length; i++) Encoding.Unicode.GetBytes(files[i].Name).CopyTo(bytes, 4 + i * 592 + 72);
                medium.unionmember = Global(bytes);
                return;
            }
            if (format.cfFormat != Contents) Marshal.ThrowExceptionForHR(unchecked((int)0x80040064));
            var file = files[format.lindex];
            medium.unionmember = Global(Encoding.UTF8.GetBytes(file.Text));
            if (!file.AsStream) return;
            Marshal.ThrowExceptionForHR(CreateStreamOnHGlobal(medium.unionmember, true, out var stream));
            medium.tymed = TYMED.TYMED_ISTREAM;
            medium.unionmember = stream;
        }

        private static IntPtr Global(byte[] bytes)
        {
            var handle = GlobalAlloc(0x42, bytes.Length);
            Marshal.Copy(bytes, 0, GlobalLock(handle), bytes.Length);
            GlobalUnlock(handle);
            return handle;
        }

        public int QueryGetData(ref FORMATETC format) => format.cfFormat == Names || format.cfFormat == Contents ? 0 : unchecked((int)0x80040064);
        public void GetDataHere(ref FORMATETC format, ref STGMEDIUM medium) => throw new NotSupportedException();
        public int GetCanonicalFormatEtc(ref FORMATETC formatIn, out FORMATETC formatOut) { formatOut = default; return 1; }
        public void SetData(ref FORMATETC formatIn, ref STGMEDIUM medium, bool release) => throw new NotSupportedException();
        public IEnumFORMATETC EnumFormatEtc(DATADIR direction) => throw new NotSupportedException();
        public int DAdvise(ref FORMATETC format, ADVF advf, IAdviseSink sink, out int connection) { connection = 0; return 1; }
        public void DUnadvise(int connection) { }
        public int EnumDAdvise(out IEnumSTATDATA? data) { data = null; return 1; }

        [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(int flags, nint size);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr handle);
        [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr handle);
        [DllImport("ole32.dll")] private static extern int CreateStreamOnHGlobal(IntPtr handle, bool deleteOnRelease, out IntPtr stream);
    }
}
