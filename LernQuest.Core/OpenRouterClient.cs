using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace LernQuest.Core;

/// <summary>Viele Modelle über einen Key, darunter kostenlose.</summary>
public sealed class OpenRouterClient(string apiKey, string model, HttpMessageHandler? handler = null) : IAiClient, IDisposable
{
    /// <summary>OpenRouter sucht selbst ein kostenloses Modell aus, das zur Anfrage passt.</summary>
    public const string DefaultModel = "openrouter/free";
    private const int MaxOutput = 20000, Attempts = 4;
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(70); // das Minutenlimit ist danach sicher vorbei

    private readonly HttpClient _http = Http(apiKey, handler, TimeSpan.FromMinutes(5));

    public string Name => $"OpenRouter ({model})";
    // Gratis sind nur wenige Anfragen am Tag erlaubt, kleine Modelle verlieren bei langen Texten aber den Überblick.
    public int ChunkCharacters => 12000;

    /// <summary>Austauschbar, damit Tests nicht wirklich warten.</summary>
    public Func<TimeSpan, CancellationToken, Task> Wait { get; init; } = Task.Delay;

    /// <summary>Prüft den Key und listet passende Modelle, kostenlose zuerst. FreeLeft: kostenlose Anfragen, die heute noch gehen.</summary>
    public static async Task<(List<string> Models, int? FreeLeft)> ModelsAsync(string apiKey, CancellationToken ct, HttpMessageHandler? handler = null)
    {
        using var http = Http(apiKey, handler, TimeSpan.FromSeconds(20));
        return await Guard(async () =>
        {
            // Die Modellliste gibt es auch ohne gültigen Key, deshalb wird er extra geprüft.
            using var key = await Get("key");
            int? left = key.RootElement.GetProperty("data").TryGetProperty("free_model_daily_requests", out var free)
                && free.ValueKind == JsonValueKind.Object && free.TryGetProperty("remaining", out var r) && r.TryGetInt32(out var n) ? n : null;

            using var json = await Get("models?supported_parameters=structured_outputs");
            var models = json.RootElement.GetProperty("data").EnumerateArray()
                .Select(m => (Id: m.GetProperty("id").GetString()!, Free: IsFree(m.GetProperty("pricing"))))
                .Where(m => m.Id != DefaultModel)
                .OrderByDescending(m => m.Free).ThenBy(m => m.Id, StringComparer.Ordinal).Select(m => m.Id);
            return (models.Prepend(DefaultModel).ToList(), left);
        }, ct);

        async Task<JsonDocument> Get(string path)
        {
            using var response = await http.GetAsync(path, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode) throw Failure((int)response.StatusCode, Message(body), "");
            return JsonDocument.Parse(body);
        }
    }

    public Task<string> CompleteAsync(string system, string user, object schema, CancellationToken ct) => Guard(async () =>
    {
        var request = new
        {
            model,
            max_tokens = MaxOutput,
            messages = new[]
            {
                // Manche Anbieter nehmen das Schema nur als Hinweis, deshalb steht es auch im Text.
                new { role = "system", content = system + "\nSchema:\n" + JsonSerializer.Serialize(schema) },
                new { role = "user", content = user }
            },
            response_format = new { type = "json_schema", json_schema = new { name = "antwort", strict = true, schema } },
            provider = new { require_parameters = true }
        };
        for (var attempt = 1; ; attempt++)
        {
            using var response = await _http.PostAsJsonAsync("chat/completions", request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            var (status, message, content) = Read((int)response.StatusCode, body);
            if (content is not null) return content;

            var wait = WaitTime(response.Headers, attempt);
            if (status is not (408 or 429 or 500 or 502 or 503 or 504) || attempt == Attempts || wait > LongestWait)
                throw Failure(status, message, model, daily: status == 429 && wait > LongestWait);
            await Wait(wait, ct);
        }
    }, ct);

    public void Dispose() => _http.Dispose();

    /// <summary>Fehler können auch in einer Antwort mit Status 200 stecken.</summary>
    private static (int Status, string Message, string? Content) Read(int status, string body)
    {
        if (status != 200) return (status, Message(body), null);
        JsonDocument json;
        // Leere oder abgerissene Antwort: wie eine Störung des Anbieters behandeln.
        try { json = JsonDocument.Parse(body); }
        catch (JsonException) { return (502, "Antwort nicht lesbar", null); }
        using (json)
        {
            var root = json.RootElement;
            if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object) return (Code(error), Message(body), null);
            if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
                return (502, "Antwort ohne Inhalt", null);
            var choice = choices[0];
            if (choice.TryGetProperty("error", out error) && error.ValueKind == JsonValueKind.Object) return (Code(error), Message(choice.GetRawText()), null);
            var reason = choice.TryGetProperty("finish_reason", out var f) ? f.GetString() : null;
            var text = choice.TryGetProperty("message", out var m) && m.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()! : "";
            if (reason != "stop") throw new AiAnswerException("Antwort nicht vollständig: " + reason);
            // Manche Modelle rahmen das JSON mit Text oder ``` ein.
            var (start, end) = (text.IndexOf('{'), text.LastIndexOf('}'));
            return start < 0 || end < start ? throw new AiAnswerException("Antwort ohne JSON") : (200, "", text[start..(end + 1)]);
        }
    }

