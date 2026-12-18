using MuLang.Core.Text;
using static MuLang.IR.Serialization.MuIrLexer;

namespace MuLang.IR.Serialization;

internal sealed class MuIrV3Parser : MuIrParser
{
    public MuIrV3Parser(MuIrTokenReader reader)
        : base(reader) { }

    protected override IrInstruction ReadFormatInstruction(
        string opcode,
        TextSpan span,
        IReadOnlyList<IrSlot> slots,
        int blockId,
        int index
    )
    {
        return opcode switch
        {
            "store-global" => new IrInstruction.StoreGlobal(
                span,
                Reader.ReadString(),
                ReadSlot()
            ),
            "has-item" => new IrInstruction.HasItem(
                span,
                ReadDestination(),
                ReadSlot(),
                ReadItemKey()
            ),
            "length" => new IrInstruction.Length(
                span,
                ReadDestination(),
                ReadSlot()
            ),
            "get-item" => new IrInstruction.GetItem(
                span,
                ReadDestination(),
                ReadSlot(),
                ReadItemKey()
            ),
            "set-item" => new IrInstruction.SetItem(
                span,
                ReadSlot(),
                ReadItemKey(),
                ReadSlot()
            ),
            "remove-item" => new IrInstruction.RemoveItem(
                span,
                ReadSlot(),
                ReadItemKey()
            ),
            _ => InvalidInstruction(opcode),
        };
    }

    private IrItemKey ReadItemKey()
    {
        return Reader.Current.Kind == TokenKind.String
            ? new IrItemKey.Named(Reader.ReadString())
            : new IrItemKey.Computed(ReadSlot());
    }
}
