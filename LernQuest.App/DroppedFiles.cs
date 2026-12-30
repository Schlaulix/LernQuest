using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows;
using LernQuest.Core;
using IDataObject = System.Windows.IDataObject;

namespace LernQuest.App;

/// <summary>
/// Programme wie Teams oder Outlook ziehen oft Dateien herüber, die noch nicht auf der Festplatte liegen.
/// Windows liefert dann eine Namensliste und den Inhalt einzeln.
/// </summary>
public static class DroppedFiles
{
    private const string Names = "FileGroupDescriptorW", Contents = "FileContents";
    private const int EntrySize = 592, NameOffset = 72, NameBytes = 520;

    public static bool Has(IDataObject data) => data.GetDataPresent(Names) && data is System.Runtime.InteropServices.ComTypes.IDataObject;

    /// <summary>Speichert lesbare Dateien im Ordner. Muss noch während des Ablegens laufen, danach sind die Daten weg.</summary>
    public static List<string> Save(IDataObject data, string folder)
    {
        using var list = (MemoryStream)data.GetData(Names)!;
        var bytes = list.ToArray();
        var paths = new List<string>();
        var count = Math.Min(BitConverter.ToInt32(bytes, 0), (bytes.Length - 4) / EntrySize);
        for (var i = 0; i < count; i++)
        {
            var raw = Encoding.Unicode.GetString(bytes, 4 + i * EntrySize + NameOffset, NameBytes);
            // Nur der reine Dateiname zählt, sonst könnte ein Pfad aus dem Ordner herausführen.
            var name = Path.GetFileName(raw.Split('\0')[0].Replace('/', '\\'));
            if (name == "" || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;
            var path = Path.Combine(folder, name);
            // Nicht lesbare Arten gar nicht erst laden. Die leere Datei führt später zur passenden Meldung.
            var readable = TextExtractor.Extensions.Contains(Path.GetExtension(name).ToLowerInvariant());
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(path, readable ? Read((System.Runtime.InteropServices.ComTypes.IDataObject)data, i) : []);
            paths.Add(path);
        }
        return paths;
    }

    private static byte[] Read(System.Runtime.InteropServices.ComTypes.IDataObject data, int index)
    {
        var format = new FORMATETC
        {
            cfFormat = unchecked((short)DataFormats.GetDataFormat(Contents).Id), dwAspect = DVASPECT.DVASPECT_CONTENT,
            lindex = index, tymed = TYMED.TYMED_ISTREAM | TYMED.TYMED_HGLOBAL
        };
        data.GetData(ref format, out var medium);
        try
        {
            if (medium.tymed == TYMED.TYMED_HGLOBAL)
            {
                var result = new byte[(int)GlobalSize(medium.unionmember)];
                var pointer = GlobalLock(medium.unionmember);
                try { Marshal.Copy(pointer, result, 0, result.Length); }
                finally { GlobalUnlock(medium.unionmember); }
                return result;
            }
            var stream = (IStream)Marshal.GetObjectForIUnknown(medium.unionmember);
            using var output = new MemoryStream();
            var buffer = new byte[81920];
            var read = Marshal.AllocCoTaskMem(sizeof(int));
            try
            {
                while (true)
                {
                    stream.Read(buffer, buffer.Length, read);
                    var n = Marshal.ReadInt32(read);
                    if (n == 0) return output.ToArray();
                    output.Write(buffer, 0, n);
                }
            }
            finally { Marshal.FreeCoTaskMem(read); }
        }
        finally { ReleaseStgMedium(ref medium); }
    }

    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr handle);
    [DllImport("ole32.dll")] private static extern void ReleaseStgMedium(ref STGMEDIUM medium);
}
