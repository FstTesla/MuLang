using MuLang.Core.Text;
using MuLang.Core.Types;

namespace MuLang.IR.Serialization.Legacy;

internal abstract class MuIrLegacyInstructionParser : MuIrParser
{
    private readonly List<MuIrLegacyOptionalAccessRewriter.Request> optionalReads = [ ];

    protected MuIrLegacyInstructionParser(MuIrTokenReader reader)
        : base(reader) { }

    protected override IrSlotMutability ReadSlotMutability(IrSlotKind kind)
    {
        IrSlotMutability mutability = base.ReadSlotMutability(kind);

        if (kind == IrSlotKind.Parameter && mutability == IrSlotMutability.Mutable)
        {
            Reader.Fail(
                MuIrDiagnosticCodes.InvalidInstruction,
                "Mutable parameter slots require MuIR 3 or later."
            );
        }

        return mutability;
    }

    protected override IrFunction CompleteFunction(IrFunction function)
    {
        IrFunction migrated = MuIrLegacyOptionalAccessRewriter.Rewrite(
            function,
            optionalReads,
            Reader.Options,
            Reader.Fail
        );
        optionalReads.Clear();

        return migrated;
    }

    protected override IrInstruction ReadUnary(TextSpan span, int destination)
    {
        if (Reader.Is("identity"))
        {
            Reader.Advance();
            return new IrInstruction.Copy(span, destination, ReadSlot());
        }

        return base.ReadUnary(span, destination);
    }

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
            "has-property" => new IrInstruction.HasItem(
                span,
                ReadDestination(),
                ReadSlot(),
                new IrItemKey.Computed(ReadSlot())
            ),
            "get-property" => ReadAccess(indexed: false),
            "set-property" => new IrInstruction.SetItem(
                span,
                ReadSlot(),
                new IrItemKey.Named(Reader.ReadString()),
                ReadSlot()
            ),
            "remove-property" => new IrInstruction.RemoveItem(
                span,
                ReadSlot(),
                new IrItemKey.Named(Reader.ReadString())
            ),
            "get-element" => ReadAccess(indexed: true),
            "set-element" => ReadElementWrite(span, slots),
            "remove-element-property" =>
                new IrInstruction.RemoveItem(
                    span,
                    ReadSlot(),
                    new IrItemKey.Computed(ReadSlot())
                ),
            _ => InvalidInstruction(opcode),
        };

        IrInstruction ReadAccess(bool indexed)
        {
            int destination = ReadDestination();
            int target = ReadSlot();
            IrItemKey? key;
            bool optional;

            if (indexed)
            {
                key = new IrItemKey.Computed(ReadSlot());
                ReadObjectAccess(slots, target);
                optional = ReadBoolean();
            }
            else
            {
                string name = Reader.ReadString();
                optional = ReadBoolean();
                bool isArrayLength = ReadBoolean();
                key = isArrayLength ? null : new IrItemKey.Named(name);
            }

            if (optional)
            {
                optionalReads.Add(
                    new MuIrLegacyOptionalAccessRewriter.Request(
                        blockId,
                        index,
                        span,
                        destination,
                        target,
                        key
                    )
                );
            }

            return key is null
                ? new IrInstruction.Length(span, destination, target)
                : new IrInstruction.GetItem(span, destination, target, key);
        }
    }

    private void ReadObjectAccess(IReadOnlyList<IrSlot> slots, int target)
    {
        if ((uint)target >= (uint)slots.Count || slots[target].Id != target)
        {
            Reader.Fail(MuIrDiagnosticCodes.UndefinedReference, $"Undefined target slot '%{target}'.");
        }

        TypeSymbol type = slots[target].Type;
        TypeSymbol underlying = type is NullableTypeSymbol nullable ? nullable.UnderlyingType : type;
        bool matches = underlying.Kind switch
        {
            TypeKind.Array => Reader.Is("false"),
            TypeKind.Object or TypeKind.StructuredObject or TypeKind.ErrorValue => Reader.Is("true"),
            _ => false,
        };

        if (!matches)
        {
            Reader.Fail(
                MuIrDiagnosticCodes.InvalidInstruction,
                $"The isObjectAccess flag is incompatible with target slot '%{target}' of type '{type.DisplayName}'."
            );
        }

        Reader.Advance();
    }

    private IrInstruction ReadElementWrite(TextSpan span, IReadOnlyList<IrSlot> slots)
    {
        int target = ReadSlot();
        IrItemKey key = new IrItemKey.Computed(ReadSlot());
        int value = ReadSlot();
        ReadObjectAccess(slots, target);

        return new IrInstruction.SetItem(span, target, key, value);
    }
}
