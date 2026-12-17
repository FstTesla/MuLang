using MuLang.Core.Text;
using MuLang.Core.Types;

namespace MuLang.IR.Serialization;

internal static class MuIrLegacyOptionalAccessRewriter
{
    public static IrFunction Rewrite(
        IrFunction function,
        IReadOnlyList<Request> requests,
        MuIrReaderOptions options,
        Action<string, string> fail
    )
    {
        if (
            requests.Count == 0 ||
            function.Blocks.Where(static (block, index) => block.Id != index).Any() ||
            function.Slots.Where(static (slot, index) => slot.Id != index).Any()
        )
        {
            return function;
        }

        List<IrSlot> slots = [ .. function.Slots ];
        List<IrBasicBlock?> blocks = [ .. function.Blocks ];
        IDictionary<int, List<int>> addedBlocks = new Dictionary<int, List<int>>();

        foreach (IGrouping<int, Request> blockRequests in requests.GroupBy(static request => request.BlockId))
        {
            if ((uint)blockRequests.Key >= (uint)function.Blocks.Count)
            {
                continue;
            }

            IrBasicBlock original = function.Blocks[blockRequests.Key];
            List<int> added = [ ];
            addedBlocks.Add(original.Id, added);
            RewriteBlock(original, blockRequests.ToDictionary(static request => request.InstructionIndex), added);
        }

        return function with
        {
            Slots = slots,
            Blocks = [ .. blocks.Select(static block => block!) ],
            ExceptionRegions = [ .. function.ExceptionRegions.Select(region => RewriteRegion(region, addedBlocks)) ],
        };

        void RewriteBlock(
            IrBasicBlock original,
            IReadOnlyDictionary<int, Request> blockRequests,
            List<int> added
        )
        {
            int currentBlock = original.Id;
            List<IrInstruction> currentInstructions = [ ];
            int index = 0;

            foreach (IrInstruction instruction in original.Instructions)
            {
                if (blockRequests.TryGetValue(index, out Request? request))
                {
                    (currentBlock, currentInstructions) = Expand(
                        request,
                        currentBlock,
                        currentInstructions,
                        original.LifetimeRegion,
                        added
                    );
                }
                else
                {
                    currentInstructions.Add(instruction);
                }

                index++;
            }

            blocks[currentBlock] = new IrBasicBlock(
                currentBlock,
                currentInstructions,
                original.Terminator,
                original.LifetimeRegion
            );
        }

        (int Block, List<IrInstruction> Instructions) Expand(
            Request request,
            int headBlock,
            List<IrInstruction> headInstructions,
            int lifetimeRegion,
            List<int> added
        )
        {
            TextSpan span = request.Span;
            IrSlot? destination = GetSlot(request.Destination);
            IrSlot? target = GetSlot(request.Target);
            TypeSymbol? targetType = target is null
                ? null
                : GetNonNullable(target.Type);
            bool checksNull = target?.Type is NullableTypeSymbol;
            bool checksPresence =
                request.Key is not null &&
                targetType is not null &&
                IrItemSemantics.MayBeMissing(targetType, request.Key);
            TypeSymbol? itemType = targetType is null
                ? null
                : GetItemType(targetType, request.Key);

            if (!checksNull && !checksPresence)
            {
                headInstructions.Add(CreateRead(request.Destination));
                return (headBlock, headInstructions);
            }

            int? presenceBlock = checksNull && checksPresence
                ? CreateBlock(added)
                : null;
            int nullBlock = CreateBlock(added);
            int valueBlock = CreateBlock(added);
            int mergeBlock = CreateBlock(added);
            int result = destination is { Mutability: IrSlotMutability.ReadOnly }
                ? CreateSlot(destination.Type, lifetimeRegion)
                : request.Destination;
            IrTerminator headTerminator;

            if (checksNull)
            {
                int isNull = CreateSlot(TypeSymbols.Bool, lifetimeRegion);
                headInstructions.Add(new IrInstruction.IsNull(span, isNull, request.Target));
                headTerminator = new IrTerminator.Branch(span, isNull, nullBlock, presenceBlock ?? valueBlock);
            }
            else if (checksPresence)
            {
                headTerminator = EmitPresenceCheck(headInstructions);
            }
            else
            {
                headTerminator = new IrTerminator.Jump(span, valueBlock);
            }

            blocks[headBlock] = new IrBasicBlock(headBlock, headInstructions, headTerminator, lifetimeRegion);

            if (presenceBlock is { } presence)
            {
                List<IrInstruction> presenceInstructions = [ ];
                IrTerminator presenceTerminator = EmitPresenceCheck(presenceInstructions);
                blocks[presence] = new IrBasicBlock(presence, presenceInstructions, presenceTerminator, lifetimeRegion);
            }

            blocks[nullBlock] = new IrBasicBlock(
                nullBlock,
                [
                    new IrInstruction.Constant(
                        span,
                        result,
                        destination?.Type ?? TypeSymbols.ErrorRecovery,
                        null
                    ),
                ],
                new IrTerminator.Jump(span, mergeBlock),
                lifetimeRegion
            );

            List<IrInstruction> valueInstructions = [ ];

            if (
                destination is not null &&
                itemType is not null &&
                !TypeRelations.AreEquivalent(destination.Type, itemType)
            )
            {
                int value = CreateSlot(itemType, lifetimeRegion);
                valueInstructions.Add(CreateRead(value));
                valueInstructions.Add(
                    new IrInstruction.Convert(
                        span,
                        result,
                        value,
                        destination.Type,
                        IrConversionKind.ValueConversion
                    )
                );
            }
            else
            {
                valueInstructions.Add(CreateRead(result));
            }

            blocks[valueBlock] = new IrBasicBlock(
                valueBlock,
                valueInstructions,
                new IrTerminator.Jump(span, mergeBlock),
                lifetimeRegion
            );

            List<IrInstruction> mergeInstructions = result != request.Destination
                ? [ new IrInstruction.Copy(span, request.Destination, result) ]
                : [ ];

            return (mergeBlock, mergeInstructions);

            IrTerminator EmitPresenceCheck(List<IrInstruction> instructions)
            {
                int isPresent = CreateSlot(TypeSymbols.Bool, lifetimeRegion);
                instructions.Add(new IrInstruction.HasItem(span, isPresent, request.Target, request.Key!));
                return new IrTerminator.Branch(span, isPresent, valueBlock, nullBlock);
            }

            IrInstruction CreateRead(int readDestination) => request.Key is null
                ? new IrInstruction.Length(span, readDestination, request.Target)
                : new IrInstruction.GetItem(span, readDestination, request.Target, request.Key);
        }

        TypeSymbol? GetItemType(TypeSymbol targetType, IrItemKey? key) => key switch
        {
            null => TypeSymbols.Int,
            IrItemKey.Named named => IrItemSemantics.GetPropertyReadType(targetType, named.Name),
            _ when targetType is ArrayTypeSymbol arrayType => arrayType.ElementType,
            _ => null,
        };

        IrSlot? GetSlot(int id) => (uint)id < (uint)slots.Count
            ? slots[id]
            : null;

        int CreateSlot(TypeSymbol type, int lifetimeRegion)
        {
            CheckCapacity(slots.Count, options.MaximumSlotsPerFunction, "slot");
            int id = slots.Count;
            slots.Add(
                new IrSlot(
                    id,
                    IrSlotKind.Temporary,
                    type,
                    IrSlotMutability.Mutable,
                    lifetimeRegion
                )
            );
            return id;
        }

        int CreateBlock(List<int> added)
        {
            CheckCapacity(blocks.Count, options.MaximumBlocksPerFunction, "block");
            int id = blocks.Count;
            blocks.Add(null);
            added.Add(id);
            return id;
        }

        void CheckCapacity(int count, int maximum, string kind)
        {
            if (count >= maximum)
            {
                fail(
                    MuIrDiagnosticCodes.LimitExceeded,
                    $"Expanding optional access would exceed the {kind} limit of {maximum} in function '{function.Id}'."
                );
            }
        }
    }

    private static IrExceptionRegion RewriteRegion(
        IrExceptionRegion region,
        IDictionary<int, List<int>> addedBlocks
    )
    {
        return region with
        {
            Protected = region.Protected with
            {
                Blocks = Extend(region.Protected.Blocks),
            },
            Handler = region.Handler is null
                ? null
                : region.Handler with
                {
                    Blocks = Extend(region.Handler.Blocks),
                },
            Cleanup = region.Cleanup is null
                ? null
                : region.Cleanup with
                {
                    Blocks = Extend(region.Cleanup.Blocks),
                },
        };

        IReadOnlyCollection<int> Extend(IReadOnlyCollection<int> blocks) =>
        [
            .. blocks,
            .. blocks.SelectMany(
                block => addedBlocks.TryGetValue(block, out List<int>? added)
                    ? added
                    : [ ]
            ),
        ];
    }

    private static TypeSymbol GetNonNullable(TypeSymbol type)
    {
        return type is NullableTypeSymbol nullable
            ? nullable.UnderlyingType
            : type;
    }

    public sealed record Request(
        int BlockId,
        int InstructionIndex,
        TextSpan Span,
        int Destination,
        int Target,
        IrItemKey? Key
    );
}
