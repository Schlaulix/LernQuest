using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using LernQuest.Core;

namespace LernQuest.App;

/// <summary>Zeigt eine Karte über dem Spiel, ohne Fokus oder Mausklicks zu übernehmen.</summary>
public partial class PopupWindow : Window
{
    private const int MarginPx = 24;
    private static readonly Brush Green = Frozen("#5BD68A"), Red = Frozen("#FF7B7B"), Muted = Frozen("#7D8596"),
        Row = Frozen("#262B36"), KeyBack = Frozen("#3A4256");

    private readonly Card _card;
    private readonly Corner _corner;
    private readonly DispatcherTimer _follow = new() { Interval = TimeSpan.FromSeconds(0.5) };
    private IntPtr _monitor;

    /// <summary>Austauschbar, damit Tests ohne Fokuswechsel laufen.</summary>
    internal static Func<IntPtr> Monitor { get; set; } = TestMode.Active ? TestMode.SecondMonitor : Native.FocusedMonitor;

    public PopupWindow(Card card, AppSettings settings)
    {
        InitializeComponent();
        _card = card;
        _corner = settings.Corner;

        SubjectText.Text = card.IsQuestion ? card.Subject : card.Subject + " · Kurz gemerkt";
        QuestionText.Text = card.Text;
        if (Pictures.Load(card.Image) is { } picture)
        {
            CardImage.Source = picture;
            ImageBox.Visibility = Visibility.Visible;
        }
        HintText.Text = card.IsQuestion
            ? $"{settings.ContinueKey}  Weiß ich nicht"
            : $"{settings.ContinueKey}  Verstanden";
        for (var i = 0; i < (card.Options?.Length ?? 0); i++)
            OptionsPanel.Children.Add(OptionRow(settings.AnswerKeys[i], card.Options![i]));

        SizeChanged += (_, _) => Place();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place);
        // Wandert mit auf den Bildschirm, den man gerade benutzt. Manche Spiele drängen sich außerdem wieder nach vorne.
        _follow.Tick += (_, _) => Place();
        Closed += (_, _) => _follow.Stop();
    }

    /// <summary>Zeigt die Lösung. chosen = null bedeutet „Weiß ich nicht“.</summary>
    public void ShowResult(int? chosen, Key continueKey)
    {
        for (var i = 0; i < OptionsPanel.Children.Count; i++)
        {
            var text = (TextBlock)((DockPanel)((Border)OptionsPanel.Children[i]).Child).Children[1];
            var isCorrect = i == _card.CorrectIndex;
            text.Foreground = isCorrect ? Green : i == chosen ? Red : Muted;
            if (isCorrect) text.Text = "✓ " + text.Text;
            else if (i == chosen) text.Text = "✗ " + text.Text;
        }
        var verdict = chosen == _card.CorrectIndex ? "Richtig!"
            : chosen is null ? "Kein Problem, kommt bald wieder."
            : "Leider falsch, kommt bald wieder.";
        ResultText.Text = string.IsNullOrEmpty(_card.Explanation) ? verdict : $"{verdict}\n{_card.Explanation}";
        ResultText.Visibility = Visibility.Visible;
        HintText.Text = $"{continueKey}  Weiter";
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE)
            | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW);
        Place();
        _follow.Start();
    }

    // Rechnet in echten Pixeln, damit es auch bei Skalierung und mehreren Monitoren stimmt.
    internal void Place()
    {
        if (Monitor() is var focused && focused != IntPtr.Zero) _monitor = focused;
        else if (_monitor == IntPtr.Zero) _monitor = Native.MonitorFromPoint(default, 1); // Hauptbildschirm
        var hwnd = new WindowInteropHelper(this).Handle;
        var info = new Native.MONITORINFO { Size = Marshal.SizeOf<Native.MONITORINFO>() };
        if (hwnd == IntPtr.Zero || !Native.GetMonitorInfo(_monitor, ref info) ||
            !Native.GetWindowRect(hwnd, out var r)) return;

        var m = info.Work;
        var left = _corner is Corner.ObenLinks or Corner.UntenLinks;
        var top = _corner is Corner.ObenLinks or Corner.ObenRechts;
        var x = left ? m.Left + MarginPx : m.Right - (r.Right - r.Left) - MarginPx;
        var y = top ? m.Top + MarginPx : m.Bottom - (r.Bottom - r.Top) - MarginPx;
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    private static Border OptionRow(Key key, string text)
    {
        var badge = new Border
        {
            Background = KeyBack, CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 2),
            Margin = new Thickness(0, 0, 10, 0), MinWidth = 32, VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { Text = key.ToString(), FontSize = 12, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center }
        };
        var row = new DockPanel();
        row.Children.Add(badge);
        row.Children.Add(new TextBlock { Text = text, FontSize = 14, TextWrapping = TextWrapping.Wrap });
        return new Border
        {
            Background = Row, CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 0, 0, 4), Child = row
        };
    }

    private static Brush Frozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
