using System.IO;
using LernQuest.Core;
using Microsoft.Win32;

namespace LernQuest.App;

/// <summary>Findet Teams-Ordner, die OneDrive auf diesen PC abgleicht. Dafür braucht LernQuest keine Anmeldung.</summary>
public static class TeamsFolders
{
    /// <summary>Austauschbar für Tests.</summary>
    public static string KeyPath { get; set; } = @"Software\SyncEngines\Providers\OneDrive";

    public const string HowTo = "Auf diesem PC ist noch kein Team verfügbar. So geht es: Öffne in Teams den Kanal, dann „Dateien“ und dort „Synchronisieren“ "
        + "oder „Verknüpfung zu OneDrive hinzufügen“. Du kannst Dateien auch in Teams herunterladen und hierher ziehen.";

    /// <summary>Teams zuerst, danach das OneDrive der Schule. Dort liegen Dateien aus Chats und Verknüpfungen.</summary>
    public static List<string> Find()
    {
        using var root = Registry.CurrentUser.OpenSubKey(KeyPath);
        var found = new List<(string Type, string Path)>();
        foreach (var name in root?.GetSubKeyNames() ?? [])
        {
            using var key = root!.OpenSubKey(name);
            if (key?.GetValue("MountPoint") is string path && Directory.Exists(path)) found.Add((key.GetValue("LibraryType") as string ?? "", path));
        }
        return [.. found.Where(f => f.Type == "teamsite").Concat(found.Where(f => f.Type == "mysite"))
            .Select(f => f.Path).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    public static string[] Pick(List<string> folders)
    {
        var types = string.Join(";", TextExtractor.Extensions.Select(e => "*" + e));
        var dialog = new OpenFileDialog
        {
            Multiselect = true, Title = "Dateien aus Teams auswählen", Filter = $"Unterlagen|{types}|Alle Dateien|*.*", InitialDirectory = folders[0],
            CustomPlaces = [.. folders.Select(f => new FileDialogCustomPlace(f))] // stehen links zur Auswahl
        };
        return dialog.ShowDialog() == true ? dialog.FileNames : [];
    }
}
