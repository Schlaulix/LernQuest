namespace LernQuest.Core;

/// <summary>Eine Lernkarte: mit Antworten eine Frage, ohne Antworten eine Kurzinfo.</summary>
public sealed record Card(
    string Id,
    string Subject,
    string Text,
    string[]? Options = null,
    int CorrectIndex = 0,
    string? Explanation = null,
    string? Image = null)
{
    public const int MaxOptions = 4;

    public bool IsQuestion => Options is { Length: > 0 };

    public bool IsValid =>
        !string.IsNullOrWhiteSpace(Id) && !string.IsNullOrWhiteSpace(Text) &&
        (!IsQuestion || (Options!.Length is >= 2 and <= MaxOptions
                         && CorrectIndex >= 0 && CorrectIndex < Options.Length));

    /// <summary>Mischt die Antworten, damit man sich nicht die Taste statt der Lösung merkt.</summary>
    public Card Shuffled(Random random)
    {
        if (!IsQuestion) return this;
        var order = Enumerable.Range(0, Options!.Length).ToArray();
        random.Shuffle(order);
        return this with
        {
            Options = order.Select(i => Options[i]).ToArray(),
            CorrectIndex = Array.IndexOf(order, CorrectIndex)
        };
    }
}
