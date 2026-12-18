using MuLang.Core;
using MuLang.Core.Diagnostics;
using MuLang.Core.Text;
using MuLang.Core.Types;
using MuLang.IR.Serialization.Legacy;
using System.Diagnostics;
using System.Globalization;
using static MuLang.IR.Serialization.MuIrLexer;
using static MuLang.IR.Serialization.MuIrMaterializer;

namespace MuLang.IR.Serialization;

internal abstract class MuIrParser
{
    private readonly MuIrMaterializer materializer;
    private readonly List<TypeDescriptor> typeDescriptors = [ ];
    private readonly List<TypeSymbol> types = [ ];

    private readonly IDictionary<string, string> functionSourceNames =
        new Dictionary<string, string>(StringComparer.Ordinal);

    private readonly IDictionary<string, string> functionQualifiedNames =
        new Dictionary<string, string>(StringComparer.Ordinal);

    private readonly IDictionary<string, TextSpan> functionDeclarationSpans =
        new Dictionary<string, TextSpan>(StringComparer.Ordinal);

    private readonly IDictionary<IrSlotAttributeTarget, string> slotSourceNames =
        new Dictionary<IrSlotAttributeTarget, string>();

    private readonly IDictionary<IrSlotAttributeTarget, TextSpan> slotDeclarationSpans =
        new Dictionary<IrSlotAttributeTarget, TextSpan>();

    private readonly IDictionary<TypeSymbol, IReadOnlyList<string>> typeSourceNames =
        new Dictionary<TypeSymbol, IReadOnlyList<string>>(
            ReferenceEqualityComparer.Instance
        );

    private readonly IList<IrProviderSymbolName> providerGlobalNames = [ ];
    private readonly IList<IrProviderSymbolName> providerFunctionNames = [ ];

    private readonly IDictionary<string, int> attributeCountsByTarget =
        new Dictionary<string, int>(StringComparer.Ordinal);

    private int declaredTypeCount;
    private Uri? sourceDocument;
    private TextLineMap? sourceLineMap;
    private string? currentFunction;
    private readonly List<MuIrOccurrence> occurrences = [ ];

    protected MuIrParser(MuIrTokenReader reader)
    {
        Reader = reader;
        materializer = new MuIrMaterializer(typeDescriptors, types, reader.Options, reader.Fail);
    }

    protected MuIrTokenReader Reader { get; }

    public static MuIrAnalysisResult Analyze(string text, MuIrReaderOptions options)
    {
        if (text.Length > options.MaximumDocumentLength)
        {
            return new MuIrAnalysisResult(
                new MuIrReadResult(
                    null,
                    [
                        new MuIrDiagnostic(
                            MuIrDiagnosticCodes.LimitExceeded,
                            DiagnosticSeverity.Error,
                            0,
                            0,
                            1,
                            1,
                            $"The document exceeds the {options.MaximumDocumentLength} character limit."
                        ),
                    ]
                ),
                null
            );
        }

        try
        {
            MuIrTokenReader reader = new (text, options);
            reader.Expect("muir", MuIrDiagnosticCodes.InvalidMagic);
            int version = reader.ReadNonNegativeInteger();
            MuIrParser parser;

            switch (version)
            {
                case 1:
                    parser = new MuIrV1Parser(reader);
                    break;

                case 2:
                    parser = new MuIrV2Parser(reader);
                    break;

                case 3:
                    parser = new MuIrV3Parser(reader);
                    break;

                default:
                    reader.Fail(MuIrDiagnosticCodes.UnsupportedVersion, $"MuIR format version {version} is not supported.");
                    throw new UnreachableException();
            }

            IrProgram program = parser.Parse();
            MuIrDocument document = new (
                version,
                parser.types,
                reader.Tokens,
                parser.occurrences,
                reader.StructuralRanges
            );
            return new MuIrAnalysisResult(new MuIrReadResult(program, [ ]), document);
        }
        catch (MuIrParseException exception)
        {
            return new MuIrAnalysisResult(new MuIrReadResult(null, [ exception.Diagnostic ]), null);
        }
    }

    private IrProgram Parse()
    {
        Reader.Expect("mode", MuIrDiagnosticCodes.MissingSection);
        CompilationMode mode = ReadCompilationMode();
        Reader.Expect("environment", MuIrDiagnosticCodes.MissingSection);
        string environmentValue = Reader.ReadString();
        Reader.Expect("profile", MuIrDiagnosticCodes.MissingSection);
        string profileValue = Reader.ReadString();
        Reader.Expect("types", MuIrDiagnosticCodes.MissingSection);
        int typeCount = ReadCount(Reader.Options.MaximumTypes, "type");
        declaredTypeCount = typeCount;

        for (int index = 0; index < typeCount; index++)
        {
            ParseType(index);
        }

        materializer.MaterializeTypes();
        IrFunction entry = ParseFunction("entry");
        Reader.Expect("users", MuIrDiagnosticCodes.MissingSection);
        int userCount = ReadCount(Reader.Options.MaximumFunctions - 1, "user function");
        List<IrFunction> users = new (userCount);

        for (int index = 0; index < userCount; index++)
        {
            users.Add(ParseFunction("user"));
        }

        ParseAttributes(entry, users);

        Reader.Expect("end", MuIrDiagnosticCodes.MissingSection);

        if (Reader.Current.Kind != TokenKind.End)
        {
            Reader.Fail(MuIrDiagnosticCodes.TrailingContent, "The document contains trailing content.");
        }

        try
        {
            IrAttributeCollection attributes = BuildAttributes();

            return materializer.MaterializeProgram(
                environmentValue, mode, profileValue, entry, users, attributes
            );
        }
        catch (ArgumentException exception)
        {
            Reader.Fail(MuIrDiagnosticCodes.MaterializationFailed, exception.Message);
            throw;
        }
    }

