using System.Windows;
using System.Windows.Controls;
using LernQuest.Core;

namespace LernQuest.App;

public sealed record OneNotePick(string Id, string Name);

/// <summary>Seiten aus den in OneNote geöffneten Notizbüchern auswählen.</summary>
public partial class OneNoteDialog : Window
{
    private readonly Dictionary<string, OneNotePick> _picked = [];
    private List<OneNoteNode> _notebooks = [];

    /// <summary>Läuft, bis die Übersicht geladen ist.</summary>
    public Task Loading { get; }
    public IReadOnlyList<OneNotePick> Result { get; private set; } = [];

    public OneNoteDialog()
    {
        InitializeComponent();
        Loading = LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            _notebooks = await Task.Run(() =>
            {
                using var app = OneNoteClient.Create();
                return OneNoteXml.Hierarchy(app.HierarchyXml());
            });
            Fill();
        }
        catch (ExtractionException ex) { StatusText.Text = ex.Message; }
        catch (Exception ex) { StatusText.Text = "OneNote konnte nicht gelesen werden: " + ex.Message; }
    }

    private void Fill()
    {
        var search = SearchBox.Text.Trim();
        Tree.Items.Clear();
        foreach (var n in _notebooks)
            if (Item(n, search, matched: false) is { } item) Tree.Items.Add(item);
        StatusText.Text = Tree.Items.Count > 0 ? ""
            : search != "" ? "Keine Seite gefunden."
            : "In OneNote ist kein Notizbuch mit Seiten offen. Öffne es zuerst im OneNote-Programm. Kursnotizbücher aus Teams öffnest du dort mit „In OneNote öffnen“.";
    }

    /// <summary>Bei einer Suche bleiben nur Treffer und der Weg dorthin übrig.</summary>
    private TreeViewItem? Item(OneNoteNode node, string search, bool matched)
    {
        matched |= Matches(node, search);
        var item = new TreeViewItem { IsExpanded = search != "" || node.Kind == OneNoteKind.Notizbuch };
        foreach (var child in node.Children.Where(c => c.Kind != OneNoteKind.Seite))
            if (Item(child, search, matched) is { } c) item.Items.Add(c);

        var pages = Named(node).Where(p => matched || Matches(p.Page, search)).ToList();
        if (pages.Count == 0)
        {
            item.Header = new TextBlock { Text = node.Name };
            return item.Items.Count == 0 ? null : item;
        }

        // Der Abschnitt lässt sich selbst anhaken, das wählt alle sichtbaren Seiten darin.
        var section = Box($"{node.Name} ({pages.Count})", null);
        var boxes = pages.Select(p => (Box: Box(p.Page.Name, p.Page.Id), p.Pick)).ToList();
        void ShowState()
        {
            var count = boxes.Count(b => b.Box.IsChecked == true);
            section.IsChecked = count == 0 ? false : count == boxes.Count ? true : null;
            ImportButton.IsEnabled = _picked.Count > 0;
            ImportButton.Content = _picked.Count switch { 0 => "Übernehmen", 1 => "1 Seite übernehmen", var n => $"{n} Seiten übernehmen" };
        }
        void Set(CheckBox box, OneNotePick pick, bool on)
        {
            box.IsChecked = on;
            if (on) _picked[pick.Id] = pick; else _picked.Remove(pick.Id);
        }
        foreach (var (box, pick) in boxes)
        {
            box.Click += (_, _) => { Set(box, pick, box.IsChecked == true); ShowState(); };
            item.Items.Add(new TreeViewItem { Header = box, Focusable = false });
        }
        section.Click += (_, _) =>
        {
            var on = boxes.Any(b => b.Box.IsChecked != true);
            foreach (var (box, pick) in boxes) Set(box, pick, on);
            ShowState();
        };
        ShowState();
        item.Header = section;
        return item;
    }

    private CheckBox Box(string text, string? pageId) => new()
    {
        Content = new TextBlock { Text = text }, Tag = pageId, IsChecked = pageId is not null && _picked.ContainsKey(pageId),
        VerticalContentAlignment = VerticalAlignment.Center
    };

    private static bool Matches(OneNoteNode node, string search) => search == "" || node.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>Gleiche Titel im selben Abschnitt bekommen eine Nummer, sonst würde eine Seite die andere ersetzen.</summary>
    private static IEnumerable<(OneNoteNode Page, OneNotePick Pick)> Named(OneNoteNode section)
    {
        var seen = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var page in section.Children.Where(c => c.Kind == OneNoteKind.Seite))
        {
            var n = seen[page.Name] = seen.GetValueOrDefault(page.Name) + 1;
            yield return (page, new OneNotePick(page.Id, $"{page.Name}{(n > 1 ? " " + n : "")} ({section.Name})"));
        }
    }

    private void OnSearch(object sender, TextChangedEventArgs e)
    {
        if (Loading.IsCompleted && _notebooks.Count > 0) Fill();
    }

    private void OnImport(object sender, RoutedEventArgs e)
    {
        Result = [.. _picked.Values];
        Close();
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();
}
