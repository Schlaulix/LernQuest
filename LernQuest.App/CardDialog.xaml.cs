using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using LernQuest.Core;

namespace LernQuest.App;

/// <summary>Karte von Hand anlegen oder ändern.</summary>
public partial class CardDialog : Window
{
    public const string OwnSource = "Selbst angelegt";
    private readonly Action<StudyCard> _save;
    private readonly StudyCard? _existing;
    private readonly Func<byte[], string> _savePicture;
    private readonly List<(BitmapSource Picture, Rectangle Frame)> _pages = [];
    private (int Page, Rect Area)? _selection;
    private BitmapSource? _newPicture;
    private string? _image; // schon gespeichertes Bild der Karte
    private SourceText? _source;
    private string? _takenFrom; // Fundstelle der übernommenen Stelle

    public CardDialog(IEnumerable<string> topics, IReadOnlyList<Material> materials, Func<byte[], string> savePicture, Action<StudyCard> save, StudyCard? existing = null)
    {
        InitializeComponent();
        (_save, _savePicture, _existing) = (save, savePicture, existing);
        TopicBox.ItemsSource = topics.ToList();
        if (materials.Count > 0)
        {
            SourcePanel.Visibility = Visibility.Visible;
            MaterialBox.ItemsSource = materials;
            // Beim Ändern gleich die Unterlage zeigen, aus der die Karte stammt.
            MaterialBox.SelectedItem = materials.FirstOrDefault(m => existing?.Source.StartsWith(m.Name + ",") == true) ?? materials[0];
        }
        Title = existing is null ? "Neue Karte" : "Karte ändern";
        if (existing is null) return;

        NextButton.Visibility = Visibility.Collapsed;
        NextButton.IsDefault = false;
        SaveButton.IsDefault = true;
        var card = existing.Card;
        InfoRadio.IsChecked = !card.IsQuestion;
        TopicBox.Text = existing.Topic;
        TextBox.Text = card.Text;
        _image = card.Image;
        ShowImage(Pictures.Load(card.Image));
        ExplanationBox.Text = card.Explanation ?? "";
        if (!card.IsQuestion) return;
        CorrectBox.Text = card.Options![card.CorrectIndex];
        var wrong = card.Options.Where((_, i) => i != card.CorrectIndex).ToList();
        foreach (var (box, text) in new[] { Wrong1Box, Wrong2Box, Wrong3Box }.Zip(wrong)) box.Text = text;
    }

    private bool Save()
    {
        var topic = TopicBox.Text.Trim();
        var text = TextBox.Text.Trim();
        var question = QuestionRadio.IsChecked == true;
        string[] options = [.. new[] { CorrectBox, Wrong1Box, Wrong2Box, Wrong3Box }.Select(b => b.Text.Trim()).Where(t => t != "")];
        ErrorText.Text = topic == "" ? "Bitte gib ein Thema an."
            : text == "" ? question ? "Bitte gib eine Frage ein." : "Bitte gib den Text ein."
            : !question ? ""
            : CorrectBox.Text.Trim() == "" ? "Bitte gib die richtige Antwort ein."
            : options.Length < 2 ? "Bitte gib mindestens eine falsche Antwort ein."
            : options.Distinct(StringComparer.CurrentCultureIgnoreCase).Count() != options.Length ? "Jede Antwort darf nur einmal vorkommen."
            : "";
        if (ErrorText.Text != "") return false;

        var id = _existing?.Card.Id ?? Guid.NewGuid().ToString("N");
        var explanation = ExplanationBox.Text.Trim();
        if (_newPicture is not null) (_image, _newPicture) = (_savePicture(Pictures.Encode(_newPicture)), null);
        // Die richtige Antwort steht vorne, gemischt wird erst im Pop-up.
        var card = question ? new Card(id, topic, text, options, 0, explanation == "" ? null : explanation, _image) : new Card(id, topic, text, Image: _image);
        _save(new StudyCard(card, topic, _takenFrom ?? _existing?.Source ?? OwnSource, Own: true));
        return true;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (Save()) Close();
    }

    private void OnSaveNext(object sender, RoutedEventArgs e)
    {
        if (!Save()) return;
        foreach (var box in new[] { TextBox, CorrectBox, Wrong1Box, Wrong2Box, Wrong3Box, ExplanationBox }) box.Clear();
        (_takenFrom, _image, _newPicture) = (null, null, null);
        ShowImage(null);
        TextBox.Focus();
    }

    private void OnKindChanged(object sender, RoutedEventArgs e)
    {
        if (AnswerPanel is null) return; // während des Aufbaus
        var question = QuestionRadio.IsChecked == true;
        AnswerPanel.Visibility = question ? Visibility.Visible : Visibility.Collapsed;
        TakeAnswerPanel.Visibility = AnswerPanel.Visibility;
        TakeTextButton.Content = question ? "Frage" : "Kurzinfo";
        TextLabel.Text = question ? "Frage" : "Was willst du dir merken?";
        TextBox.MaxLength = question ? 180 : 240;
    }