    protected virtual void ParseAttributes(
        IrFunction entry,
        IReadOnlyList<IrFunction> users
    )
    {
        Reader.Expect("attributes", MuIrDiagnosticCodes.MissingSection);
        int count = ReadCount(Reader.Options.MaximumAttributes, "attribute");
        Reader.Expect("{");
        IReadOnlyDictionary<string, IrFunction> functions = users
            .Append(entry)
            .ToDictionary(static function => function.Id, StringComparer.Ordinal);

        for (int index = 0; index < count; index++)
        {
            Reader.Expect("attribute", MuIrDiagnosticCodes.InvalidAttribute);
            string targetKind = Reader.ReadAtom();
            string targetKey;
            string? functionId;
            int? slotId;
            TypeSymbol? type;

            switch (targetKind)
            {
                case "program":
                    targetKey = "program";
                    functionId = null;
                    slotId = null;
                    type = null;
                    break;

                case "function":
                    functionId = ReadFunctionTarget(entry, functions);
                    targetKey = $"function:{functionId}";
                    slotId = null;
                    type = null;
                    break;

                case "slot":
                    functionId = ReadFunctionTarget(entry, functions);
                    currentFunction = functionId;
                    slotId = ReadSlot(MuIrOccurrenceRole.Reference);
                    currentFunction = null;
                    targetKey = $"slot:{functionId}:{slotId.Value}";
                    type = null;

                    if (functions[functionId].Slots.All(slot => slot.Id != slotId.Value))
                    {
                        Reader.Fail(
                            MuIrDiagnosticCodes.UndefinedReference,
                            $"Slot reference '%{slotId.Value}' is undefined in function '{functionId}'."
                        );
                    }

                    break;

                case "type":
                    type = ReadTypeReference();
                    targetKey = $"type:{types.IndexOf(type)}";
                    functionId = null;
                    slotId = null;
                    break;

                default:
                    Reader.Fail(
                        MuIrDiagnosticCodes.InvalidAttribute,
                        $"Unknown attribute target kind '{targetKind}'."
                    );
                    throw new UnreachableException();
            }

            int targetCount = attributeCountsByTarget.TryGetValue(
                targetKey,
                out int existingCount
            )
                ? existingCount + 1
                : 1;

            if (targetCount > Reader.Options.MaximumAttributesPerTarget)
            {
                Reader.Fail(
                    MuIrDiagnosticCodes.LimitExceeded,
                    $"Attribute target '{targetKey}' exceeds the configured attribute limit."
                );
            }

            attributeCountsByTarget[targetKey] = targetCount;
            string name = Reader.ReadAtom();

            if (!TryParseKnownAttribute(
                    targetKind,
                    functionId,
                    slotId,
                    type,
                    name
                ))
            {
                SkipUnknownAttributePayload();
            }
        }

        Reader.Expect("}");
    }

    private string ReadFunctionTarget(
        IrFunction entry,
        IReadOnlyDictionary<string, IrFunction> functions
    )
    {
        if (Reader.Is("entry"))
        {
            RecordFunction(entry.Id, Reader.Current);
            Reader.Advance();
            return entry.Id;
        }

        Reader.Expect("user", MuIrDiagnosticCodes.InvalidAttribute);
        string functionId = ReadFunctionId();

        if (
            functionId == entry.Id ||
            !functions.ContainsKey(functionId)
        )
        {
            Reader.Fail(
                MuIrDiagnosticCodes.UndefinedReference,
                $"Function attribute target '{functionId}' is undefined."
            );
        }

        return functionId;
    }

    private bool TryParseKnownAttribute(
        string targetKind,
        string? functionId,
        int? slotId,
        TypeSymbol? type,
        string name
    )
    {
        switch (targetKind, name)
        {
            case ("program", "source-document"):
                ReadSourceDocument(name);
                return true;

            case ("program", "source-line-map"):
                ReadSourceLineMap(name);
                return true;

            case ("program", "provider-global-name"):
                ReadProviderName(providerGlobalNames, "provider global");
                return true;

            case ("program", "provider-function-name"):
                ReadProviderName(providerFunctionNames, "provider function");
                return true;

            case ("function", "source-name"):
                ReadStringAttribute(
                    functionSourceNames,
                    functionId!,
                    "function source name"
                );
                return true;

            case ("function", "qualified-source-name"):
                ReadStringAttribute(
                    functionQualifiedNames,
                    functionId!,
                    "qualified function source name"
                );
                return true;

            case ("function", "declaration-span"):
                ReadSpanAttribute(
                    functionDeclarationSpans,
                    functionId!
                );
                return true;

            case ("slot", "source-name"):
                ReadStringAttribute(
                    slotSourceNames,
                    new IrSlotAttributeTarget(functionId!, slotId!.Value),
                    "slot source name"
                );
                return true;

            case ("slot", "declaration-span"):
                ReadSpanAttribute(
                    slotDeclarationSpans,
                    new IrSlotAttributeTarget(functionId!, slotId!.Value)
                );
                return true;

            case ("type", "source-type-names"):
                ReadTypeNames(type!);
                return true;

            default:
                if (IsKnownAttributeName(name))
                {
                    Reader.Fail(
                        MuIrDiagnosticCodes.InvalidAttribute,
                        $"Attribute '{name}' is not valid for target '{targetKind}'."
                    );
                }

                return false;
        }
    }

    private static bool IsKnownAttributeName(string name)
    {
        return name is
            "source-document" or
            "source-line-map" or
            "provider-global-name" or
            "provider-function-name" or
            "source-name" or
            "qualified-source-name" or
            "declaration-span" or
            "source-type-names";
    }

    private void ReadSourceLineMap(string attributeName)
    {
        if (sourceLineMap is not null)
        {
            Reader.Fail(
                MuIrDiagnosticCodes.InvalidAttribute,
                $"Attribute '{attributeName}' is declared more than once."
            );
        }

        Reader.Expect("{");
        int length = Reader.ReadNonNegativeInteger();
        int lineCount = ReadCount(Reader.Options.MaximumSourceLines, "source line");
        int[] lineStarts = new int[lineCount];

        for (int index = 0; index < lineStarts.Length; index++)
        {
            lineStarts[index] = Reader.ReadNonNegativeInteger();
        }

        Reader.Expect("}");

        try
        {
            sourceLineMap = new TextLineMap(length, lineStarts);
        }
        catch (ArgumentException exception)
        {
            Reader.Fail(
                MuIrDiagnosticCodes.InvalidAttribute,
                exception.Message
            );
        }
    }

