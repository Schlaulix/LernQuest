using System.Windows;
using System.Windows.Controls;
using LernQuest.Core;

namespace LernQuest.App;

public partial class AiDialog : Window
{
    private readonly AiSettings _settings = AiSettings.Load();

    public AiDialog()
    {
        InitializeComponent();
        ProviderBox.ItemsSource = new Dictionary<AiProvider, string>
        {
            [AiProvider.Lokal] = "Lokale KI (gratis, ohne Key)", [AiProvider.OpenRouter] = "OpenRouter (viele Modelle, auch gratis)",
            [AiProvider.Claude] = "Claude (eigener API-Key)", [AiProvider.ChatGpt] = "ChatGPT (eigener API-Key)"
        };
        ProviderBox.SelectedValue = _settings.Provider;
    }

    private AiProvider Provider => (AiProvider)ProviderBox.SelectedValue;

    private void OnProviderChanged(object sender, SelectionChangedEventArgs e)
    {
        var local = Provider == AiProvider.Lokal;
        KeyBox.Visibility = KeyLabel.Visibility = local ? Visibility.Collapsed : Visibility.Visible;
        KeyBox.Password = AiSettings.Unprotect(Provider switch
        {
            AiProvider.Claude => _settings.ClaudeKeyProtected, AiProvider.ChatGpt => _settings.ChatGptKeyProtected,
            AiProvider.OpenRouter => _settings.OpenRouterKeyProtected, _ => ""
        });
        ModelBox.ItemsSource = null;
        ModelBox.Text = Provider switch
        {
            AiProvider.Claude => _settings.ClaudeModel, AiProvider.ChatGpt => _settings.ChatGptModel,
            AiProvider.OpenRouter => _settings.OpenRouterModel, _ => _settings.LocalModel
        };
        InfoText.Text = Provider switch
        {
            AiProvider.Lokal => "Läuft über Ollama auf deinem PC. Ohne Auswahl nimmt LernQuest das erste installierte Modell.",
            AiProvider.OpenRouter => "Den Key bekommst du auf openrouter.ai unter „Keys“. „openrouter/free“ und Modelle mit „:free“ kosten nichts, "
                + "haben aber ein Tageslimit. Manche Anbieter speichern Texte oder trainieren damit, also nimm keine persönlichen Unterlagen. "
                + "Der Key wird verschlüsselt auf diesem PC gespeichert.",
            _ => "Jeder Lernplan kostet Guthaben bei deinem Anbieter. Der Key wird verschlüsselt auf diesem PC gespeichert."
        };
        ErrorText.Text = "";
    }

    private async void OnLoadModels(object sender, RoutedEventArgs e)
    {
        var provider = Provider;
        var key = KeyBox.Password.Trim();
        ErrorText.Text = "";
        if (provider != AiProvider.Lokal && key == "") { ErrorText.Text = "Bitte trag zuerst den API-Key ein."; return; }
        LoadButton.IsEnabled = false;
        try
        {
            int? freeLeft = null;
            var models = provider switch
            {
                AiProvider.Claude => await ClaudeAi.ModelsAsync(key),
                AiProvider.ChatGpt => await ChatGptAi.ModelsAsync(key),
                AiProvider.OpenRouter => await OpenRouterModels(),
                _ => await OllamaClient.ModelsAsync(CancellationToken.None)
            };
            if (provider != Provider) return; // inzwischen umgeschaltet
            var current = ModelBox.Text;
            ModelBox.ItemsSource = models;
            ModelBox.Text = models.Contains(current) ? current : models.FirstOrDefault() ?? "";
            InfoText.Text = models.Count == 0 ? "Es ist noch kein Modell installiert." : $"Verbindung klappt, {models.Count} Modelle gefunden."
                + (freeLeft is { } n ? $" Heute gehen noch {n} kostenlose Anfragen." : "");

            async Task<List<string>> OpenRouterModels()
            {
                (var list, freeLeft) = await OpenRouterClient.ModelsAsync(key, CancellationToken.None);
                return list;
            }
        }
        catch (AiException ex) { ErrorText.Text = ex.Message; }
        finally { LoadButton.IsEnabled = true; }
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var key = KeyBox.Password.Trim();
        var model = ModelBox.Text.Trim();
        if (Provider != AiProvider.Lokal && (key == "" || model == ""))
        {
            ErrorText.Text = "Bitte gib API-Key und Modell an. „Modelle laden“ zeigt dir die Auswahl.";
            return;
        }
        _settings.Provider = Provider;
        switch (Provider)
        {
            case AiProvider.Claude: (_settings.ClaudeKeyProtected, _settings.ClaudeModel) = (AiSettings.Protect(key), model); break;
            case AiProvider.ChatGpt: (_settings.ChatGptKeyProtected, _settings.ChatGptModel) = (AiSettings.Protect(key), model); break;
            case AiProvider.OpenRouter: (_settings.OpenRouterKeyProtected, _settings.OpenRouterModel) = (AiSettings.Protect(key), model); break;
            default: _settings.LocalModel = model; break;
        }
        _settings.Save();
        Close();
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();
}
