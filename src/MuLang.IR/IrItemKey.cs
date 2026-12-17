namespace MuLang.IR;

/// <summary>Represents the key of an item access on an array or object.</summary>
public abstract record IrItemKey
{
    private IrItemKey()
    {
    }

    /// <summary>Represents a statically named object property.</summary>
    /// <param name="Name">The property name.</param>
    public sealed record Named(string Name) : IrItemKey;

    /// <summary>Represents an array index or object property name computed in a slot.</summary>
    /// <param name="Slot">The slot containing the array index or property name.</param>
    public sealed record Computed(int Slot) : IrItemKey;
}