    private void ReadSourceDocument(string attributeName)
    {
        if (sourceDocument is not null)
        {
            Reader.Fail(
                MuIrDiagnosticCodes.InvalidAttribute,
                $"Attribute '{attributeName}' is declared more than once."
            );
        }

        Reader.Expect("{");
        string value = ReadRequiredString("source document URI");
        Reader.Expect("}");

        try
        {
            sourceDocument = new Uri(value, UriKind.Absolute);
        }
        catch (UriFormatException exception)
        {
            Reader.Fail(
                MuIrDiagnosticCodes.InvalidAttribute,
                exception.Message
            );
        }
    }

    private void ReadProviderName(
        IList<IrProviderSymbolName> values,
        string description
    )
    {
        if (
            providerGlobalNames.Count + providerFunctionNames.Count >=
            Reader.Options.MaximumProviderSymbolNameMappings
        )
        {
            Reader.Fail(
                MuIrDiagnosticCodes.LimitExceeded,
                "Provider-symbol name mappings exceed the configured limit."
            );
        }

        Reader.Expect("{");
        string id = ReadRequiredString($"{description} identifier");
        string name = ReadRequiredString($"{description} name");
        Reader.Expect("}");

        if (values.Any(value => value.Id == id))
        {
            Reader.Fail(
                MuIrDiagnosticCodes.InvalidAttribute,
                $"The {description} identifier '{id}' is mapped more than once."
            );
        }

        values.Add(new IrProviderSymbolName(id, name));
    }

    private void ReadStringAttribute<TKey>(
        IDictionary<TKey, string> values,
        TKey key,
        string description
    )
        where TKey : notnull
    {
        Reader.Expect("{");
        string value = ReadRequiredString(description);
        Reader.Expect("}");

        if (!values.TryAdd(key, value))
        {
            Reader.Fail(
                MuIrDiagnosticCodes.InvalidAttribute,
                $"Attribute '{description}' is declared more than once."
            );
        }
    }

    private void ReadSpanAttribute<TKey>(
        IDictionary<TKey, TextSpan> values,
        TKey key
    )
        where TKey : notnull
    {
        Reader.Expect("{");
        TextSpan span = ReadSpan();
        Reader.Expect("}");

        if (!values.TryAdd(key, span))
        {
            Reader.Fail(
                MuIrDiagnosticCodes.InvalidAttribute,
                "A declaration-span attribute is declared more than once."
            );
        }
    }

    private void ReadTypeNames(TypeSymbol type)
    {
        Reader.Expect("{");
        int count = ReadCount(
            Reader.Options.MaximumSourceTypeNamesPerType,
            "source type name"
        );

        if (count == 0)
        {
            Reader.Fail(
                MuIrDiagnosticCodes.InvalidAttribute,
                "A source-type-names attribute cannot be empty."
            );
        }

        Reader.Expect("[");
        IList<string> names = [ ];

        for (int index = 0; index < count; index++)
        {
            if (index > 0)
            {
                Reader.Expect(",");
            }

            names.Add(ReadRequiredString("source type name"));
        }

        Reader.Expect("]");
        Reader.Expect("}");

        if (
            typeSourceNames.ContainsKey(type) ||
            names.Distinct(StringComparer.Ordinal).Count() != names.Count ||
            !names.SequenceEqual(names.Order(StringComparer.Ordinal))
        )
        {
            Reader.Fail(
                MuIrDiagnosticCodes.InvalidAttribute,
                "Source type names must be unique and ordinally sorted."
            );
        }

        typeSourceNames.Add(type, names.AsReadOnly());
    }

    private string ReadRequiredString(string description)
    {
        string value = Reader.ReadString();

        if (string.IsNullOrWhiteSpace(value))
        {
            Reader.Fail(
                MuIrDiagnosticCodes.InvalidAttribute,
                $"The {description} cannot be empty or whitespace."
            );
        }

        return value;
    }

    private void SkipUnknownAttributePayload()
    {
        Reader.Expect("{");
        int depth = 1;
        int tokenCount = 0;

        while (depth > 0)
        {
            if (Reader.Current.Kind == TokenKind.End)
            {
                Reader.Fail(
                    MuIrDiagnosticCodes.InvalidAttribute,
                    "An unknown attribute payload is unterminated."
                );
            }

            if (Reader.Is("{"))
            {
                depth++;
            }
            else if (Reader.Is("}"))
            {
                depth--;
            }

            Reader.Advance();
            tokenCount++;

            if (tokenCount > Reader.Options.MaximumUnknownAttributePayloadTokens)
            {
                Reader.Fail(
                    MuIrDiagnosticCodes.LimitExceeded,
                    "An unknown attribute payload exceeds the configured token limit."
                );
            }
        }
    }

    private IrAttributeCollection BuildAttributes()
    {
        IrProgramAttributes? program =
            sourceDocument is null &&
            sourceLineMap is null &&
            providerGlobalNames.Count == 0 &&
            providerFunctionNames.Count == 0
                ? null
                : new IrProgramAttributes(
                    sourceDocument,
                    providerGlobalNames.AsReadOnly(),
                    providerFunctionNames.AsReadOnly()
                )
                {
                    LineMap = sourceLineMap,
                };
        IEnumerable<KeyValuePair<string, IrFunctionAttributes>> functions =
            functionSourceNames.Keys
                .Concat(functionQualifiedNames.Keys)
                .Concat(functionDeclarationSpans.Keys)
                .Distinct(StringComparer.Ordinal)
                .Select(
                    id => new KeyValuePair<string, IrFunctionAttributes>(
                        id,
                        new IrFunctionAttributes(
                            GetValue(functionSourceNames, id),
                            GetValue(functionQualifiedNames, id),
                            functionDeclarationSpans.TryGetValue(
                                id,
                                out TextSpan span
                            )
                                ? span
                                : null
                        )
                    )
                );
        IEnumerable<KeyValuePair<IrSlotAttributeTarget, IrSlotAttributes>> slots =
            slotSourceNames.Keys
                .Concat(slotDeclarationSpans.Keys)
                .Distinct()
                .Select(
                    target => new KeyValuePair<
                        IrSlotAttributeTarget,
                        IrSlotAttributes
                    >(
                        target,
                        new IrSlotAttributes(
                            GetValue(slotSourceNames, target),
                            slotDeclarationSpans.TryGetValue(
                                target,
                                out TextSpan span
                            )
                                ? span
                                : null
                        )
                    )
                );

        return new IrAttributeCollection(
            program,
            functions,
            slots,
            typeSourceNames.Select(
                static item => new KeyValuePair<
                    TypeSymbol,
                    IrTypeAttributes
                >(
                    item.Key,
                    new IrTypeAttributes(item.Value)
                )
            )
        );
    }

