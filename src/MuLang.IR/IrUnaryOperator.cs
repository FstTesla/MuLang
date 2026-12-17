namespace MuLang.IR;

/// <summary>Identifies a unary IR operation.</summary>
public enum IrUnaryOperator
{
    /// <summary>Negates a numeric operand.</summary>
    Negate = 1,

    /// <summary>Applies logical negation.</summary>
    LogicalNot = 2,

    /// <summary>Applies bitwise negation.</summary>
    BitwiseNot = 3,
}
