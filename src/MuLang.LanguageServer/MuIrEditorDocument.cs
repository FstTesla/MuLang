using MuLang.Compiler;
using MuLang.Core.Text;
using MuLang.Core.Types;
using MuLang.IR;
using MuLang.IR.Serialization;
using System.Globalization;

namespace MuLang.LanguageServer;

internal sealed class MuIrEditorDocument : EditorDocument
{
    private readonly IReadOnlyList<EditorHover> documentationHovers = [ ];

    public MuIrEditorDocument(string text, SourceText source)
    {
        Analysis = MuIrReader.Analyze(text);

        if (Analysis.Document is not { } document || Analysis.ReadResult.Program is not { } program)
        {
            Occurrences = [ ];
            Symbols = [ ];
            FoldingRanges = [ ];
            return;
        }

        IReadOnlyDictionary<(MuIrSymbolKind Kind, string Id, string? Function), MuIrOccurrence> declarations =
            document.Occurrences
                .Where(static occurrence => occurrence.Role == MuIrOccurrenceRole.Declaration)
                .GroupBy(static occurrence => (occurrence.Kind, occurrence.Id, occurrence.FunctionId))
                .Where(static group => group.Count() == 1)
                .ToDictionary(static group => group.Key, static group => group.Single());
        IReadOnlyList<IrFunction> functions = [ program.EntryFunction, .. program.UserFunctions ];
        MuIrTypeDisplay typeDisplay = new (document.Types, program.Attributes);
        IList<EditorOccurrence> occurrences = new List<EditorOccurrence>();

        foreach (MuIrOccurrence occurrence in document.Occurrences)
        {
            if (!declarations.TryGetValue((occurrence.Kind, occurrence.Id, occurrence.FunctionId), out MuIrOccurrence? declaration))
            {
                continue;
            }

            IrFunction? function = functions.FirstOrDefault(
                function => function.Id == (occurrence.Kind == MuIrSymbolKind.Function ? occurrence.Id : occurrence.FunctionId)
            );
            IrSlot? slot = occurrence.Kind == MuIrSymbolKind.Slot
                ? function?.Slots.FirstOrDefault(slot => slot.Id == ParseId(occurrence.Id))
                : null;
            int kind = occurrence.Kind switch
            {
                MuIrSymbolKind.Type => 0,
                MuIrSymbolKind.Function => 1,
                MuIrSymbolKind.Slot when slot?.Kind == IrSlotKind.Parameter => 2,
                MuIrSymbolKind.Slot => 3,
                _ => 5,
            };
            SemanticClassificationModifiers declarationModifier = occurrence.Role == MuIrOccurrenceRole.Declaration
                ? SemanticClassificationModifiers.Declaration
                : SemanticClassificationModifiers.None;
            SemanticClassificationModifiers readOnlyModifier = slot?.Mutability == IrSlotMutability.ReadOnly
                ? SemanticClassificationModifiers.ReadOnly
                : SemanticClassificationModifiers.None;

            occurrences.Add(
                new EditorOccurrence(
                    (this, occurrence.Kind, occurrence.Id, occurrence.FunctionId),
                    kind,
                    occurrence.Role switch
                    {
                        MuIrOccurrenceRole.Declaration => SemanticOccurrenceRole.Declaration,
                        MuIrOccurrenceRole.Read => SemanticOccurrenceRole.Read,
                        MuIrOccurrenceRole.Write => SemanticOccurrenceRole.Write,
                        _ => SemanticOccurrenceRole.Reference,
                    },
                    declarationModifier | readOnlyModifier,
                    ConvertRange(source, occurrence.SelectionRange),
                    [ CreateHover(occurrence, document, program, function, slot, typeDisplay) ],
                    ConvertRange(source, declaration.SelectionRange),
                    true
                )
            );
        }

        documentationHovers =
        [
            .. CreateCommandHovers(document, source),
            .. CreateAttributeHovers(document, source),
        ];
        Occurrences = [ .. occurrences.OrderBy(static occurrence => occurrence.Span.Start) ];
        Symbols =
        [
            .. declarations.Values
                .Where(static declaration => declaration.Kind is MuIrSymbolKind.Type or MuIrSymbolKind.Function)
                .OrderBy(static declaration => declaration.SelectionRange.Offset)
                .Select(declaration => CreateSymbol(declaration, declarations.Values, source)),
        ];
        FoldingRanges =
        [
            .. document.StructuralRanges.Select(range => ConvertRange(source, range))
                .Where(range => source.GetPosition(range.Start).Line < source.GetPosition(range.End).Line)
                .Distinct()
                .OrderBy(static range => range.Start),
        ];
    }