    private static TValue? GetValue<TKey, TValue>(
        IDictionary<TKey, TValue> values,
        TKey key
    )
        where TKey : notnull
    {
        return values.TryGetValue(key, out TValue? value)
            ? value
            : default;
    }

    private void ParseType(int expectedId)
    {
        int start = Reader.Current.Offset;
        Reader.Expect("type", MuIrDiagnosticCodes.InvalidType);
        int id = ReadReference('t', MuIrDiagnosticCodes.InvalidType);
        int declaration = Declare(start);

        if (id != expectedId)
        {
            Reader.Fail(
                id < expectedId
                    ? MuIrDiagnosticCodes.DuplicateDeclaration
                    : MuIrDiagnosticCodes.UndefinedReference,
                $"Expected type declaration 't{expectedId}', but found 't{id}'."
            );
        }

        string kind = Reader.ReadAtom();

        TypeDescriptor descriptor = kind switch
        {
            "intrinsic" => new IntrinsicTypeDescriptor(ReadIntrinsicType()),
            "nullable" => new NullableTypeDescriptor(ReadTypeReferenceId()),
            "array" => new ArrayTypeDescriptor(
                Reader.ReadChoice("mutable", "readonly") == "readonly",
                ReadTypeReferenceId()
            ),
            "object" => ReadObjectType(),
            _ => InvalidTypeDescriptor(kind),
        };
        typeDescriptors.Add(descriptor);
        CompleteDeclaration(declaration);
    }

    private TypeDescriptor InvalidTypeDescriptor(string kind)
    {
        Reader.Fail(
            MuIrDiagnosticCodes.InvalidType,
            $"Unknown type definition kind '{kind}'."
        );
        throw new UnreachableException();
    }

    private ObjectTypeDescriptor ReadObjectType()
    {
        bool isOpen = Reader.ReadChoice("open", "closed") == "open";
        int propertyCount = ReadCount(Reader.Options.MaximumListElements, "object property");
        Reader.Expect("[");
        List<ObjectPropertyDescriptor> properties = new (propertyCount);

        for (int index = 0; index < propertyCount; index++)
        {
            if (index > 0)
            {
                Reader.Expect(",");
            }

            string propertyName = Reader.ReadString();
            int propertyType = ReadTypeReferenceId();
            bool isOptional = Reader.ReadChoice("required", "optional") == "optional";
            bool isReadOnly = ReadPropertyMutability();
            properties.Add(
                new ObjectPropertyDescriptor(
                    propertyName,
                    propertyType,
                    isOptional,
                    isReadOnly
                )
            );
        }

        Reader.Expect("]");

        return new ObjectTypeDescriptor(isOpen, properties);
    }

    protected virtual bool ReadPropertyMutability() => Reader.ReadChoice("mutable", "readonly") == "readonly";

    protected void AddSlotSourceName(string functionId, int slotId, string name)
    {
        slotSourceNames.Add(new IrSlotAttributeTarget(functionId, slotId), name);
    }

    private IrFunction ParseFunction(string expectedKind)
    {
        int start = Reader.Current.Offset;
        Reader.Expect(expectedKind, MuIrDiagnosticCodes.MissingSection);
        string id = ReadFunctionId();
        int declaration = Declare(start);
        currentFunction = id;
        TypeSymbol returnType = ReadTypeReference();
        int entryBlock = ReadReference("bb", MuIrDiagnosticCodes.UndefinedReference);
        Reader.Expect("slots");
        int slotCount = ReadCount(Reader.Options.MaximumSlotsPerFunction, "slot");
        Reader.Expect("blocks");
        int blockCount = ReadCount(Reader.Options.MaximumBlocksPerFunction, "block");
        (IReadOnlyList<IrLifetimeRegion> lifetimeRegions, IReadOnlyList<IrExceptionRegion> exceptionRegions) =
            ReadRegions(entryBlock);

        List<IrSlot> slots = new (slotCount);

        for (int index = 0; index < slotCount; index++)
        {
            int slotStart = Reader.Current.Offset;
            Reader.Expect("slot", MuIrDiagnosticCodes.MissingSection);
            int slotId = ReadReference('%', MuIrDiagnosticCodes.InvalidInstruction);
            int slotDeclaration = Declare(slotStart);
            IrSlotKind kind = ReadSlotKind();
            TypeSymbol type = ReadTypeReference();
            IrSlotMutability mutability = ReadSlotMutability(kind);
            int lifetimeRegion = ReadSlotRegion(id, slotId);

            slots.Add(
                new IrSlot(
                    slotId,
                    kind,
                    type,
                    mutability,
                    lifetimeRegion
                )
            );

            CompleteDeclaration(slotDeclaration);
        }

        List<IrBasicBlock> blocks = new (blockCount);

        for (int index = 0; index < blockCount; index++)
        {
            blocks.Add(ParseBlock(slots));
        }

        Reader.Expect("}");
        CompleteDeclaration(declaration);
        currentFunction = null;
        return CompleteFunction(
            new IrFunction(
                id,
                returnType,
                entryBlock,
                slots,
                blocks,
                lifetimeRegions,
                exceptionRegions
            )
        );
    }

    protected virtual IrFunction CompleteFunction(IrFunction function) => function;

