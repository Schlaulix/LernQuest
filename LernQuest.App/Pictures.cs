using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Xps.Packaging;

namespace LernQuest.App;

/// <summary>Seitenbilder aus OneNote und Ausschnitte für Karten.</summary>
public static class Pictures
{
    private const double Scale = 1.5; // 144 dpi, Handschrift bleibt lesbar
    private const int MaxPages = 30, MaxCardWidth = 900;

    /// <summary>Zeichnet jede Seite einer XPS-Datei als PNG. Leere Seiten fallen weg.</summary>
    public static List<byte[]> FromXps(string path)
    {
        // WPF zeichnet nur in einem STA-Thread.
        List<byte[]> result = [];
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var doc = new XpsDocument(path, FileAccess.Read);
                try
                {
                    var pages = doc.GetFixedDocumentSequence().DocumentPaginator;
                    for (var i = 0; i < Math.Min(MaxPages, pages.PageCount); i++)
                    {
                        using var page = pages.GetPage(i);
                        if (Draw(page.Visual, page.Size) is { } picture) result.Add(Encode(picture));
                    }
                }
                finally { doc.Close(); }
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return error is null ? result : throw new InvalidDataException("Das Seitenbild ist nicht lesbar.", error);
    }

    private static BitmapSource? Draw(Visual page, Size size)
    {
        var area = new Rect(size);
        var white = new DrawingVisual();
        using (var dc = white.RenderOpen()) dc.DrawRectangle(Brushes.White, null, area);
        var bitmap = new RenderTargetBitmap((int)(size.Width * Scale), (int)(size.Height * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        bitmap.Render(white);
        bitmap.Render(page);

        // Weißen Rand abschneiden, damit kleine Zeichnungen nicht verloren auf der Seite stehen.
        int w = bitmap.PixelWidth, h = bitmap.PixelHeight, left = w, top = h, right = -1, bottom = -1;
        var pixels = new byte[w * 4 * h];
        bitmap.CopyPixels(pixels, w * 4, 0);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = (y * w + x) * 4;
                if (pixels[i] > 245 && pixels[i + 1] > 245 && pixels[i + 2] > 245) continue;
                (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
            }
        if (right < 0) return null;
        const int margin = 16;
        (left, top) = (Math.Max(0, left - margin), Math.Max(0, top - margin));
        return new CroppedBitmap(bitmap, new Int32Rect(left, top, Math.Min(w, right + margin) - left, Math.Min(h, bottom + margin) - top));
    }

    /// <param name="area">Ausschnitt mit Werten von 0 bis 1.</param>
    public static BitmapSource? Crop(BitmapSource picture, Rect area)
    {
        area.Intersect(new Rect(0, 0, 1, 1));
        if (area.IsEmpty) return null;
        var pixels = new Int32Rect((int)(area.X * picture.PixelWidth), (int)(area.Y * picture.PixelHeight),
            (int)(area.Width * picture.PixelWidth), (int)(area.Height * picture.PixelHeight));
        if (pixels.Width < 10 || pixels.Height < 10) return null;
        BitmapSource crop = new CroppedBitmap(picture, pixels);
        if (crop.PixelWidth > MaxCardWidth) crop = new TransformedBitmap(crop, new ScaleTransform((double)MaxCardWidth / crop.PixelWidth, (double)MaxCardWidth / crop.PixelWidth));
        crop.Freeze();
        return crop;
    }

    public static byte[] Encode(BitmapSource picture)
    {
        using var stream = new MemoryStream();
        new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } }.Save(stream);
        return stream.ToArray();
    }

    /// <summary>Null, wenn das Bild fehlt oder beschädigt ist. Die Karte funktioniert dann trotzdem.</summary>
    public static BitmapSource? Load(string? name)
    {
        if (name is null || !Storage.Exists(name)) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad; // Datei danach nicht mehr festhalten
            image.StreamSource = new MemoryStream(Storage.LoadBytes(name));
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException) { return null; }
    }
}