    public MuIrAnalysisResult Analysis { get; }
    public override string LanguageId => "muir";
    public override IReadOnlyList<EditorOccurrence> Occurrences { get; }
    public override IReadOnlyList<EditorDocumentSymbol> Symbols { get; }
    public override IReadOnlyList<TextSpan> FoldingRanges { get; }

    public override EditorHover? GetHover(int offset) =>
        base.GetHover(offset) ??
        documentationHovers.FirstOrDefault(hover => hover.Span.Contains(offset));

    public static bool IsMuIr(string uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out Uri? documentUri) &&
        documentUri.AbsolutePath.EndsWith(".muir", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<EditorHover> CreateCommandHovers(MuIrDocument document, SourceText source)
    {
        IList<EditorHover> hovers = new List<EditorHover>();
        IReadOnlyList<MuIrToken> tokens = document.Tokens;
        int index = 0;

        foreach (MuIrOccurrence block in document.Occurrences
            .Where(static occurrence => occurrence is { Kind: MuIrSymbolKind.Block, Role: MuIrOccurrenceRole.Declaration })
            .OrderBy(static occurrence => occurrence.Range.Offset))
        {
            while (index < tokens.Count && tokens[index].Range.Offset < block.Range.Offset)
            {
                index++;
            }

            for (; index < tokens.Count && tokens[index].Range.Offset < block.Range.Offset + block.Range.Length; index++)
            {
                MuIrToken prefix = tokens[index];

                if (prefix.IsString || prefix.Value is not ("ins" or "term"))
                {
                    continue;
                }

                MuIrToken command = tokens[++index];
                Add(
                    command,
                    prefix.Value == "ins"
                        ? MuIrCommandQuickInfo.Instruction(command.Value)
                        : MuIrCommandQuickInfo.Terminator(command.Value)
                );

                if (prefix.Value != "ins")
                {
                    continue;
                }

                switch (command.Value)
                {
                    case "unary":
                    {
                        MuIrToken operation = tokens[index + 4];
                        Add(operation, MuIrCommandQuickInfo.UnaryOperator(operation.Value));
                        break;
                    }

                    case "binary":
                    {
                        MuIrToken operation = tokens[index + 4];
                        Add(operation, MuIrCommandQuickInfo.BinaryOperator(operation.Value));
                        break;
                    }

                    case "convert":
                    {
                        MuIrToken operation = tokens[index + 6];
                        Add(operation, MuIrCommandQuickInfo.ConversionKind(operation.Value));
                        break;
                    }
                }
            }
        }

        return [ .. hovers.OrderBy(static hover => hover.Span.Start) ];

        void Add(MuIrToken token, EditorHoverItem item)
        {
            hovers.Add(new EditorHover([ item ], ConvertRange(source, token.Range)));
        }
    }

    private static IReadOnlyList<EditorHover> CreateAttributeHovers(MuIrDocument document, SourceText source)
    {
        IList<EditorHover> hovers = new List<EditorHover>();
        IReadOnlyList<MuIrToken> tokens = document.Tokens;
        int depth = 0;
        bool inAttributes = false;

        for (int index = 0; index < tokens.Count; index++)
        {
            MuIrToken token = tokens[index];

            if (token.IsString)
            {
                continue;
            }

            if (depth == 0 && token.Value == "attributes")
            {
                inAttributes = true;
            }
            else if (token.Value == "{")
            {
                depth++;
            }
            else if (token.Value == "}")
            {
                depth--;

                if (depth == 0)
                {
                    inAttributes = false;
                }
            }
            else if (inAttributes && depth == 1 && token.Value == "attribute")
            {
                index += 2;

                while (tokens[index].IsString || tokens[index].Value != "{")
                {
                    index++;
                }

                depth++;
                MuIrToken name = tokens[index - 1];

                if (MuIrCommandQuickInfo.Attribute(name.Value) is { } item)
                {
                    hovers.Add(new EditorHover([ item ], ConvertRange(source, name.Range)));
                }
            }
        }

        return [ .. hovers ];
    }

    private static int ParseId(string id) => int.Parse(id, CultureInfo.InvariantCulture);

    private static string Identifier(MuIrOccurrence occurrence) => occurrence.Kind switch
    {
        MuIrSymbolKind.Type => $"t{occurrence.Id}",
        MuIrSymbolKind.Function => $"\"{occurrence.Id}\"",
        MuIrSymbolKind.Slot => $"%{occurrence.Id}",
        MuIrSymbolKind.Block => $"bb{occurrence.Id}",
        MuIrSymbolKind.LifetimeRegion => $"lr{occurrence.Id}",
        MuIrSymbolKind.ExceptionRegion => $"er{occurrence.Id}",
        _ => throw new ArgumentOutOfRangeException(nameof(occurrence)),
    };

    private static EditorHoverItem CreateHover(
        MuIrOccurrence occurrence,
        MuIrDocument document,
        IrProgram program,
        IrFunction? function,
        IrSlot? slot,
        MuIrTypeDisplay typeDisplay
    )
    {
        IList<EditorHoverPart> parts = new List<EditorHoverPart>();
        string category = occurrence.Kind switch
        {
            MuIrSymbolKind.Type => "type",
            MuIrSymbolKind.Function => "function",
            MuIrSymbolKind.Slot when slot?.Kind == IrSlotKind.Parameter => "parameter",
            MuIrSymbolKind.Slot when slot?.Kind == IrSlotKind.Local => "local variable",
            MuIrSymbolKind.Slot when slot?.Kind == IrSlotKind.Temporary => "temporary variable",
            MuIrSymbolKind.Slot => "variable",
            MuIrSymbolKind.Block => "block",
            MuIrSymbolKind.LifetimeRegion => "lifetime region",
            MuIrSymbolKind.ExceptionRegion => "exception region",
            _ => throw new ArgumentOutOfRangeException(nameof(occurrence)),
        };
        SemanticHoverPartKind partKind = occurrence.Kind switch
        {
            MuIrSymbolKind.Type => SemanticHoverPartKind.Type,
            MuIrSymbolKind.Function => SemanticHoverPartKind.Function,
            MuIrSymbolKind.Slot when slot?.Kind == IrSlotKind.Parameter => SemanticHoverPartKind.Parameter,
            MuIrSymbolKind.Block or MuIrSymbolKind.LifetimeRegion or MuIrSymbolKind.ExceptionRegion => SemanticHoverPartKind.Label,
            _ => SemanticHoverPartKind.Variable,
        };
        string name = occurrence.Kind switch
        {
            MuIrSymbolKind.Function when program.Attributes.TryGetFunction(occurrence.Id, out IrFunctionAttributes? functionAttributes) =>
                functionAttributes.SourceName ?? functionAttributes.QualifiedSourceName ?? Identifier(occurrence),
            MuIrSymbolKind.Slot when function is not null && slot is not null => SlotName(function, slot),
            _ => Identifier(occurrence),
        };
        if (occurrence.Kind != MuIrSymbolKind.Type)
        {
            parts.Add(new EditorHoverPart(partKind, name));
        }

        switch (occurrence.Kind)
        {
            case MuIrSymbolKind.Type:
            {
                TypeSymbol type = document.Types[ParseId(occurrence.Id)];
                foreach (SemanticHoverPart part in typeDisplay.Format(type, occurrence.Role == MuIrOccurrenceRole.Declaration))
                {
                    parts.Add(new EditorHoverPart(part.Kind, part.Text));
                }

                break;
            }

            case MuIrSymbolKind.Function when function is not null:
            {
                parts.Add(new EditorHoverPart(SemanticHoverPartKind.Punctuation, "("));
                IrSlot[] parameters = [ .. function.Slots.Where(static slot => slot.Kind == IrSlotKind.Parameter) ];

                for (int index = 0; index < parameters.Length; index++)
                {
                    if (index > 0)
                    {
                        parts.Add(new EditorHoverPart(SemanticHoverPartKind.Punctuation, ", "));
                    }

                    IrSlot parameter = parameters[index];
                    parts.Add(new EditorHoverPart(SemanticHoverPartKind.Parameter, SlotName(function, parameter)));
                    AddSlotDetails(function, parameter);
                }

                parts.Add(new EditorHoverPart(SemanticHoverPartKind.Punctuation, ")"));
                AddType(function.ReturnType);

                break;
            }

            case MuIrSymbolKind.Slot when slot is not null && function is not null:
            {
                AddSlotDetails(function, slot);
                break;
            }
        }

        return new EditorHoverItem(category, [ .. parts ]);

        string SlotName(IrFunction owner, IrSlot value)
        {
            return program.Attributes.TryGetSlot(owner.Id, value.Id, out IrSlotAttributes? attributes)
                ? attributes.SourceName ?? $"%{value.Id}"
                : $"%{value.Id}";
        }

        void AddSlotDetails(IrFunction owner, IrSlot value)
        {
            bool isReadOnly = value.Mutability == IrSlotMutability.ReadOnly;
            bool isReadOnlyByDefault =
                value.Kind == IrSlotKind.Parameter ||
                owner.ExceptionRegions.Any(region => region.Handler?.ErrorSlot == value.Id);

            if (isReadOnly != isReadOnlyByDefault)
            {
                parts.Add(new EditorHoverPart(SemanticHoverPartKind.Operator, isReadOnly ? "$" : "%"));
            }

            AddType(value.Type);
        }

        void AddType(TypeSymbol type)
        {
            parts.Add(new EditorHoverPart(SemanticHoverPartKind.Punctuation, ": "));

            foreach (SemanticHoverPart part in typeDisplay.Format(type))
            {
                parts.Add(new EditorHoverPart(part.Kind, part.Text));
            }
        }
    }

    private static EditorDocumentSymbol CreateSymbol(
        MuIrOccurrence declaration,
        IEnumerable<MuIrOccurrence> declarations,
        SourceText source
    ) => new (
        Identifier(declaration),
        declaration.Kind switch
        {
            MuIrSymbolKind.Type => 5,
            MuIrSymbolKind.Function => 12,
            MuIrSymbolKind.Slot => 13,
            _ => 3,
        },
        ConvertRange(source, declaration.Range),
        ConvertRange(source, declaration.SelectionRange),
        declaration.Kind == MuIrSymbolKind.Function
            ?
            [
                .. declarations
                    .Where(child => child.FunctionId == declaration.Id)
                    .OrderBy(static child => child.SelectionRange.Offset)
                    .Select(child => CreateSymbol(child, [ ], source)),
            ]
            : [ ]
    );

    private static TextSpan ConvertRange(SourceText source, MuIrRange range) =>
        TextSpan.FromBounds(
            EditorPositions.GetScalarOffset(source, range.Offset),
            EditorPositions.GetScalarOffset(source, range.Offset + range.Length)
        );
}
