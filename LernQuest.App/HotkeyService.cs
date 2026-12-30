using System.Windows.Input;
using System.Windows.Interop;

namespace LernQuest.App;

/// <summary>
/// Globale Tasten, die nur belegt sind, solange ein Pop-up offen ist.
/// Danach gehören sie wieder ganz dem Spiel.
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_NOREPEAT = 0x4000;
    private const int ModifierCombos = 8; // Alt, Strg, Umschalt in allen Kombinationen

    private readonly HwndSource _source;
    private readonly List<int> _registered = [];

    /// <summary>Liefert den Index der gedrückten Taste aus der registrierten Liste.</summary>
    public event Action<int>? Pressed;

    public HotkeyService()
    {
        _source = new HwndSource(new HwndSourceParameters("LernQuestHotkeys")
        {
            WindowStyle = 0,
            ParentWindow = new IntPtr(-3) // HWND_MESSAGE: unsichtbar, empfängt nur Nachrichten
        });
        _source.AddHook(WndProc);
    }

    /// <summary>Gibt die erste Taste zurück, die ein anderes Programm belegt, sonst null.</summary>
    public Key? Register(IReadOnlyList<Key> keys)
    {
        Unregister();
        for (var i = 0; i < keys.Count; i++)
        {
            var vk = (uint)KeyInterop.VirtualKeyFromKey(keys[i]);
            for (var mods = 0; mods < ModifierCombos; mods++)
            {
                // Auch mit Umschalt/Strg/Alt, weil man beim Sprinten oder Ducken oft eine davon hält.
                var id = i * ModifierCombos + mods + 1;
                if (Native.RegisterHotKey(_source.Handle, id, (uint)mods | MOD_NOREPEAT, vk))
                    _registered.Add(id);
                else if (mods == 0)
                {
                    Unregister();
                    return keys[i];
                }
            }
        }
        return null;
    }

    public void Unregister()
    {
        foreach (var id in _registered) Native.UnregisterHotKey(_source.Handle, id);
        _registered.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            handled = true;
            Pressed?.Invoke((wParam.ToInt32() - 1) / ModifierCombos);
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        _source.Dispose();
    }
}
