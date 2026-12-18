using MuLang.Compiler;
using MuLang.Compiler.Binding;
using MuLang.Core.Types;
using MuLang.IR;

namespace MuLang.LanguageServer;

internal sealed class MuIrTypeDisplay
{
    private readonly IrAttributeCollection attributes;
    private readonly IReadOnlyDictionary<TypeSymbol, int> typeIds;
    private readonly ISet<TypeSymbol> recursiveTypes;

    public MuIrTypeDisplay(IReadOnlyList<TypeSymbol> types, IrAttributeCollection attributes)
    {
        this.attributes = attributes;
        Dictionary<TypeSymbol, int> ids = new (ReferenceEqualityComparer.Instance);

        for (int index = 0; index < types.Count; index++)
        {
            _ = ids.TryAdd(types[index], index);
        }

        typeIds = ids;
        recursiveTypes = FindRecursiveTypes(types);
    }

    public IReadOnlyList<SemanticHoverPart> Format(TypeSymbol type, bool declaration = false)
    {
        IList<SemanticHoverPart> parts = new List<SemanticHoverPart>();

        if (declaration && type is ObjectTypeSymbol value)
        {
            string? name = SourceName(value);

            if (name is not null || recursiveTypes.Contains(value))
            {
                parts.Add(new SemanticHoverPart(SemanticHoverPartKind.Type, name ?? $"t{typeIds[value]}"));
                parts.Add(new SemanticHoverPart(SemanticHoverPartKind.Text, " "));
                parts.Add(new SemanticHoverPart(SemanticHoverPartKind.Operator, "="));
                parts.Add(new SemanticHoverPart(SemanticHoverPartKind.Text, " "));
            }
        }

        foreach (SemanticHoverPart part in SymbolDisplay.Type(type, ReferenceName, declaration))
        {
            parts.Add(part);
        }

        return [ .. parts ];
    }

    private string? SourceName(ObjectTypeSymbol type) =>
        attributes.TryGetType(type, out IrTypeAttributes? names) && names.SourceNames.Count > 0
            ? string.Join("\u00B7", names.SourceNames)
            : null;

    private string? ReferenceName(ObjectTypeSymbol type) =>
        SourceName(type) ?? (recursiveTypes.Contains(type) ? $"\u00ABt{typeIds[type]}\u00BB" : null);

    private static ISet<TypeSymbol> FindRecursiveTypes(IReadOnlyList<TypeSymbol> types)
    {
        IDictionary<TypeSymbol, int> indices = new Dictionary<TypeSymbol, int>(ReferenceEqualityComparer.Instance);
        IDictionary<TypeSymbol, int> lowLinks = new Dictionary<TypeSymbol, int>(ReferenceEqualityComparer.Instance);
        ISet<TypeSymbol> onStack = new HashSet<TypeSymbol>(ReferenceEqualityComparer.Instance);
        Stack<TypeSymbol> stack = new ();
        ISet<TypeSymbol> recursive = new HashSet<TypeSymbol>(ReferenceEqualityComparer.Instance);
        int nextIndex = 0;

        foreach (TypeSymbol type in types)
        {
            if (!indices.ContainsKey(type))
            {
                Visit(type);
            }
        }

        return recursive;

        void Visit(TypeSymbol type)
        {
            int index = nextIndex++;
            indices.Add(type, index);
            lowLinks.Add(type, index);
            stack.Push(type);
            onStack.Add(type);

            foreach (TypeSymbol target in Children(type))
            {
                if (!indices.TryGetValue(target, out int targetIndex))
                {
                    Visit(target);
                    lowLinks[type] = Math.Min(lowLinks[type], lowLinks[target]);
                }
                else if (onStack.Contains(target))
                {
                    lowLinks[type] = Math.Min(lowLinks[type], targetIndex);
                }
            }

            if (lowLinks[type] != indices[type])
                return;

            IList<TypeSymbol> component = new List<TypeSymbol>();
            TypeSymbol member;

            do
            {
                member = stack.Pop();
                onStack.Remove(member);
                component.Add(member);
            }
            while (!ReferenceEquals(member, type));

            if (component.Count > 1 || Children(type).Any(target => ReferenceEquals(target, type)))
            {
                recursive.UnionWith(component);
            }
        }
    }

    private static IEnumerable<TypeSymbol> Children(TypeSymbol type) => type switch
    {
        ArrayTypeSymbol array => [ array.ElementType ],
        NullableTypeSymbol nullable => [ nullable.UnderlyingType ],
        ObjectTypeSymbol value => value.Properties.Select(static property => property.Type),
        _ => [ ],
    };
}
