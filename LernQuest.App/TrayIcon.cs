using System.Drawing;
using System.Windows.Forms;

namespace LernQuest.App;

/// <summary>Symbol neben der Uhr. Darüber kommen auch die Windows-Benachrichtigungen.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _toggle;
    private Action? _clicked;

    public TrayIcon(Action open, PopupView popups, Action quit)
    {
        _toggle = new ToolStripMenuItem("", null, (_, _) => popups.Toggle());
        var menu = new ContextMenuStrip();
        menu.Items.Add("LernQuest öffnen", null, (_, _) => open());
        menu.Items.Add(_toggle);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Beenden", null, (_, _) => quit());
        menu.Opening += (_, _) => _toggle.Text = popups.Running ? "Pop-ups pausieren" : "Pop-ups starten";
        _icon = new NotifyIcon
        {
            Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!), Text = "LernQuest", ContextMenuStrip = menu, Visible = true
        };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) open(); };
        _icon.BalloonTipClicked += (_, _) => _clicked?.Invoke();
    }

    public void Notify(string title, string text, Action clicked)
    {
        _clicked = clicked;
        _icon.ShowBalloonTip(10_000, title, text, ToolTipIcon.None);
    }

    public void Dispose()
    {
        _icon.Visible = false; // sonst bleibt das Symbol stehen, bis man mit der Maus darüberfährt
        _icon.Dispose();
    }
}
