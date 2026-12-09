using MuLang.Core.Types;

namespace MuLang.IR.Tests;

public sealed class IrRecordCompatibilityTests
{
    [Test]
    public void PrimaryDeconstructorsExposeCompleteState()
    {
        IrSlot slot = new (
            0,
            IrSlotKind.Local,
            TypeSymbols.Int,
            IrSlotMutability.ReadOnly,
            1
        );
        IrBasicBlock block = new (
            2,
            [ ],
            new IrTerminator.Return(default, null),
            1
        );
        IReadOnlyList<IrLifetimeRegion> lifetimeRegions =
        [
            new (0, null, 0),
            new (1, 0, 2),
        ];
        IReadOnlyList<IrExceptionRegion> exceptionRegions = [ ];
        IrFunction function = new (
            "$entry",
            TypeSymbols.Void,
            0,
            [ slot ],
            [ block ],
            lifetimeRegions,
            exceptionRegions
        );

        (
            int slotId,
            IrSlotKind slotKind,
            TypeSymbol slotType,
            IrSlotMutability slotMutability,
            int slotLifetimeRegion
        ) = slot;
        (
            int blockId,
            IReadOnlyCollection<IrInstruction> instructions,
            IrTerminator terminator,
            int blockLifetimeRegion
        ) = block;
        (
            string functionId,
            TypeSymbol returnType,
            int entryBlock,
            IReadOnlyList<IrSlot> slots,
            IReadOnlyList<IrBasicBlock> blocks,
            IReadOnlyList<IrLifetimeRegion> deconstructedLifetimeRegions,
            IReadOnlyList<IrExceptionRegion> deconstructedExceptionRegions
        ) = function;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(slotId, Is.Zero);
            Assert.That(slotKind, Is.EqualTo(IrSlotKind.Local));
            Assert.That(slotType, Is.SameAs(TypeSymbols.Int));
            Assert.That(slotMutability, Is.EqualTo(IrSlotMutability.ReadOnly));
            Assert.That(slotLifetimeRegion, Is.EqualTo(1));
            Assert.That(blockId, Is.EqualTo(2));
            Assert.That(instructions, Is.Empty);
            Assert.That(terminator, Is.TypeOf<IrTerminator.Return>());
            Assert.That(blockLifetimeRegion, Is.EqualTo(1));
            Assert.That(functionId, Is.EqualTo("$entry"));
            Assert.That(returnType, Is.SameAs(TypeSymbols.Void));
            Assert.That(entryBlock, Is.Zero);
            Assert.That(slots, Is.EqualTo([ slot ]));
            Assert.That(blocks, Is.EqualTo([ block ]));
            Assert.That(deconstructedLifetimeRegions, Is.SameAs(lifetimeRegions));
            Assert.That(deconstructedExceptionRegions, Is.SameAs(exceptionRegions));
        }
    }
}
