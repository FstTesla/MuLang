using MuLang.Core.Text;
using MuLang.Core.Types;

namespace MuLang.Compiler.Binding;

internal sealed class LocalSymbol : BoundVariableSymbol
{
    public LocalSymbol(
        string name,
        TypeSymbol type,
        int slot,
        bool isReadOnly,
        int declarationLoopDepth,
        TextSpan? declarationSpan,
        bool isReadOnlyByDefault
    )
        : base(name, type, slot)
    {
        IsReadOnly = isReadOnly;
        DeclarationLoopDepth = declarationLoopDepth;
        DeclarationSpan = declarationSpan;
        IsReadOnlyByDefault = isReadOnlyByDefault;
    }

    public bool IsReadOnly { get; }

    public bool IsReadOnlyByDefault { get; }

    public int DeclarationLoopDepth { get; }

    public TextSpan? DeclarationSpan { get; }
}
