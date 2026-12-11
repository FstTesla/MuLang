namespace MuLang.Core;

/// <summary>Represents the implicit mutability of local bindings in MuLang 1.3 and later.</summary>
public enum DefaultLocalsMutability
{
    /// <summary>Local bindings are mutable.</summary>
    Mutable = 0,

    /// <summary>Local bindings are read-only.</summary>
    ReadOnly = 1,
}
