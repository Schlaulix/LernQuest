using System.Security.Cryptography;
using System.Text;
using LernQuest.Core;

namespace LernQuest.App;

public enum AiProvider { Lokal, Claude, ChatGpt, OpenRouter }

public sealed class AiSettings
{
    private const string FileName = "ki.json";

    public AiProvider Provider { get; set; } = AiProvider.Lokal;
    public string LocalModel { get; set; } = "";
    public string ClaudeModel { get; set; } = ClaudeAi.DefaultModel;
    public string ChatGptModel { get; set; } = "";
    public string OpenRouterModel { get; set; } = OpenRouterClient.DefaultModel;
    /// <summary>Verschlüsselt, nur dieses Windows-Konto kann den Key lesen.</summary>
    public string ClaudeKeyProtected { get; set; } = "";
    public string ChatGptKeyProtected { get; set; } = "";
    public string OpenRouterKeyProtected { get; set; } = "";

    public static AiSettings Load() => Storage.Load<AiSettings>(FileName);
    public void Save() => Storage.Save(FileName, this);

    public static string Protect(string key) => key == "" ? "" :
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser));

    public static string Unprotect(string value)
    {
        if (value == "") return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(value), null, DataProtectionScope.CurrentUser)); }
        catch (Exception ex) when (ex is CryptographicException or FormatException) { return ""; } // z. B. von einem anderen PC kopiert
    }

    public string Description => Provider switch
    {
        AiProvider.Claude => $"Claude ({ClaudeModel}). Der Text deiner Unterlagen wird an Anthropic geschickt.",
        AiProvider.ChatGpt => $"ChatGPT ({ChatGptModel}). Der Text deiner Unterlagen wird an OpenAI geschickt.",
        AiProvider.OpenRouter => $"OpenRouter ({OpenRouterModel}). Der Text deiner Unterlagen wird an OpenRouter und den Anbieter des Modells geschickt.",
        _ => "Lokale KI, gratis. Alles bleibt auf deinem PC. Sie braucht die Grafikkarte, also am besten nicht während du spielst."
    };

    /// <summary>Austauschbar, damit Tests ohne echte KI laufen.</summary>
    public static Func<AiSettings, CancellationToken, Task<IAiClient>> Create { get; set; } = async (s, ct) =>
    {
        switch (s.Provider)
        {
            case AiProvider.Claude:
                var claude = Unprotect(s.ClaudeKeyProtected);
                return claude == "" ? throw new AiException("Trag zuerst deinen Claude-API-Key ein.") : new ClaudeAi(claude, s.ClaudeModel);
            case AiProvider.ChatGpt:
                var gpt = Unprotect(s.ChatGptKeyProtected);
                if (gpt == "") throw new AiException("Trag zuerst deinen ChatGPT-API-Key ein.");
                return s.ChatGptModel == "" ? throw new AiException("Wähle in den KI-Einstellungen ein ChatGPT-Modell.") : new ChatGptAi(gpt, s.ChatGptModel);
            case AiProvider.OpenRouter:
                var router = Unprotect(s.OpenRouterKeyProtected);
                return router == "" ? throw new AiException("Trag zuerst deinen OpenRouter-API-Key ein.") : new OpenRouterClient(router, s.OpenRouterModel);
            default:
                var models = await OllamaClient.ModelsAsync(ct);
                if (models.Count == 0) throw new AiException("Ollama läuft, hat aber noch kein Modell. Wähle auf ollama.com eins aus und lade es.");
                return new OllamaClient(models.Contains(s.LocalModel) ? s.LocalModel : models[0]);
        }
    };
}