    private static TimeSpan WaitTime(HttpResponseHeaders headers, int attempt)
    {
        if (headers.RetryAfter?.Delta is { } delta) return delta;
        if (headers.TryGetValues("X-RateLimit-Reset", out var values) && long.TryParse(values.First(), out var reset)
            && DateTimeOffset.FromUnixTimeMilliseconds(reset) - DateTimeOffset.UtcNow is var left && left > TimeSpan.Zero)
            return left + TimeSpan.FromSeconds(1);
        return TimeSpan.FromSeconds(5 * attempt * attempt);
    }

    private static AiException Failure(int status, string message, string model, bool daily = false) => new(status switch
    {
        401 => "OpenRouter lehnt den API-Key ab. Prüfe ihn in den KI-Einstellungen.",
        402 => "Dein OpenRouter-Guthaben reicht nicht. Nimm in den KI-Einstellungen ein kostenloses Modell, z. B. " + DefaultModel + ".",
        403 => "OpenRouter hat die Anfrage abgelehnt: " + message,
        404 => $"Das Modell „{model}“ gibt es bei OpenRouter nicht, oder es passt nicht zu LernQuest. Wähle in den KI-Einstellungen ein anderes. ({message})",
        429 when daily => "Deine kostenlosen OpenRouter-Anfragen sind für heute aufgebraucht. Morgen geht es weiter.",
        429 => "Das Modell ist gerade überlastet. Versuch es später noch einmal oder wähle in den KI-Einstellungen ein anderes.",
        408 or 500 or 502 or 503 or 504 => "Das Modell ist gerade nicht erreichbar. Versuch es später noch einmal oder wähle in den KI-Einstellungen ein anderes.",
        _ => $"OpenRouter meldet einen Fehler ({status}): {message}"
    });

    private static async Task<T> Guard<T>(Func<Task<T>> call, CancellationToken ct)
    {
        try { return await call(); }
        catch (HttpRequestException ex) { throw new AiException("OpenRouter ist nicht erreichbar. Prüfe deine Internetverbindung.", ex); }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new AiException("OpenRouter braucht zu lange. Versuch es noch einmal oder wähle in den KI-Einstellungen ein anderes Modell.", ex);
        }
    }

    private static HttpClient Http(string apiKey, HttpMessageHandler? handler, TimeSpan timeout)
    {
        // Ein Key mit Umbruch oder Umlaut würde sonst erst beim Senden mit einer unklaren Meldung scheitern.
        if (apiKey.Any(c => c is <= ' ' or > '~')) throw new AiException("Der API-Key enthält ungültige Zeichen. Kopiere ihn noch einmal.");
        return new HttpClient(handler ?? new HttpClientHandler(), handler is null)
        {
            BaseAddress = new("https://openrouter.ai/api/v1/"), Timeout = timeout,
            DefaultRequestHeaders = { Authorization = new("Bearer", apiKey) }
        };
    }

    private static bool IsFree(JsonElement pricing) => new[] { "prompt", "completion" }.All(p =>
        pricing.TryGetProperty(p, out var v) && decimal.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var price) && price == 0);

    private static int Code(JsonElement error) =>
        error.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var code) ? code : 502;

    private static string Message(string body)
    {
        try { return JsonDocument.Parse(body).RootElement.GetProperty("error").GetProperty("message").GetString() ?? ""; }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { return "keine nähere Angabe"; }
    }
}
