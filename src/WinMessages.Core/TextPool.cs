namespace WinMessages.Core;

/// <summary>Guarda una sola vez cada texto. Los eventos se repiten mucho: medido, ahorra nueve de cada diez MB de texto.</summary>
internal sealed class TextPool
{
    private readonly HashSet<string> texts = new(StringComparer.Ordinal);

    public EventEntry Share(EventEntry entry) => entry with
    {
        Computer = Share(entry.Computer),
        Provider = Share(entry.Provider),
        Message = entry.Message is { } message ? Share(message) : null,
        Properties = entry.Properties.Count == 0 ? [] : [.. entry.Properties.Select(Share)],
    };

    private string Share(string text)
    {
        if (texts.TryGetValue(text, out var known))
        {
            return known;
        }

        texts.Add(text);
        return text;
    }
}