    protected virtual (
        IReadOnlyList<IrLifetimeRegion> Lifetime,
        IReadOnlyList<IrExceptionRegion> Exception
        ) ReadRegions(int entryBlock)
    {
        Reader.Expect("lifetime-regions");
        int lifetimeRegionCount = ReadCount(
            Reader.Options.MaximumLifetimeRegionsPerFunction,
            "lifetime region"
        );
        Reader.Expect("exception-regions");
        int exceptionRegionCount = ReadCount(
            Reader.Options.MaximumExceptionRegionsPerFunction,
            "exception region"
        );

        Reader.Expect("{");
        List<IrLifetimeRegion> lifetimeRegions = new (lifetimeRegionCount);

        for (int index = 0; index < lifetimeRegionCount; index++)
        {
            int regionStart = Reader.Current.Offset;
            Reader.Expect("lifetime-region", MuIrDiagnosticCodes.MissingSection);
            int regionId = ReadReference(
                "lr",
                MuIrDiagnosticCodes.UndefinedReference
            );
            int regionDeclaration = Declare(regionStart);
            Reader.Expect("parent");
            int? parentRegion = ReadOptionalLifetimeRegion();
            Reader.Expect("entry");
            int regionEntryBlock = ReadBlock();
            lifetimeRegions.Add(
                new IrLifetimeRegion(
                    regionId,
                    parentRegion,
                    regionEntryBlock
                )
            );
            CompleteDeclaration(regionDeclaration);
        }

        List<IrExceptionRegion> exceptionRegions = new (exceptionRegionCount);

        for (int index = 0; index < exceptionRegionCount; index++)
        {
            int regionStart = Reader.Current.Offset;
            Reader.Expect("exception-region", MuIrDiagnosticCodes.MissingSection);
            int regionId = ReadReference(
                "er",
                MuIrDiagnosticCodes.UndefinedReference
            );
            int regionDeclaration = Declare(regionStart);
            Reader.Expect("parent");
            int? parentRegion = ReadOptionalExceptionRegion();
            Reader.Expect("parent-part");
            IrExceptionRegionPart? parentPart = ReadOptionalExceptionRegionPart();
            Reader.Expect("protected");
            IrExceptionProtectedRegion protectedRegion = new (
                ReadBlock(),
                ReadBlockList()
            );
            Reader.Expect("handler");
            IrExceptionHandler? handler;

            if (!Reader.Is("none"))
            {
                int handlerEntry = ReadBlock();
                int errorSlot = ReadSlot(MuIrOccurrenceRole.Reference);
                handler = new IrExceptionHandler(
                    handlerEntry,
                    ReadBlockList(),
                    errorSlot
                );
            }
            else
            {
                Reader.Advance();
                handler = null;
            }

            Reader.Expect("cleanup");
            IrExceptionCleanup? cleanup;

            if (!Reader.Is("none"))
            {
                cleanup = new IrExceptionCleanup(
                    ReadBlock(),
                    ReadBlockList()
                );
            }
            else
            {
                Reader.Advance();
                cleanup = null;
            }

            exceptionRegions.Add(
                new IrExceptionRegion(
                    regionId,
                    parentRegion,
                    parentPart,
                    protectedRegion,
                    handler,
                    cleanup
                )
            );
            CompleteDeclaration(regionDeclaration);
        }

        return (lifetimeRegions, exceptionRegions);
    }

    protected virtual int ReadSlotRegion(string functionId, int slotId)
    {
        if (!Reader.Is("region"))
        {
            Reader.Fail(
                MuIrDiagnosticCodes.InvalidAttribute,
                "MuIR 2 slots do not have a positional name operand."
            );
        }

        return ReadBlockRegion();
    }

    protected virtual int ReadBlockRegion()
    {
        Reader.Expect("region");
        return ReadLifetimeRegion();
    }

    private IrBasicBlock ParseBlock(IReadOnlyList<IrSlot> slots)
    {
        int start = Reader.Current.Offset;
        Reader.Expect("block", MuIrDiagnosticCodes.MissingSection);
        int id = ReadReference("bb", MuIrDiagnosticCodes.InvalidInstruction);
        int declaration = Declare(start);
        int lifetimeRegion = ReadBlockRegion();

        Reader.Expect("instructions");
        int instructionCount = ReadCount(
            Reader.Options.MaximumInstructionsPerBlock,
            "instruction"
        );
        Reader.Expect("{");
        List<IrInstruction> instructions = new (instructionCount);

        for (int index = 0; index < instructionCount; index++)
        {
            Reader.Expect("ins", MuIrDiagnosticCodes.InvalidInstruction);
            instructions.Add(ParseInstruction(slots, id, index));
        }

        Reader.Expect("term", MuIrDiagnosticCodes.InvalidTerminator);
        IrTerminator terminator = ParseTerminator();
        Reader.Expect("}");
        CompleteDeclaration(declaration);
        return new IrBasicBlock(id, instructions, terminator, lifetimeRegion);
    }

    private IrInstruction ParseInstruction(IReadOnlyList<IrSlot> slots, int blockId, int index)
    {
        string opcode = Reader.ReadAtom();
        TextSpan span = ReadSpan();

        try
        {
            return opcode switch
            {
                "constant" => new IrInstruction.Constant(
                    span,
                    ReadDestination(),
                    ReadTypeReference(),
                    ReadConstant()
                ),
                "copy" => new IrInstruction.Copy(span, ReadDestination(), ReadSlot()),
                "load-global" => new IrInstruction.LoadGlobal(
                    span,
                    ReadDestination(),
                    Reader.ReadString()
                ),
                "unary" => ReadUnary(span, ReadDestination()),
                "binary" => new IrInstruction.Binary(
                    span,
                    ReadDestination(),
                    ReadBinaryOperator(),
                    ReadSlot(),
                    ReadSlot()
                ),
                "convert" => new IrInstruction.Convert(
                    span,
                    ReadDestination(),
                    ReadSlot(),
                    ReadTypeReference(),
                    ReadConversionKind()
                ),
                "truthiness" => new IrInstruction.Truthiness(
                    span,
                    ReadDestination(),
                    ReadSlot()
                ),
                "type-test" => new IrInstruction.TypeTest(
                    span,
                    ReadDestination(),
                    ReadSlot(),
                    ReadTypeReference()
                ),
                "is-null" => new IrInstruction.IsNull(
                    span,
                    ReadDestination(),
                    ReadSlot()
                ),
                "create-array" => new IrInstruction.CreateArray(
                    span,
                    ReadDestination(),
                    RequireType<ArrayTypeSymbol>(),
                    ReadSlotList()
                ),
                "create-object" => new IrInstruction.CreateObject(
                    span,
                    ReadDestination(),
                    RequireType<ObjectTypeSymbol>(),
                    ReadObjectValueList()
                ),
                "provider-call" => new IrInstruction.ProviderCall(
                    span,
                    ReadOptionalSlot(MuIrOccurrenceRole.Write),
                    Reader.ReadString(),
                    ReadTypeReference(),
                    ReadSlotList()
                ),
                "user-call" => new IrInstruction.UserCall(
                    span,
                    ReadOptionalSlot(MuIrOccurrenceRole.Write),
                    ReadFunctionId(),
                    ReadTypeReference(),
                    ReadSlotList()
                ),
                _ => ReadFormatInstruction(opcode, span, slots, blockId, index),
            };
        }
        catch (ArgumentException exception)
        {
            Reader.Fail(MuIrDiagnosticCodes.InvalidInstruction, exception.Message);
            throw;
        }
    }

