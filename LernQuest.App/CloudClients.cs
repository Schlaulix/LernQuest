using System.ClientModel;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Helpers;
using Anthropic.Models.Beta.Messages;
using LernQuest.Core;
using OpenAI;
using OpenAI.Chat;

namespace LernQuest.App;

public sealed class ClaudeAi(string apiKey, string model) : IAiClient
{
    public const string DefaultModel = "claude-opus-5-6";
    private readonly AnthropicClient _client = new() { ApiKey = apiKey };

    public string Name => $"Claude ({model})";
    public int ChunkCharacters => 24000;

    public static Task<List<string>> ModelsAsync(string apiKey) => Guard(async () =>
    {
        var list = new List<string>();
        var page = await new AnthropicClient { ApiKey = apiKey }.Models.List();
        await foreach (var m in page.Paginate()) list.Add(m.ID);
        return list;
    });

    public Task<string> CompleteAsync(string system, string user, object schema, CancellationToken ct) => Guard(async () =>
    {
        var message = await _client.Beta.Messages.CreateStreaming(new MessageCreateParams
        {
            Model = model,
            MaxTokens = 32000,
            System = system,
            Messages = [new BetaUserMessageParam { Content = user }],
            OutputConfig = new BetaOutputConfig
            {
                Effort = Effort.Medium,
                Format = new BetaJsonOutputFormat
                {
                    Schema = JsonSerializer.SerializeToElement(schema).EnumerateObject().ToDictionary(p => p.Name, p => p.Value)
                }
            },
            // Lehnt das Modell harmlosen Schulstoff ab, versucht es die API mit einem Ersatzmodell.
            Betas = ["server-side-fallback-2026-07-01"],
            Fallbacks = new Default()
        }, ct).Aggregate();
        if (message.StopReason != "end_turn") throw new AiAnswerException("Antwort nicht vollständig: " + message.StopReason);
        return message.Content.Select(b => b.Value).OfType<BetaTextBlock>().LastOrDefault()?.Text ?? "";
    });

    private static async Task<T> Guard<T>(Func<Task<T>> call)
    {
        try { return await call(); }
        catch (AnthropicUnauthorizedException ex) { throw new AiException("Claude lehnt den API-Key ab. Prüfe ihn in den KI-Einstellungen.", ex); }
        catch (AnthropicForbiddenException ex) { throw new AiException("Dein API-Key darf dieses Claude-Modell nicht nutzen.", ex); }
        catch (AnthropicNotFoundException ex) { throw new AiException("Dieses Claude-Modell gibt es nicht. Wähle in den KI-Einstellungen ein anderes.", ex); }
        catch (AnthropicRateLimitException ex) { throw new AiException("Claude ist gerade ausgelastet oder dein Limit ist erreicht. Versuch es später noch einmal.", ex); }
        catch (AnthropicIOException ex) { throw new AiException("Claude ist nicht erreichbar. Prüfe deine Internetverbindung.", ex); }
        catch (AnthropicServiceException ex) { throw new AiException("Claude meldet einen Fehler: " + ex.Message, ex); }
    }
}

public sealed class ChatGptAi(string apiKey, string model) : IAiClient
{
    private readonly ChatClient _client = new(model, apiKey);

    public string Name => $"ChatGPT ({model})";
    public int ChunkCharacters => 24000;

    public static Task<List<string>> ModelsAsync(string apiKey) => Guard(async () =>
        (await new OpenAIClient(apiKey).GetOpenAIModelClient().GetModelsAsync()).Value
            .Select(m => m.Id).Where(id => id.StartsWith("gpt-")).OrderDescending().ToList());

    public Task<string> CompleteAsync(string system, string user, object schema, CancellationToken ct) => Guard(async () =>
    {
        ChatCompletion answer = await _client.CompleteChatAsync(
            [new SystemChatMessage(system), new UserChatMessage(user)],
            new ChatCompletionOptions
            {
                ResponseFormat = ChatResponseFormat.CreateJsonSchemaFormat("antwort", BinaryData.FromObjectAsJson(schema), jsonSchemaIsStrict: true)
            }, ct);
        if (answer.FinishReason != ChatFinishReason.Stop || answer.Content.Count == 0)
            throw new AiAnswerException("Antwort nicht vollständig: " + answer.FinishReason);
        return answer.Content[0].Text;
    });

    private static async Task<T> Guard<T>(Func<Task<T>> call)
    {
        try { return await call(); }
        catch (ClientResultException ex)
        {
            throw new AiException(ex.Status switch
            {
                401 => "ChatGPT lehnt den API-Key ab. Prüfe ihn in den KI-Einstellungen.",
                403 => "Dein API-Key darf dieses ChatGPT-Modell nicht nutzen.",
                404 => "Dieses ChatGPT-Modell gibt es nicht. Wähle in den KI-Einstellungen ein anderes.",
                429 => "Dein ChatGPT-Limit oder Guthaben ist aufgebraucht. Prüfe dein OpenAI-Konto oder versuch es später.",
                0 => "ChatGPT ist nicht erreichbar. Prüfe deine Internetverbindung.",
                _ => "ChatGPT meldet einen Fehler: " + ex.Message
            }, ex);
        }
    }
}
