using MuLang.Core.Types;

namespace MuLang.IR;

internal static class IrItemSemantics
{
    public static TypeSymbol? GetPropertyReadType(TypeSymbol targetType, string name)
    {
        if (
            targetType.Kind == TypeKind.ErrorValue &&
            TryGetErrorProperty(name, out TypeSymbol errorPropertyType, out _)
        )
        {
            return errorPropertyType;
        }

        if (targetType is ObjectTypeSymbol objectType)
        {
            if (objectType.TryGetProperty(name, out ObjectPropertySymbol? symbol))
            {
                return symbol.Type;
            }

            return objectType.IsOpen
                ? TypeSymbols.Nullable(TypeSymbols.Unknown)
                : null;
        }

        return targetType.Kind == TypeKind.Object
            ? TypeSymbols.Nullable(TypeSymbols.Unknown)
            : null;
    }

    public static bool MayBeMissing(TypeSymbol targetType, IrItemKey key)
    {
        if (targetType is ArrayTypeSymbol)
        {
            return false;
        }

        if (key is not IrItemKey.Named { Name: string name })
        {
            return true;
        }

        if (
            targetType.Kind == TypeKind.ErrorValue &&
            TryGetErrorProperty(name, out _, out bool isOptional)
        )
        {
            return isOptional;
        }

        if (targetType is ObjectTypeSymbol objectType)
        {
            return objectType.TryGetProperty(name, out ObjectPropertySymbol? symbol)
                ? symbol.IsOptional
                : objectType.IsOpen;
        }

        return targetType.Kind == TypeKind.Object;
    }

    private static bool TryGetErrorProperty(
        string name,
        out TypeSymbol type,
        out bool isOptional
    )
    {
        (type, isOptional) = name switch
        {
            "code" or "category" or "message" => (TypeSymbols.String, false),
            "cause" => (TypeSymbols.ErrorValue, true),
            "data" => (TypeSymbols.Nullable(TypeSymbols.Unknown), true),
            "spanStart" or "spanLength" => (TypeSymbols.Int, false),
            _ => (TypeSymbols.ErrorRecovery, false),
        };

        return type != TypeSymbols.ErrorRecovery;
    }
}