    private void OnMaterialChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MaterialBox.SelectedItem is not Material m) return;
        _source = new SourceText(m);
        SourceBox.Text = _source.Text;
        SourceBox.ScrollToHome();

        _pages.Clear();
        _selection = null;
        PicturePanel.Children.Clear();
        foreach (var picture in m.Pictures.Select(Pictures.Load).OfType<BitmapSource>()) AddPage(picture);
        ModePanel.Visibility = _pages.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Bei Seiten mit kaum Text ist das Bild das Interessante.
        (m.Characters < 100 && _pages.Count > 0 ? PictureRadio : TextRadio).IsChecked = true;
    }

    private void AddPage(BitmapSource picture)
    {
        var page = _pages.Count;
        var frame = new Rectangle { Stroke = (Brush)FindResource("Accent"), StrokeThickness = 2, Fill = new SolidColorBrush(Color.FromArgb(40, 47, 95, 208)), Visibility = Visibility.Collapsed };
        var layer = new Canvas { Background = Brushes.Transparent, Cursor = Cursors.Cross, Children = { frame } };
        _pages.Add((picture, frame));
        Point? start = null;
        Rect Area(Point to) => new(
            new Point(Math.Clamp(start!.Value.X / layer.ActualWidth, 0, 1), Math.Clamp(start.Value.Y / layer.ActualHeight, 0, 1)),
            new Point(Math.Clamp(to.X / layer.ActualWidth, 0, 1), Math.Clamp(to.Y / layer.ActualHeight, 0, 1)));
        layer.MouseLeftButtonDown += (_, e) => { start = e.GetPosition(layer); layer.CaptureMouse(); };
        layer.MouseMove += (_, e) => { if (start is not null) SelectArea(page, Area(e.GetPosition(layer))); };
        layer.MouseLeftButtonUp += (_, _) => { start = null; layer.ReleaseMouseCapture(); };
        layer.LostMouseCapture += (_, _) => start = null;
        layer.SizeChanged += (_, _) => DrawFrame();
        PicturePanel.Children.Add(new Grid { Margin = new Thickness(0, 0, 0, 8), Children = { new Image { Source = picture, Stretch = Stretch.Uniform }, layer } });
    }

    /// <param name="area">Werte von 0 bis 1, unabhängig von der angezeigten Größe.</param>
    internal void SelectArea(int page, Rect area)
    {
        _selection = (page, area);
        DrawFrame();
    }

    private void DrawFrame()
    {
        for (var i = 0; i < _pages.Count; i++)
        {
            var frame = _pages[i].Frame;
            frame.Visibility = _selection?.Page == i ? Visibility.Visible : Visibility.Collapsed;
            if (_selection is not { } s || s.Page != i) continue;
            var layer = (Canvas)frame.Parent;
            Canvas.SetLeft(frame, s.Area.X * layer.ActualWidth);
            Canvas.SetTop(frame, s.Area.Y * layer.ActualHeight);
            (frame.Width, frame.Height) = (s.Area.Width * layer.ActualWidth, s.Area.Height * layer.ActualHeight);
        }
    }

    private void OnModeChanged(object sender, RoutedEventArgs e)
    {
        if (PictureBorder is null) return; // während des Aufbaus
        var picture = PictureRadio.IsChecked == true;
        PictureBorder.Visibility = TakePicturePanel.Visibility = picture ? Visibility.Visible : Visibility.Collapsed;
        SourceBox.Visibility = TakeTextPanel.Visibility = picture ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnTakePicture(object sender, RoutedEventArgs e)
    {
        var crop = _selection is { } s ? Pictures.Crop(_pages[s.Page].Picture, s.Area) : null;
        ErrorText.Text = crop is null ? "Zieh zuerst links einen Rahmen um die Stelle, die auf die Karte soll." : "";
        if (crop is null) return;
        _newPicture = crop;
        _takenFrom ??= _source!.SourceAt(0);
        ShowImage(crop);
    }

    private void OnRemoveImage(object sender, RoutedEventArgs e)
    {
        (_image, _newPicture) = (null, null);
        ShowImage(null);
    }

    private void ShowImage(BitmapSource? picture)
    {
        CardImage.Source = picture;
        CardImagePanel.Visibility = picture is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnTakeText(object sender, RoutedEventArgs e) => Take(TextBox);
    private void OnTakeCorrect(object sender, RoutedEventArgs e) => Take(CorrectBox);
    private void OnTakeExplanation(object sender, RoutedEventArgs e) => Take(ExplanationBox);
    private void OnTakeWrong(object sender, RoutedEventArgs e) =>
        Take(new[] { Wrong1Box, Wrong2Box, Wrong3Box }.FirstOrDefault(b => b.Text.Trim() == ""));

    /// <summary>Kopiert die markierte Stelle in ein Feld. Zu lange Stellen werden nicht still abgeschnitten.</summary>
    private void Take(TextBox? target)
    {
        var text = _source?.Pick(SourceBox.SelectedText) ?? "";
        ErrorText.Text = text == "" ? "Markiere zuerst links eine Stelle im Text."
            : target is null ? "Alle drei falschen Antworten sind schon ausgefüllt."
            : text.Length > target.MaxLength ? $"Die Stelle ist zu lang: {text.Length} Zeichen, hier passen {target.MaxLength}. Markiere etwas weniger."
            : "";
        if (ErrorText.Text != "") return;
        target!.Text = text;
        _takenFrom ??= _source!.SourceAt(SourceBox.SelectionStart);
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();
}
