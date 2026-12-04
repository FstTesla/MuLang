namespace MuLang.LanguageServer;

internal sealed record EditorHoverArgument(
    string Name,
    string Type,
    IReadOnlyList<EditorHoverPart> Description
)
{
    public string FormatIndex(int index) => Type switch
    {
        "span" => $"#{index}A #{index}B",
        "constant" => $"#{index}A #{index}B?",
        "integer..." => $"#{index}...",
        _ => $"#{index}",
    };
}
