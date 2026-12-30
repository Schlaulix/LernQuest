using System.Net;
using System.Text.Json;
using LernQuest.Core;

namespace LernQuest.Tests;

public class OpenRouterTests
{
    private sealed class Server(params (int Status, string Body, string? Header)[] answers) : HttpMessageHandler
    {
        public List<(string Url, string? Auth, string Body)> Requests { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add((request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(), request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct)));
            var (status, body, header) = answers[Math.Min(Requests.Count, answers.Length) - 1];
            var response = new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body) };
            if (header is not null) response.Headers.Add(header.Split('=')[0], header.Split('=')[1]);
            return response;
        }
    }

    private static (int, string, string?) Ok(string content, string reason = "stop") =>
        (200, JsonSerializer.Serialize(new { choices = new[] { new { finish_reason = reason, message = new { content } } } }), null);
    private static (int, string, string?) Error(int status, string? header = null, int http = 0) =>
        (http == 0 ? status : http, $$$"""{"error":{"code":{{{status}}},"message":"Grund"}}""", header);

    private static async Task<(string? Answer, Exception? Error, List<TimeSpan> Waits)> Ask(Server server)
    {
        var waits = new List<TimeSpan>();
        using var ai = new OpenRouterClient("key", "a/b:free", server) { Wait = (t, _) => { waits.Add(t); return Task.CompletedTask; } };
        try { return (await ai.CompleteAsync("System", "Frage", new { type = "object" }, CancellationToken.None), null, waits); }
        catch (Exception ex) { return (null, ex, waits); }
    }

    [Fact]
    public async Task SendsSchemaAndUnwrapsJson()
    {
        var server = new Server(Ok("Hier:\n```json\n{\"a\":{\"b\":1}}\n```"));
        Assert.Equal("{\"a\":{\"b\":1}}", (await Ask(server)).Answer);
        var (url, auth, body) = Assert.Single(server.Requests);
        Assert.Equal(("https://openrouter.ai/api/v1/chat/completions", "Bearer key"), (url, auth));
        var json = JsonDocument.Parse(body).RootElement;
        Assert.Equal("a/b:free", json.GetProperty("model").GetString());
        var format = json.GetProperty("response_format");
        Assert.Equal("json_schema", format.GetProperty("type").GetString());
        Assert.True(format.GetProperty("json_schema").GetProperty("strict").GetBoolean());
        Assert.Equal("object", format.GetProperty("json_schema").GetProperty("schema").GetProperty("type").GetString());
        Assert.True(json.GetProperty("provider").GetProperty("require_parameters").GetBoolean());
    }

    [Fact]
    public async Task WaitsAndRetriesWhenBusy()
    {
        // Der dritte Fehler steckt in einer Antwort mit Status 200.
        var (answer, _, waits) = await Ask(new(Error(429, "Retry-After=7"), Error(503), Error(502, http: 200), Ok("{}")));
        Assert.Equal("{}", answer);
        Assert.Equal([7, 20, 45], waits.Select(w => w.TotalSeconds));

        var server = new Server(Error(503));
        Assert.Contains("nicht erreichbar", Assert.IsType<AiException>((await Ask(server)).Error).Message);
        Assert.Equal(4, server.Requests.Count);
    }

    [Fact]
    public async Task DailyLimitIsReportedAtOnce()
    {
        var reset = DateTimeOffset.UtcNow.AddHours(5).ToUnixTimeMilliseconds();
        var server = new Server(Error(429, "X-RateLimit-Reset=" + reset));
        Assert.Contains("für heute aufgebraucht", (await Ask(server)).Error!.Message);
        Assert.Single(server.Requests);
    }

    [Theory]
    [InlineData(401, "API-Key")] [InlineData(402, "Guthaben")] [InlineData(403, "Grund")] [InlineData(404, "a/b:free")] [InlineData(400, "Grund")]
    public async Task OtherErrorsStopWithAClearMessage(int status, string expected)
    {
        var server = new Server(Error(status));
        Assert.Contains(expected, Assert.IsType<AiException>((await Ask(server)).Error).Message);
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task UselessAnswersOnlyAffectOnePart()
    {
        Assert.IsType<AiAnswerException>((await Ask(new(Ok("{\"a\":", "length")))).Error);
        Assert.IsType<AiAnswerException>((await Ask(new(Ok("Das kann ich nicht.")))).Error);
        var failed = (200, """{"choices":[{"finish_reason":"error","error":{"code":403,"message":"Nein"},"message":{"content":"x"}}]}""", (string?)null);
        Assert.Contains("Nein", Assert.IsType<AiException>((await Ask(new(failed))).Error).Message);
    }

    [Fact]
    public async Task ModelsCheckTheKeyAndListFreeOnesFirst()
    {
        var server = new Server(
            (200, """{"data":{"free_model_daily_requests":{"used":8,"limit":50,"remaining":42}}}""", null),
            (200, """{"data":[{"id":"a/teuer","pricing":{"prompt":"0.000001","completion":"0"}},{"id":"b/x:free","pricing":{"prompt":"0","completion":"0"}},{"id":"openrouter/free","pricing":{"prompt":"0","completion":"0"}},{"id":"auto","pricing":{"prompt":"-1","completion":"-1"}}]}""", null));
        var (models, left) = await OpenRouterClient.ModelsAsync("key", CancellationToken.None, server);
        Assert.Equal(["openrouter/free", "b/x:free", "a/teuer", "auto"], models);
        Assert.Equal(42, left);

        await Assert.ThrowsAsync<AiException>(() => OpenRouterClient.ModelsAsync("key", CancellationToken.None, new Server(Error(401))));
        await Assert.ThrowsAsync<AiException>(() => OpenRouterClient.ModelsAsync("kéy\n", CancellationToken.None, server));
    }
}
