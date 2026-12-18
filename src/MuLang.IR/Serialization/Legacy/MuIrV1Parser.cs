using MuLang.Core.Types;

namespace MuLang.IR.Serialization.Legacy;

internal sealed class MuIrV1Parser : MuIrLegacyInstructionParser
{
    public MuIrV1Parser(MuIrTokenReader reader)
        : base(reader) { }

    protected override bool ReadPropertyMutability() => false;

    protected override TypeSymbol ResolveIntrinsicType(string name) =>
        name is "primitive" or "error" ? InvalidIntrinsic(name) : base.ResolveIntrinsicType(name);

    protected override (
        IReadOnlyList<IrLifetimeRegion> Lifetime,
        IReadOnlyList<IrExceptionRegion> Exception
        ) ReadRegions(int entryBlock)
    {
        Reader.Expect("{");
        return ([ new IrLifetimeRegion(0, null, entryBlock) ], [ ]);
    }

    protected override int ReadBlockRegion() => 0;

    protected override int ReadSlotRegion(string functionId, int slotId)
    {
        if (Reader.Is("none"))
        {
            Reader.Advance();
        }
        else
        {
            AddSlotSourceName(functionId, slotId, Reader.ReadString());
        }

        return 0;
    }

    protected override void ParseAttributes(IrFunction entry, IReadOnlyList<IrFunction> users) { }
}
