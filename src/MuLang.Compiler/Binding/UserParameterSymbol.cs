using MuLang.Core.Text;
using MuLang.Core.Types;

namespace MuLang.Compiler.Binding;

internal sealed class UserParameterSymbol : BoundVariableSymbol
{
    public UserParameterSymbol(
        string name,
        TypeSymbol type,
        int slot,
        TextSpan declarationSpan,
        bool isMutable
    )
        : base(name, type, slot)
    {
        DeclarationSpan = declarationSpan;
        IsMutable = isMutable;
    }

    public TextSpan DeclarationSpan { get; }

    public bool IsMutable { get; }
}
