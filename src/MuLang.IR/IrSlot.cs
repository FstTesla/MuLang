using MuLang.Core.Types;
using System.Diagnostics.CodeAnalysis;

namespace MuLang.IR;

/// <summary>Describes a value slot in a MuLang IR function.</summary>
public sealed record IrSlot
{
    /// <summary>Initializes a new instance of the <see cref="IrSlot" /> class.</summary>
    /// <param name="id">The slot identifier within the function.</param>
    /// <param name="kind">The slot kind.</param>
    /// <param name="type">The static slot type.</param>
    /// <param name="mutability">The slot mutability.</param>
    /// <param name="lifetimeRegion">The owning lifetime-region identifier.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="type" /> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="kind" /> or <paramref name="mutability" /> is not defined, or when an identifier is negative.</exception>
    public IrSlot(
        int id,
        IrSlotKind kind,
        TypeSymbol type,
        IrSlotMutability mutability,
        int lifetimeRegion
    )
    {
        if (id < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(id));
        }

        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        if (type is null)
        {
            throw new ArgumentNullException(nameof(type));
        }

        if (!Enum.IsDefined(mutability))
        {
            throw new ArgumentOutOfRangeException(nameof(mutability));
        }

        if (lifetimeRegion < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetimeRegion));
        }

        Id = id;
        Kind = kind;
        Type = type;
        Mutability = mutability;
        LifetimeRegion = lifetimeRegion;
    }

    /// <summary>Gets the slot identifier within the function.</summary>
    public int Id { get; init; }

    /// <summary>Gets the slot kind.</summary>
    public IrSlotKind Kind { get; init; }

    /// <summary>Gets the static slot type.</summary>
    public TypeSymbol Type { get; init; }

    /// <summary>Gets the slot mutability.</summary>
    public IrSlotMutability Mutability { get; init; }

    /// <summary>Gets the owning lifetime-region identifier.</summary>
    public int LifetimeRegion { get; init; }

    /// <summary>Deconstructs the slot without the unused compatibility name.</summary>
    /// <param name="Id">The slot identifier within the function.</param>
    /// <param name="Kind">The slot kind.</param>
    /// <param name="Type">The static slot type.</param>
    /// <param name="Mutability">The slot mutability.</param>
    /// <param name="LifetimeRegion">The owning lifetime-region identifier.</param>
    [SuppressMessage("ReSharper", "ParameterHidesMember")]
    public void Deconstruct(
        // ReSharper disable InconsistentNaming
        out int Id,
        out IrSlotKind Kind,
        out TypeSymbol Type,
        out IrSlotMutability Mutability,
        out int LifetimeRegion
        // ReSharper restore InconsistentNaming
    )
    {
        Id = this.Id;
        Kind = this.Kind;
        Type = this.Type;
        Mutability = this.Mutability;
        LifetimeRegion = this.LifetimeRegion;
    }
}