    protected abstract IrInstruction ReadFormatInstruction(
        string opcode,
        TextSpan span,
        IReadOnlyList<IrSlot> slots,
        int blockId,
        int index
    );

    protected virtual IrInstruction ReadUnary(TextSpan span, int destination)
    {
        return new IrInstruction.Unary(
            span,
            destination,
            ReadUnaryOperator(),
            ReadSlot()
        );
    }

    protected IrInstruction InvalidInstruction(string opcode)
    {
        Reader.Fail(
            MuIrDiagnosticCodes.InvalidInstruction,
            $"Unknown instruction opcode '{opcode}'."
        );
        throw new UnreachableException();
    }

    private IrTerminator ParseTerminator()
    {
        string kind = Reader.ReadAtom();
        TextSpan span = ReadSpan();

        return kind switch
        {
            "jump" => new IrTerminator.Jump(span, ReadBlock()),
            "branch" => new IrTerminator.Branch(
                span,
                ReadSlot(),
                ReadBlock(),
                ReadBlock()
            ),
            "return" => new IrTerminator.Return(span, ReadOptionalSlot(MuIrOccurrenceRole.Read)),
            "throw" => new IrTerminator.Throw(span, ReadSlot()),
            "resume" => new IrTerminator.Resume(span),
            _ => InvalidTerminator(kind),
        };
    }

    private IrTerminator InvalidTerminator(string kind)
    {
        Reader.Fail(
            MuIrDiagnosticCodes.InvalidTerminator,
            $"Unknown terminator '{kind}'."
        );
        throw new UnreachableException();
    }

    private object? ReadConstant()
    {
        string kind = Reader.ReadAtom();

        return kind switch
        {
            "null" => null,
            "bool" => ReadBoolean(),
            "int" => ReadInteger(),
            "float" => ReadFloat(),
            "string" => Reader.ReadString(),
            _ => InvalidConstant(kind),
        };
    }

    private object InvalidConstant(string kind)
    {
        Reader.Fail(
            MuIrDiagnosticCodes.InvalidInstruction,
            $"Unknown constant kind '{kind}'."
        );
        throw new UnreachableException();
    }

    private double ReadFloat()
    {
        string value = Reader.ReadAtom();

        return value switch
        {
            "nan" => double.NaN,
            "positive-infinity" => double.PositiveInfinity,
            "negative-infinity" => double.NegativeInfinity,
            "negative-zero" => BitConverter.Int64BitsToDouble(long.MinValue),
            _ when double.TryParse(
                value,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double number
            ) => number,
            _ => InvalidFloat(value),
        };
    }

    private double InvalidFloat(string value)
    {
        Reader.Fail(
            MuIrDiagnosticCodes.InvalidNumber,
            $"'{value}' is not a valid binary64 value."
        );
        throw new UnreachableException();
    }

    private IReadOnlyList<int> ReadSlotList()
    {
        Reader.Expect("[");
        List<int> slots = [ ];

        while (!Reader.Is("]"))
        {
            if (slots.Count > 0)
            {
                Reader.Expect(",");
            }

            CheckListLimit(slots.Count);
            slots.Add(ReadSlot());
        }

        Reader.Expect("]");
        return slots;
    }

    private IReadOnlyCollection<int> ReadBlockList()
    {
        Reader.Expect("[");
        List<int> blocks = [ ];

        while (!Reader.Is("]"))
        {
            if (blocks.Count > 0)
            {
                Reader.Expect(",");
            }

            CheckListLimit(blocks.Count);
            blocks.Add(ReadBlock());
        }

        Reader.Expect("]");
        return blocks;
    }

    private IReadOnlyCollection<IrInstruction.ObjectPropertyValue>
        ReadObjectValueList()
    {
        Reader.Expect("[");
        List<IrInstruction.ObjectPropertyValue> properties = [ ];

        while (!Reader.Is("]"))
        {
            if (properties.Count > 0)
            {
                Reader.Expect(",");
            }

            CheckListLimit(properties.Count);
            string name = Reader.ReadString();
            Reader.Expect(":");
            properties.Add(new IrInstruction.ObjectPropertyValue(name, ReadSlot()));
        }

        Reader.Expect("]");
        return properties;
    }

    private void CheckListLimit(int count)
    {
        if (count >= Reader.Options.MaximumListElements)
        {
            Reader.Fail(
                MuIrDiagnosticCodes.LimitExceeded,
                "A list exceeds the configured element limit."
            );
        }
    }

    private TextSpan ReadSpan()
    {
        int start = Reader.ReadNonNegativeInteger();
        int length = Reader.ReadNonNegativeInteger();

        try
        {
            _ = checked(start + length);
            return new TextSpan(start, length);
        }
        catch (OverflowException)
        {
            Reader.Fail(MuIrDiagnosticCodes.InvalidSpan, "The source span end overflows.");
            throw;
        }
    }

    private TypeSymbol ReadIntrinsicType()
    {
        string name = Reader.ReadAtom();

        return ResolveIntrinsicType(name);
    }

