using System.IO;
using Microsoft.Win32;

namespace LernQuest.App;

/// <summary>Startet LernQuest mit Windows. Gilt nur für dieses Benutzerkonto und braucht keine Adminrechte.</summary>
public static class Autostart
{
    public const string Argument = "--autostart";
    private const string Name = "LernQuest";

    /// <summary>Austauschbar für Tests.</summary>
    public static string KeyPath { get; set; } = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private static string Command => $"\"{Environment.ProcessPath}\" {Argument}";

    public static bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
            return key?.GetValue(Name) is string;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
            if (value) key.SetValue(Name, Command);
            else key.DeleteValue(Name, throwOnMissingValue: false);
        }
    }

    /// <summary>Wurde der Programmordner verschoben, zeigt der Eintrag ins Leere. Dann wird er erneuert.</summary>
    public static void RepairPath()
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
        if (key?.GetValue(Name) is string old && !File.Exists(old.Split('"').ElementAtOrDefault(1))) Enabled = true;
    }
}
