using System.Net;
using System.Net.Http;
using System.Text;

namespace LernQuest.Core;

/// <summary>Meldungen sind für die Anzeige gedacht und enthalten nie den Link.</summary>
public sealed class UntisException(string message) : Exception(message);

/// <summary>
/// Holt den Stundenplan über den Kalender-Link von WebUntis. Nur lesend, nur verschlüsselt und nur von webuntis.com.
/// Der Link ist wie ein Passwort zu behandeln: Er darf in keiner Meldung und keinem Protokoll stehen.
/// </summary>
public sealed class UntisClient : IDisposable
{
    private const int MaxBytes = 5 * 1024 * 1024, MaxRedirects = 3;
    private readonly HttpClient _http;

    public UntisClient(HttpMessageHandler? handler = null) =>
        // Weiterleitungen prüft LoadAsync selbst, sonst könnte der Link bei einem fremden Server landen.
        _http = new(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = Timeout.InfiniteTimeSpan };

    public void Dispose() => _http.Dispose();

    /// <summary>Gibt die geprüfte Adresse zurück oder erklärt, was nicht stimmt.</summary>
    public static Uri Check(string link)
    {
        link = link.Trim();
        // Kalender-Links beginnen oft mit webcal. Daraus wird immer die verschlüsselte Verbindung.
        foreach (var start in new[] { "webcals://", "webcal://" })
            if (link.StartsWith(start, StringComparison.OrdinalIgnoreCase)) link = "https://" + link[start.Length..];
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri)) throw new UntisException("Das ist kein vollständiger Link. Er beginnt mit https:// oder webcal://.");
        if (uri.Scheme == Uri.UriSchemeHttp) throw new UntisException("Dieser Link ist unverschlüsselt. LernQuest nimmt nur Links mit https://.");
        if (!Trusted(uri)) throw new UntisException("Das ist kein Link von WebUntis. Die Adresse muss auf webuntis.com liegen.");
        return uri;
    }

    private static bool Trusted(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo == ""
        && (uri.IdnHost.Equals("webuntis.com", StringComparison.OrdinalIgnoreCase) || uri.IdnHost.EndsWith(".webuntis.com", StringComparison.OrdinalIgnoreCase));

    public async Task<List<Lesson>> LoadAsync(string link, CancellationToken ct = default)
    {
        var uri = Check(link);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            for (var hop = 0; hop <= MaxRedirects; hop++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
                if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } next)
                {
                    uri = new Uri(uri, next);
                    if (!Trusted(uri)) throw new UntisException("WebUntis wollte auf eine fremde Seite weiterleiten. LernQuest hat abgebrochen.");
                    continue;
                }
                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.Gone)
                    throw new UntisException("WebUntis nimmt den Link nicht an. Kopiere ihn dort noch einmal oder erstelle einen neuen.");
                if (!response.IsSuccessStatusCode) throw new UntisException($"WebUntis antwortet gerade nicht richtig (Fehler {(int)response.StatusCode}). Versuch es später noch einmal.");
                var text = await ReadAsync(response, limit.Token).ConfigureAwait(false);
                if (!Ical.IsCalendar(text)) throw new UntisException("Hinter dem Link steckt kein Kalender. Nimm in WebUntis den Link für das Kalender-Abo (iCal), nicht die Adresse der Seite.");
                return Ical.Parse(text);
            }
            throw new UntisException("WebUntis leitet zu oft weiter. LernQuest hat abgebrochen.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new UntisException("WebUntis antwortet nicht. Versuch es später noch einmal."); }
        // Die ursprüngliche Meldung könnte die Adresse enthalten, darum wird sie nicht weitergegeben.
        catch (HttpRequestException ex)
        {
            throw new UntisException(ex.HttpRequestError == HttpRequestError.SecureConnectionError
                ? "Die sichere Verbindung zu WebUntis ist fehlgeschlagen. LernQuest hat nichts übertragen."
                : "WebUntis ist nicht erreichbar. Bist du mit dem Internet verbunden?");
        }
        catch (System.IO.IOException) { throw new UntisException("Die Verbindung zu WebUntis ist abgebrochen. Versuch es noch einmal."); }
    }

    private static async Task<string> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var data = new System.IO.MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (data.Length + read > MaxBytes) throw new UntisException("Der Kalender ist ungewöhnlich groß. LernQuest hat abgebrochen.");
            data.Write(buffer, 0, read);
        }
        return Encoding.UTF8.GetString(data.GetBuffer(), 0, (int)data.Length);
    }
}