    protected virtual TypeSymbol ResolveIntrinsicType(string name)
    {
        return name switch
        {
            "bool" => TypeSymbols.Bool,
            "int" => TypeSymbols.Int,
            "float" => TypeSymbols.Float,
            "number" => TypeSymbols.Number,
            "string" => TypeSymbols.String,
            "primitive" => TypeSymbols.Primitive,
            "error" => TypeSymbols.ErrorValue,
            "unknown" => TypeSymbols.Unknown,
            "object" => TypeSymbols.Object,
            "void" => TypeSymbols.Void,
            "null" => TypeSymbols.Null,
            _ => InvalidIntrinsic(name),
        };
    }

    protected TypeSymbol InvalidIntrinsic(string name)
    {
        Reader.Fail(MuIrDiagnosticCodes.InvalidType, $"Unknown intrinsic type '{name}'.");
        throw new UnreachableException();
    }

    private TypeSymbol ReadTypeReference()
    {
        int id = ReadTypeReferenceId();

        if ((uint)id >= (uint)types.Count)
        {
            Reader.Fail(
                MuIrDiagnosticCodes.UndefinedReference,
                $"Type reference 't{id}' is undefined."
            );
        }

        return types[id];
    }

    private int ReadTypeReferenceId()
    {
        int id = ReadReference('t', MuIrDiagnosticCodes.UndefinedReference);

        if ((uint)id >= (uint)declaredTypeCount)
        {
            Reader.Fail(
                MuIrDiagnosticCodes.UndefinedReference,
                $"Type reference 't{id}' is undefined."
            );
        }

        return id;
    }

    private T RequireType<T>()
        where T : TypeSymbol
    {
        TypeSymbol type = ReadTypeReference();
        T? required = type as T;

        if (required is null)
        {
            Reader.Fail(
                MuIrDiagnosticCodes.InvalidInstruction,
                $"Type '{type.DisplayName}' is not a {typeof(T).Name}."
            );
        }

        return required;
    }

    private CompilationMode ReadCompilationMode()
    {
        string value = Reader.ReadAtom();

        return value switch
        {
            "expression" => CompilationMode.Expression,
            "program" => CompilationMode.Program,
            _ => InvalidCompilationMode(value),
        };
    }

    private CompilationMode InvalidCompilationMode(string value)
    {
        Reader.Fail(
            MuIrDiagnosticCodes.UnexpectedToken,
            $"Unknown compilation mode '{value}'."
        );
        throw new UnreachableException();
    }

    private IrSlotKind ReadSlotKind()
    {
        string value = Reader.ReadAtom();

        return value switch
        {
            "parameter" => IrSlotKind.Parameter,
            "local" => IrSlotKind.Local,
            "temporary" => IrSlotKind.Temporary,
            _ => InvalidSlotKind(value),
        };
    }

    private IrSlotKind InvalidSlotKind(string value)
    {
        Reader.Fail(MuIrDiagnosticCodes.UnexpectedToken, $"Unknown slot kind '{value}'.");
        throw new UnreachableException();
    }

    protected virtual IrSlotMutability ReadSlotMutability(IrSlotKind kind)
    {
        string value = Reader.ReadAtom();

        return value switch
        {
            "mutable" => IrSlotMutability.Mutable,
            "readonly" => IrSlotMutability.ReadOnly,
            _ => InvalidSlotMutability(value),
        };
    }

    private IrSlotMutability InvalidSlotMutability(string value)
    {
        Reader.Fail(
            MuIrDiagnosticCodes.UnexpectedToken,
            $"Unknown slot mutability '{value}'."
        );
        throw new UnreachableException();
    }

    private IrUnaryOperator ReadUnaryOperator()
    {
        string value = Reader.ReadAtom();

        return value switch
        {
            "negate" => IrUnaryOperator.Negate,
            "logical-not" => IrUnaryOperator.LogicalNot,
            "bitwise-not" => IrUnaryOperator.BitwiseNot,
            _ => InvalidUnaryOperator(value),
        };
    }

    private IrUnaryOperator InvalidUnaryOperator(string value)
    {
        Reader.Fail(
            MuIrDiagnosticCodes.InvalidInstruction,
            $"Unknown unary operator '{value}'."
        );
        throw new UnreachableException();
    }

    private IrBinaryOperator ReadBinaryOperator()
    {
        string value = Reader.ReadAtom();

        return value switch
        {
            "add" => IrBinaryOperator.Add,
            "subtract" => IrBinaryOperator.Subtract,
            "multiply" => IrBinaryOperator.Multiply,
            "divide" => IrBinaryOperator.Divide,
            "remainder" => IrBinaryOperator.Remainder,
            "left-shift" => IrBinaryOperator.LeftShift,
            "right-shift" => IrBinaryOperator.RightShift,
            "less-than" => IrBinaryOperator.LessThan,
            "less-than-or-equal" => IrBinaryOperator.LessThanOrEqual,
            "greater-than" => IrBinaryOperator.GreaterThan,
            "greater-than-or-equal" => IrBinaryOperator.GreaterThanOrEqual,
            "structural-equal" => IrBinaryOperator.StructuralEqual,
            "structural-not-equal" => IrBinaryOperator.StructuralNotEqual,
            "identity-equal" => IrBinaryOperator.IdentityEqual,
            "identity-not-equal" => IrBinaryOperator.IdentityNotEqual,
            "bitwise-and" => IrBinaryOperator.BitwiseAnd,
            "bitwise-xor" => IrBinaryOperator.BitwiseXor,
            "bitwise-or" => IrBinaryOperator.BitwiseOr,
            _ => InvalidBinaryOperator(value),
        };
    }

    private IrBinaryOperator InvalidBinaryOperator(string value)
    {
        Reader.Fail(
            MuIrDiagnosticCodes.InvalidInstruction,
            $"Unknown binary operator '{value}'."
        );
        throw new UnreachableException();
    }

    private IrConversionKind ReadConversionKind()
    {
        string value = Reader.ReadAtom();

        return value switch
        {
            "value" => IrConversionKind.ValueConversion,
            "checked" => IrConversionKind.CheckedCast,
            _ => InvalidConversionKind(value),
        };
    }

