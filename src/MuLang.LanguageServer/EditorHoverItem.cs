using System.Text;

namespace MuLang.LanguageServer;

internal sealed record EditorHoverItem(string Category, IReadOnlyList<EditorHoverPart> Parts)
{
    public IReadOnlyList<EditorHoverPart> Description { get; init; } = [ ];
    public IReadOnlyList<EditorHoverArgument> Arguments { get; init; } = [ ];
    public string Content => string.Concat(Parts.Select(static part => part.Text));

    public string PlainText
    {
        get
        {
            StringBuilder result = new (Content);

            if (Description.Count > 0)
            {
                result.Append("\n\n");
                result.Append(string.Concat(Description.Select(static part => part.Text)));
            }

            if (Arguments.Count > 0)
            {
                result.Append("\n\nArguments");

                for (int index = 0; index < Arguments.Count; index++)
                {
                    EditorHoverArgument argument = Arguments[index];
                    result.Append($"\n- {argument.FormatIndex(index + 1)} - {argument.Name}: {argument.Type} - ");
                    result.Append(string.Concat(argument.Description.Select(static part => part.Text)));
                }
            }

            return result.ToString();
        }
    }
}
