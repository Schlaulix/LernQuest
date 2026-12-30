using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace LernQuest.App;

/// <summary>Helles oder dunkles Aussehen. Das Pop-up im Spiel ist immer dunkel.</summary>
internal static class Appearance
{
    private static Theme _theme;
    private static bool _listening;

    public static bool Dark { get; private set; }
    public static event Action? Changed;

    /// <summary>Austauschbar für Tests.</summary>
    internal static Func<bool> WindowsIsDark { get; set; } = () =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;

    public static void Apply(Theme theme)
    {
        _theme = theme;
        Dark = theme == Theme.Dunkel || (theme == Theme.System && WindowsIsDark());
        var app = Application.Current;
        // Die Oberfläche greift dynamisch auf diese Farben zu und färbt sich sofort um.
        var colors = new ResourceDictionary { Source = new Uri($"pack://application:,,,/LernQuest.App;component/Farben.{(Dark ? "Dunkel" : "Hell")}.xaml") };
        foreach (var key in colors.Keys) app.Resources[key] = colors[key];
        foreach (Window window in app.Windows) PaintTitleBar(window);
        Changed?.Invoke();

        if (_listening) return;
        _listening = true;
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General)
                app.Dispatcher.BeginInvoke(() => { if (_theme == Theme.System && WindowsIsDark() != Dark) Apply(_theme); });
        };
    }

    /// <summary>Färbt auch die Titelleiste, sobald es das Fenster gibt.</summary>
    public static void Track(Window window) => window.SourceInitialized += (_, _) => PaintTitleBar(window);

    /// <summary>Setzt eine Farbe, die beim Umschalten mitwechselt.</summary>
    public static T Paint<T>(this T element, DependencyProperty property, string key) where T : FrameworkElement
    {
        element.SetResourceReference(property, key);
        return element;
    }

    private static void PaintTitleBar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var dark = Dark ? 1 : 0;
        if (handle != IntPtr.Zero && window is not PopupWindow)
            Native.DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
    }
}
