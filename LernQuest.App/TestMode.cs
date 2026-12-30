using System.Runtime.InteropServices;

namespace LernQuest.App;

/// <summary>
/// Mit LERNQUEST_TEST_SECOND_SCREEN=1 läuft alles auf dem zweiten Bildschirm und ohne Fokus,
/// damit automatische Tests niemanden bei der Arbeit stören.
/// </summary>
internal static class TestMode
{
    public static bool Active { get; } = Environment.GetEnvironmentVariable("LERNQUEST_TEST_SECOND_SCREEN") == "1";

    public static IntPtr SecondMonitor()
    {
        var found = IntPtr.Zero;
        Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr _, IntPtr _, IntPtr _) =>
        {
            var info = new Native.MONITORINFO { Size = Marshal.SizeOf<Native.MONITORINFO>() };
            var isPrimary = !Native.GetMonitorInfo(monitor, ref info) || (info.Flags & 1) != 0;
            if (!isPrimary) found = monitor;
            return isPrimary;
        }, IntPtr.Zero);
        return found != IntPtr.Zero ? found : throw new InvalidOperationException("Kein zweiter Bildschirm gefunden.");
    }
}
