using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace LernQuest.Core;

/// <summary>Lokale KI über Ollama. Kostenlos, ohne Key, und nichts verlässt den PC.</summary>
public sealed class OllamaClient(string model, Uri? address = null) : IAiClient, IAsyncDisposable
{
    public static readonly Uri DefaultAddress = new("http://localhost:11434/");
    private const int Context = 12288, MaxOutput = 5000;

    private readonly HttpClient _http = new() { BaseAddress = address ?? DefaultAddress, Timeout = TimeSpan.FromMinutes(10) };

    public string Name => $"Lokale KI ({model})";
    public int ChunkCharacters => 6000;

    /// <summary>Installierte Modelle, die Text schreiben können.</summary>
    public static async Task<List<string>> ModelsAsync(CancellationToken ct, Uri? address = null)
    {
        using var http = new HttpClient { BaseAddress = address ?? DefaultAddress, Timeout = TimeSpan.FromSeconds(5) };
        try
        {
            using var json = JsonDocument.Parse(await http.GetStringAsync("api/tags", ct));
            return [.. json.RootElement.GetProperty("models").EnumerateArray()
                .Where(m => !m.TryGetProperty("capabilities", out var c) || c.EnumerateArray().Any(x => x.GetString() == "completion"))
                .Select(m => m.GetProperty("name").GetString()!)];
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new AiException("Die lokale KI ist nicht erreichbar. Starte Ollama oder installiere es von ollama.com.", ex);
        }
    }

    public async Task<string> CompleteAsync(string system, string user, object schema, CancellationToken ct)
    {
        try
        {
            using var response = await _http.PostAsJsonAsync("api/chat", new
            {
                model, stream = false, think = (bool?)null, format = schema, keep_alive = "2m",
                messages = new[] { new { role = "system", content = system }, new { role = "user", content = user } },
                options = new { num_ctx = Context, num_predict = MaxOutput, temperature = 0.3 }
            }, new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull }, ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
                throw new AiException($"Das Modell „{model}“ ist nicht installiert. Wähle in den KI-Einstellungen ein anderes.");
            if (!response.IsSuccessStatusCode)
                throw new AiException("Die lokale KI meldet einen Fehler: " + Error(await response.Content.ReadAsStringAsync(ct)));
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (json.RootElement.TryGetProperty("done_reason", out var reason) && reason.GetString() == "length")
                throw new AiAnswerException("Antwort abgeschnitten");
            return json.RootElement.GetProperty("message").GetProperty("content").GetString() ?? "";
        }
        catch (HttpRequestException ex)
        {
            throw new AiException("Die Verbindung zur lokalen KI ist abgebrochen. Läuft Ollama noch?", ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new AiException("Die lokale KI braucht zu lange. Nimm in den KI-Einstellungen ein kleineres Modell.", ex);
        }
    }

    /// <summary>Gibt den Grafikspeicher sofort wieder frei, damit das Spiel ihn hat.</summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var _ = await _http.PostAsJsonAsync("api/generate", new { model, keep_alive = 0 }, limit.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { }
        _http.Dispose();
    }

    private static string Error(string body)
    {
        try { return JsonDocument.Parse(body).RootElement.GetProperty("error").GetString() ?? body; }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { return body; }
    }
}
