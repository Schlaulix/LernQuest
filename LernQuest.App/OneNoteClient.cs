using System.Runtime.InteropServices;
using LernQuest.Core;

namespace LernQuest.App;

public interface IOneNote : IDisposable
{
    string HierarchyXml();
    string PageXml(string pageId);
    /// <summary>Gibt die ganze Seite so aus, wie sie aussieht. Die Datei darf noch nicht existieren.</summary>
    void ExportXps(string pageId, string path);
}

/// <summary>Spricht mit dem installierten OneNote-Programm. Liest nur, ändert nie etwas.</summary>
public sealed class OneNoteClient : IOneNote
{
    private const int Pages = 4, BasicInfo = 0, Schema2013 = 2, Xps = 4;
    private readonly IApplication _app;

    /// <summary>Austauschbar für Tests.</summary>
    public static Func<IOneNote> Create { get; set; } = () => new OneNoteClient();

    private OneNoteClient()
    {
        var type = Type.GetTypeFromProgID("OneNote.Application")
            ?? throw new ExtractionException("OneNote ist auf diesem PC nicht installiert. LernQuest braucht das OneNote-Programm aus Microsoft 365, die Webversion reicht nicht.");
        _app = Call(() => (IApplication)Activator.CreateInstance(type)!);
    }

    public string HierarchyXml() => Call(() => { _app.GetHierarchy("", Pages, out var xml, Schema2013); return xml; });
    public string PageXml(string pageId) => Call(() => { _app.GetPageContent(pageId, out var xml, BasicInfo, Schema2013); return xml; });

    public void ExportXps(string pageId, string path) => Call(() => { _app.Publish(pageId, path, Xps, ""); return true; });

    private static T Call<T>(Func<T> action)
    {
        for (var attempt = 0; ; attempt++)
            try { return action(); }
            // OneNote ist gerade beschäftigt, z. B. weil es noch startet.
            catch (COMException ex) when (attempt < 10 && (uint)ex.HResult is 0x80010001 or 0x8001010A) { Thread.Sleep(300); }
            catch (COMException ex)
            {
                throw new ExtractionException("OneNote antwortet nicht. Öffne OneNote einmal, melde dich an und versuch es noch einmal.", ex);
            }
    }

    // Ohne Freigabe bliebe OneNote unsichtbar im Hintergrund offen.
    public void Dispose() => Marshal.FinalReleaseComObject(_app);

    /// <summary>
    /// Offizielle OneNote-Schnittstelle. „dynamic“ geht nicht, weil Office sie dafür auf 64 Bit nicht vollständig registriert.
    /// Die Reihenfolge ist fest vorgegeben. Funktionen, die etwas ändern würden, sind nur Platzhalter.
    /// </summary>
    [ComImport, Guid("452AC71A-B655-4967-A208-A4CC39DD7949"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IApplication
    {
        void GetHierarchy([MarshalAs(UnmanagedType.BStr)] string startNodeId, int scope, [MarshalAs(UnmanagedType.BStr)] out string xml, int schema);
        void UpdateHierarchyUnused();
        void OpenHierarchyUnused();
        void DeleteHierarchyUnused();
        void CreateNewPageUnused();
        void CloseNotebookUnused();
        void GetHierarchyParentUnused();
        void GetPageContent([MarshalAs(UnmanagedType.BStr)] string pageId, [MarshalAs(UnmanagedType.BStr)] out string xml, int pageInfo, int schema);
        void UpdatePageContentUnused();
        void GetBinaryPageContentUnused();
        void DeletePageContentUnused();
        void NavigateToUnused();
        void NavigateToUrlUnused();
        void Publish([MarshalAs(UnmanagedType.BStr)] string id, [MarshalAs(UnmanagedType.BStr)] string path, int format, [MarshalAs(UnmanagedType.BStr)] string exporter);
    }
}