    private IrConversionKind InvalidConversionKind(string value)
    {
        Reader.Fail(
            MuIrDiagnosticCodes.InvalidInstruction,
            $"Unknown conversion kind '{value}'."
        );
        throw new UnreachableException();
    }

    protected bool ReadBoolean()
    {
        return Reader.ReadChoice("true", "false") == "true";
    }

    protected int ReadDestination() => ReadSlot(MuIrOccurrenceRole.Write);

    protected int ReadSlot(MuIrOccurrenceRole role = MuIrOccurrenceRole.Read) =>
        ReadReference('%', MuIrDiagnosticCodes.UndefinedReference, role);

    private int ReadBlock() =>
        ReadReference("bb", MuIrDiagnosticCodes.UndefinedReference);

    private int ReadLifetimeRegion() =>
        ReadReference("lr", MuIrDiagnosticCodes.UndefinedReference);

    private int? ReadOptionalLifetimeRegion()
    {
        if (Reader.Is("none"))
        {
            Reader.Advance();
            return null;
        }

        return ReadLifetimeRegion();
    }

    private int? ReadOptionalExceptionRegion()
    {
        if (Reader.Is("none"))
        {
            Reader.Advance();
            return null;
        }

        return ReadReference("er", MuIrDiagnosticCodes.UndefinedReference);
    }

    private IrExceptionRegionPart? ReadOptionalExceptionRegionPart()
    {
        string value = Reader.ReadAtom();

        return value switch
        {
            "none" => null,
            "protected" => IrExceptionRegionPart.Protected,
            "handler" => IrExceptionRegionPart.Handler,
            "cleanup" => IrExceptionRegionPart.Cleanup,
            _ => InvalidExceptionRegionPart(value),
        };
    }

    private IrExceptionRegionPart InvalidExceptionRegionPart(string value)
    {
        Reader.Fail(
            MuIrDiagnosticCodes.UnexpectedToken,
            $"Unknown exception-region part '{value}'."
        );
        throw new UnreachableException();
    }

    private int? ReadOptionalSlot(MuIrOccurrenceRole role)
    {
        if (Reader.Is("none"))
        {
            Reader.Advance();
            return null;
        }

        return ReadSlot(role);
    }

    private int ReadCount(int maximum, string description)
    {
        int value = Reader.ReadNonNegativeInteger();

        if (value > maximum)
        {
            Reader.Fail(
                MuIrDiagnosticCodes.LimitExceeded,
                $"The {description} count exceeds the configured limit of {maximum}."
            );
        }

        return value;
    }

    private long ReadInteger()
    {
        string value = Reader.ReadAtom();

        if (!long.TryParse(
                value,
                NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,
                out long result
            ))
        {
            Reader.Fail(
                IsSignedDecimal(value)
                    ? MuIrDiagnosticCodes.NumericOverflow
                    : MuIrDiagnosticCodes.InvalidNumber,
                $"'{value}' is not a signed 64-bit integer."
            );
        }

        return result;
    }

    private static bool IsSignedDecimal(string value)
    {
        int start = value.Length > 0 && value[0] == '-' ? 1 : 0;

        return value.Length > start &&
            value.AsSpan(start).IndexOfAnyExceptInRange('0', '9') < 0;
    }

    private int ReadReference(
        char prefix,
        string code,
        MuIrOccurrenceRole role = MuIrOccurrenceRole.Reference
    )
    {
        Token token = Reader.Current;
        string value = Reader.ReadAtom();
        int id = -1;

        if (
            value.Length < 2 ||
            value[0] != prefix ||
            !int.TryParse(
                value.AsSpan(1),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out id
            )
        )
        {
            Reader.Fail(code, $"'{value}' is not a valid '{prefix}' reference.");
        }

        RecordReference(
            prefix == 't' ? MuIrSymbolKind.Type : MuIrSymbolKind.Slot,
            id,
            token,
            role
        );
        return id;
    }

    private int ReadReference(string prefix, string code)
    {
        Token token = Reader.Current;
        string value = Reader.ReadAtom();
        int id = -1;

        if (
            !value.StartsWith(prefix, StringComparison.Ordinal) ||
            value.Length == prefix.Length ||
            !int.TryParse(
                value.AsSpan(prefix.Length),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out id
            )
        )
        {
            Reader.Fail(code, $"'{value}' is not a valid '{prefix}' reference.");
        }

        RecordReference(
            prefix switch
            {
                "bb" => MuIrSymbolKind.Block,
                "lr" => MuIrSymbolKind.LifetimeRegion,
                "er" => MuIrSymbolKind.ExceptionRegion,
                _ => throw new InvalidOperationException("Unknown MuIR reference kind."),
            },
            id,
            token
        );
        return id;
    }

    private void RecordReference(
        MuIrSymbolKind kind,
        int id,
        Token token,
        MuIrOccurrenceRole role = MuIrOccurrenceRole.Reference
    )
    {
        MuIrRange range = new (token.Offset, token.Length);
        occurrences.Add(
            new MuIrOccurrence(
                kind,
                id.ToString(CultureInfo.InvariantCulture),
                kind == MuIrSymbolKind.Type ? null : currentFunction,
                role,
                range,
                range
            )
        );
    }

    private string ReadFunctionId()
    {
        Token token = Reader.Current;
        string id = Reader.ReadString();
        RecordFunction(id, token);
        return id;
    }

    private void RecordFunction(string id, Token token)
    {
        MuIrRange range = new (token.Offset, token.Length);
        occurrences.Add(
            new MuIrOccurrence(
                MuIrSymbolKind.Function, id, null, MuIrOccurrenceRole.Reference, range, range
            )
        );
    }

    private int Declare(int start)
    {
        int index = occurrences.Count - 1;
        occurrences[index] = occurrences[index] with
        {
            Role = MuIrOccurrenceRole.Declaration,
            Range = new MuIrRange(start, 0),
        };
        return index;
    }

    private void CompleteDeclaration(int index)
    {
        MuIrOccurrence occurrence = occurrences[index];
        occurrences[index] = occurrence with
        {
            Range = occurrence.Range with
            {
                Length = Reader.Previous.Offset + Reader.Previous.Length - occurrence.Range.Offset,
            },
        };
    }
}
