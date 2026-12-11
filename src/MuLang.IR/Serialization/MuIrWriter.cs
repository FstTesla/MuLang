using MuLang.Core;
using MuLang.Core.Text;
using MuLang.Core.Types;
using System.Globalization;
using System.Text;

namespace MuLang.IR.Serialization;

/// <summary>Provides canonical MuIR serialization.</summary>
public static class MuIrWriter
{
    /// <summary>Serializes a program to canonical MuIR text.</summary>
    /// <param name="program">The program to serialize.</param>
    /// <returns>The canonical MuIR document.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="program" /> is <c>null</c>.</exception>
    /// <exception cref="MuIrSerializationException">Thrown when the program contains a value that MuIR cannot represent.</exception>
    public static string WriteToString(IrProgram program)
    {
        return WriteToString(program, MuIrWriterOptions.Default);
    }

    /// <summary>Serializes a program to MuIR text using the specified options.</summary>
    /// <param name="program">The program to serialize.</param>
    /// <param name="options">The writer options.</param>
    /// <returns>The MuIR document.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <c>null</c>.</exception>
    /// <exception cref="MuIrSerializationException">Thrown when the program contains a value that MuIR cannot represent.</exception>
    public static string WriteToString(
        IrProgram program,
        MuIrWriterOptions options
    )
    {
        if (program is null)
        {
            throw new ArgumentNullException(nameof(program));
        }

        if (options is null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        StringBuilder builder = new ();
        using StringWriter writer = new (builder, CultureInfo.InvariantCulture);
        Write(program, writer, options);
        return builder.ToString();
    }

    /// <summary>Serializes a program to a text writer.</summary>
    /// <param name="program">The program to serialize.</param>
    /// <param name="writer">The destination writer.</param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <c>null</c>.</exception>
    /// <exception cref="MuIrSerializationException">Thrown when the program contains a value that MuIR cannot represent.</exception>
    public static void Write(IrProgram program, TextWriter writer)
    {
        Write(program, writer, MuIrWriterOptions.Default);
    }

    /// <summary>Serializes a program to a text writer using the specified options.</summary>
    /// <param name="program">The program to serialize.</param>
    /// <param name="writer">The destination writer.</param>
    /// <param name="options">The writer options.</param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <c>null</c>.</exception>
    /// <exception cref="MuIrSerializationException">Thrown when the program contains a value that MuIR cannot represent.</exception>
    public static void Write(
        IrProgram program,
        TextWriter writer,
        MuIrWriterOptions options
    )
    {
        if (program is null)
        {
            throw new ArgumentNullException(nameof(program));
        }

        if (writer is null)
        {
            throw new ArgumentNullException(nameof(writer));
        }

        if (options is null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        new DocumentWriter(program, writer, options).Write();
    }

    /// <summary>Serializes a program as canonical UTF-8 MuIR.</summary>
    /// <param name="program">The program to serialize.</param>
    /// <param name="stream">The destination stream.</param>
    /// <param name="leaveOpen">Whether to leave the stream open after writing.</param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <c>null</c>.</exception>
    /// <exception cref="MuIrSerializationException">Thrown when the program contains a value that MuIR cannot represent.</exception>
#pragma warning disable RS0026, RS0027
    public static void Write(
        IrProgram program,
        Stream stream,
        bool leaveOpen = true
    )
    {
        Write(
            program,
            stream,
            MuIrWriterOptions.Default,
            leaveOpen
        );
    }

    /// <summary>Serializes a program as UTF-8 MuIR using the specified options.</summary>
    /// <param name="program">The program to serialize.</param>
    /// <param name="stream">The destination stream.</param>
    /// <param name="options">The writer options.</param>
    /// <param name="leaveOpen">Whether to leave the stream open after writing.</param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <c>null</c>.</exception>
    /// <exception cref="MuIrSerializationException">Thrown when the program contains a value that MuIR cannot represent.</exception>
    public static void Write(
        IrProgram program,
        Stream stream,
        MuIrWriterOptions options,
        bool leaveOpen = true
    )
    {
        if (program is null)
        {
            throw new ArgumentNullException(nameof(program));
        }

        if (stream is null)
        {
            throw new ArgumentNullException(nameof(stream));
        }

        if (options is null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        using StreamWriter writer = new (
            stream,
            new UTF8Encoding(false),
            1024,
            leaveOpen
        );
        Write(program, writer, options);
        writer.Flush();
    }
#pragma warning restore RS0026, RS0027

    private sealed class DocumentWriter
    {
        private readonly IrProgram program;
        private readonly TextWriter writer;
        private readonly MuIrWriterOptions options;
        private readonly IReadOnlyList<TypeSymbol> types;
        private readonly IReadOnlyDictionary<TypeSymbol, int> typeIds;
        private string currentFunctionId = "";
        private int currentBlockId;

        public DocumentWriter(
            IrProgram program,
            TextWriter writer,
            MuIrWriterOptions options
        )
        {
            this.program = program;
            this.writer = writer;
            this.options = options;
            (types, typeIds) = MuIrTypeTableBuilder.Build(program);
        }

        public void Write()
        {
            Line("muir 3");
            Line($"mode {GetCompilationMode(program.CompilationMode)}");
            Line($"environment {Quote(program.EnvironmentFingerprint.Value)}");
            Line($"profile {Quote(program.LanguageProfileFingerprint.Value)}");
            Line($"types {types.Count.ToString(CultureInfo.InvariantCulture)}");

            for (int index = 0; index < types.Count; index++)
            {
                WriteType(index, types[index]);
            }

            WriteFunction("entry", program.EntryFunction);
            Line($"users {program.UserFunctions.Count.ToString(CultureInfo.InvariantCulture)}");

            foreach (IrFunction function in program.UserFunctions)
            {
                WriteFunction("user", function);
            }

            IReadOnlyList<string> attributes = BuildAttributes();
            Line("");
            Line(
                $"attributes {attributes.Count.ToString(CultureInfo.InvariantCulture)} {{"
            );

            foreach (string attribute in attributes)
            {
                Line($"  {attribute}");
            }

            Line("}");
            Line("end");
        }

        private IReadOnlyList<string> BuildAttributes()
        {
            if (!options.WriteAttributes)
            {
                return [ ];
            }

            IList<string> values = [ ];
            IReadOnlyDictionary<string, IrFunction> functionsById =
                program.UserFunctions
                    .Append(program.EntryFunction)
                    .ToDictionary(
                        static function => function.Id,
                        StringComparer.Ordinal
                    );

            foreach (string functionId in program.Attributes.Functions.Keys)
            {
                if (!functionsById.ContainsKey(functionId))
                {
                    throw Failure(
                        $"Function attribute target '{functionId}' does not exist."
                    );
                }
            }

            foreach (IrSlotAttributeTarget target in program.Attributes.Slots.Keys)
            {
                if (
                    !functionsById.TryGetValue(
                        target.FunctionId,
                        out IrFunction? function
                    ) ||
                    function.Slots.All(slot => slot.Id != target.SlotId))
                {
                    throw Failure(
                        $"Slot attribute target '{target.FunctionId}:%{target.SlotId}' does not exist."
                    );
                }
            }

            if (program.Attributes.Program is { } programAttributes)
            {
                ValidateProviderMappings(
                    programAttributes.ProviderFunctionNames,
                    "provider function"
                );
                foreach (
                    IrProviderSymbolName mapping in
                    programAttributes.ProviderFunctionNames.OrderBy(
                        static mapping => mapping.Id,
                        StringComparer.Ordinal
                    )
                )
                {
                    values.Add(
                        "attribute program provider-function-name { " +
                        $"{Quote(mapping.Id)} {Quote(mapping.Name)} }}"
                    );
                }

                ValidateProviderMappings(
                    programAttributes.ProviderGlobalNames,
                    "provider global"
                );
                foreach (
                    IrProviderSymbolName mapping in
                    programAttributes.ProviderGlobalNames.OrderBy(
                        static mapping => mapping.Id,
                        StringComparer.Ordinal
                    )
                )
                {
                    values.Add(
                        "attribute program provider-global-name { " +
                        $"{Quote(mapping.Id)} {Quote(mapping.Name)} }}"
                    );
                }

                if (programAttributes.SourceDocument is { } sourceDocument)
                {
                    values.Add(
                        $"attribute program source-document {{ {Quote(RequireAbsoluteUri(sourceDocument))} }}"
                    );
                }

                if (
                    options.WriteSourceLineMap &&
                    programAttributes.LineMap is { } lineMap
                )
                {
                    values.Add(
                        "attribute program source-line-map { " +
                        $"{lineMap.Length.ToString(CultureInfo.InvariantCulture)} " +
                        $"{lineMap.LineCount.ToString(CultureInfo.InvariantCulture)} " +
                        string.Join(
                            " ",
                            lineMap.LineStarts.Select(
                                static offset => offset.ToString(
                                    CultureInfo.InvariantCulture
                                )
                            )
                        ) +
                        " }"
                    );
                }
            }

            WriteFunctionAttributes(program.EntryFunction, true);

            foreach (IrFunction function in program.UserFunctions)
            {
                WriteFunctionAttributes(function, false);
            }

            Dictionary<int, SortedSet<string>> namesByTypeId = [ ];

            foreach (
                KeyValuePair<TypeSymbol, IrTypeAttributes> item in
                program.Attributes.Types
            )
            {
                if (!typeIds.TryGetValue(item.Key, out int typeId))
                {
                    throw Failure(
                        $"Type attribute target '{item.Key.DisplayName}' is not serializable."
                    );
                }

                if (
                    item.Value.SourceNames.Count == 0 ||
                    item.Value.SourceNames.Any(
                        static name => string.IsNullOrWhiteSpace(name)
                    ) ||
                    item.Value.SourceNames.Distinct(StringComparer.Ordinal).Count() !=
                    item.Value.SourceNames.Count ||
                    !item.Value.SourceNames.SequenceEqual(
                        item.Value.SourceNames.Order(StringComparer.Ordinal)
                    )
                )
                {
                    throw Failure(
                        $"Type attribute target '{item.Key.DisplayName}' has invalid source names."
                    );
                }

                SortedSet<string> names;

                if (
                    namesByTypeId.TryGetValue(
                        typeId,
                        out SortedSet<string>? existingNames
                    )
                )
                {
                    names = existingNames;
                }
                else
                {
                    names = new SortedSet<string>(StringComparer.Ordinal);
                    namesByTypeId.Add(typeId, names);
                }

                foreach (string name in item.Value.SourceNames)
                {
                    names.Add(name);
                }
            }

            foreach (
                KeyValuePair<int, SortedSet<string>> item in
                namesByTypeId.OrderBy(static item => item.Key)
            )
            {
                values.Add(
                    $"attribute type t{item.Key.ToString(CultureInfo.InvariantCulture)} " +
                    $"source-type-names {{ {item.Value.Count.ToString(CultureInfo.InvariantCulture)} " +
                    $"[{string.Join(", ", item.Value.Select(Quote))}] }}"
                );
            }

            return values.AsReadOnly();

            void WriteFunctionAttributes(IrFunction function, bool isEntry)
            {
                string functionTarget = isEntry
                    ? "entry"
                    : $"user {Quote(function.Id)}";

                if (
                    program.Attributes.TryGetFunction(
                        function.Id,
                        out IrFunctionAttributes? attributes
                    )
                )
                {
                    if (attributes.DeclarationSpan is { } declarationSpan)
                    {
                        values.Add(
                            $"attribute function {functionTarget} declaration-span " +
                            $"{{ {WriteSpan(declarationSpan)} }}"
                        );
                    }

                    if (attributes.QualifiedSourceName is { } qualifiedName)
                    {
                        values.Add(
                            $"attribute function {functionTarget} qualified-source-name " +
                            $"{{ {Quote(RequireValue(qualifiedName, "qualified source name"))} }}"
                        );
                    }

                    if (attributes.SourceName is { } sourceName)
                    {
                        values.Add(
                            $"attribute function {functionTarget} source-name " +
                            $"{{ {Quote(RequireValue(sourceName, "source name"))} }}"
                        );
                    }
                }

                foreach (IrSlot slot in function.Slots.OrderBy(static slot => slot.Id))
                {
                    program.Attributes.TryGetSlot(
                        function.Id,
                        slot.Id,
                        out IrSlotAttributes? slotAttributes
                    );
                    string? sourceName = slotAttributes?.SourceName;

                    string slotTarget = isEntry
                        ? $"entry %{slot.Id.ToString(CultureInfo.InvariantCulture)}"
                        : $"user {Quote(function.Id)} %{slot.Id.ToString(CultureInfo.InvariantCulture)}";

                    if (slotAttributes?.DeclarationSpan is { } declarationSpan)
                    {
                        values.Add(
                            $"attribute slot {slotTarget} declaration-span " +
                            $"{{ {WriteSpan(declarationSpan)} }}"
                        );
                    }

                    if (sourceName is not null)
                    {
                        values.Add(
                            $"attribute slot {slotTarget} source-name " +
                            $"{{ {Quote(RequireValue(sourceName, "slot source name"))} }}"
                        );
                    }
                }
            }

            void ValidateProviderMappings(
                IReadOnlyList<IrProviderSymbolName> mappings,
                string description
            )
            {
                ISet<string> ids = new HashSet<string>(StringComparer.Ordinal);

                foreach (IrProviderSymbolName mapping in mappings)
                {
                    _ = RequireValue(mapping.Id, $"{description} identifier");
                    _ = RequireValue(mapping.Name, $"{description} name");

                    if (!ids.Add(mapping.Id))
                    {
                        throw Failure(
                            $"The {description} identifier '{mapping.Id}' is mapped more than once."
                        );
                    }
                }
            }

            string RequireValue(string value, string description)
            {
                return string.IsNullOrWhiteSpace(value)
                    ? throw Failure(
                        $"The {description} cannot be empty or whitespace."
                    )
                    : value;
            }

            string RequireAbsoluteUri(Uri value)
            {
                if (!value.IsAbsoluteUri)
                {
                    throw Failure(
                        "The source document URI must be absolute."
                    );
                }

                return RequireValue(
                    value.OriginalString,
                    "source document URI"
                );
            }
        }

        private void WriteType(int id, TypeSymbol type)
        {
            string prefix = $"type t{id.ToString(CultureInfo.InvariantCulture)} ";

            switch (type)
            {
                case NullableTypeSymbol nullable:
                    Line($"{prefix}nullable {TypeReference(nullable.UnderlyingType)}");
                    break;

                case ArrayTypeSymbol array:
                    Line(
                        $"{prefix}array {(array.IsReadOnly ? "readonly" : "mutable")} " +
                        TypeReference(array.ElementType)
                    );
                    break;

                case ObjectTypeSymbol structured:
                    WriteObjectType(prefix, structured);
                    break;

                default:
                    Line($"{prefix}intrinsic {GetIntrinsicType(type)}");
                    break;
            }
        }

        private void WriteObjectType(string prefix, ObjectTypeSymbol type)
        {
            StringBuilder line = new ();
            line.Append(prefix);
            line.Append("object");
            line.Append(type.IsOpen ? " open " : " closed ");
            line.Append(type.Properties.Count.ToString(CultureInfo.InvariantCulture));
            line.Append(" [");

            int index = 0;

            foreach (ObjectPropertySymbol property in type.Properties.OrderBy(
                    static property => property.Name,
                    StringComparer.Ordinal
                ))
            {
                if (index++ > 0)
                {
                    line.Append(", ");
                }

                line.Append(Quote(property.Name));
                line.Append(' ');
                line.Append(TypeReference(property.Type));
                line.Append(property.IsOptional ? " optional" : " required");
                line.Append(property.IsReadOnly ? " readonly" : " mutable");
            }

            line.Append(']');
            Line(line.ToString());
        }

        private void WriteFunction(string kind, IrFunction function)
        {
            Line("");
            currentFunctionId = function.Id;
            Line(
                $"{kind} {Quote(function.Id)} {TypeReference(function.ReturnType)} " +
                $"bb{function.EntryBlock.ToString(CultureInfo.InvariantCulture)} " +
                $"slots {function.Slots.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"blocks {function.Blocks.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"lifetime-regions {function.LifetimeRegions.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"exception-regions {function.ExceptionRegions.Count.ToString(CultureInfo.InvariantCulture)} {{"
            );

            foreach (IrLifetimeRegion region in function.LifetimeRegions.OrderBy(
                    static region => region.Id
                ))
            {
                string parent = region.ParentRegion is { } parentRegion
                    ? $"lr{parentRegion.ToString(CultureInfo.InvariantCulture)}"
                    : "none";
                Line(
                    $"  lifetime-region lr{region.Id.ToString(CultureInfo.InvariantCulture)} " +
                    $"parent {parent} " +
                    $"entry bb{region.EntryBlock.ToString(CultureInfo.InvariantCulture)}"
                );
            }

            foreach (IrExceptionRegion region in function.ExceptionRegions.OrderBy(
                    static region => region.Id
                ))
            {
                string parent = region.ParentRegion is { } parentRegion
                    ? $"er{parentRegion.ToString(CultureInfo.InvariantCulture)}"
                    : "none";
                string parentPart = region.ParentPart switch
                {
                    IrExceptionRegionPart.Protected => "protected",
                    IrExceptionRegionPart.Handler => "handler",
                    IrExceptionRegionPart.Cleanup => "cleanup",
                    null => "none",
                    _ => throw Failure("Exception-region parent part is invalid."),
                };
                string handler = region.Handler is null
                    ? "none"
                    : $"bb{region.Handler.EntryBlock.ToString(CultureInfo.InvariantCulture)} " +
                    $"%{region.Handler.ErrorSlot.ToString(CultureInfo.InvariantCulture)} " +
                    WriteBlocks(region.Handler.Blocks);
                string cleanup = region.Cleanup is null
                    ? "none"
                    : $"bb{region.Cleanup.EntryBlock.ToString(CultureInfo.InvariantCulture)} " +
                    WriteBlocks(region.Cleanup.Blocks);
                Line(
                    $"  exception-region er{region.Id.ToString(CultureInfo.InvariantCulture)} " +
                    $"parent {parent} parent-part {parentPart} " +
                    $"protected bb{region.Protected.EntryBlock.ToString(CultureInfo.InvariantCulture)} " +
                    $"{WriteBlocks(region.Protected.Blocks)} " +
                    $"handler {handler} cleanup {cleanup}"
                );
            }

            foreach (IrSlot slot in function.Slots.OrderBy(static slot => slot.Id))
            {
                Line(
                    $"  slot %{slot.Id.ToString(CultureInfo.InvariantCulture)} " +
                    $"{GetSlotKind(slot.Kind)} {TypeReference(slot.Type)} " +
                    $"{GetSlotMutability(slot.Mutability)} " +
                    $"region lr{slot.LifetimeRegion.ToString(CultureInfo.InvariantCulture)}"
                );
            }

            foreach (IrBasicBlock block in function.Blocks.OrderBy(static block => block.Id))
            {
                currentBlockId = block.Id;
                Line(
                    $"  block bb{block.Id.ToString(CultureInfo.InvariantCulture)} " +
                    $"region lr{block.LifetimeRegion.ToString(CultureInfo.InvariantCulture)} " +
                    $"instructions {block.Instructions.Count.ToString(CultureInfo.InvariantCulture)} {{"
                );

                foreach (IrInstruction instruction in block.Instructions)
                {
                    Line($"    ins {WriteInstruction(instruction)}");
                }

                Line($"    term {WriteTerminator(block.Terminator)}");
                Line("  }");
            }

            Line("}");
        }

        private string WriteInstruction(IrInstruction instruction)
        {
            string span = WriteSpan(instruction.Span);

            return instruction switch
            {
                IrInstruction.Constant value =>
                    $"constant {span} {Slot(value.Destination)} {TypeReference(value.Type)} " +
                    WriteConstant(value.Value),
                IrInstruction.Copy value =>
                    $"copy {span} {Slot(value.Destination)} {Slot(value.Source)}",
                IrInstruction.LoadGlobal value =>
                    $"load-global {span} {Slot(value.Destination)} {Quote(value.GlobalId)}",
                IrInstruction.StoreGlobal value =>
                    $"store-global {span} {Quote(value.GlobalId)} {Slot(value.Source)}",
                IrInstruction.Unary value =>
                    $"unary {span} {Slot(value.Destination)} {GetUnaryOperator(value.Operator)} " +
                    Slot(value.Operand),
                IrInstruction.Binary value =>
                    $"binary {span} {Slot(value.Destination)} {GetBinaryOperator(value.Operator)} " +
                    $"{Slot(value.Left)} {Slot(value.Right)}",
                IrInstruction.Convert value =>
                    $"convert {span} {Slot(value.Destination)} {Slot(value.Source)} " +
                    $"{TypeReference(value.TargetType)} {GetConversionKind(value.Kind)}",
                IrInstruction.Truthiness value =>
                    $"truthiness {span} {Slot(value.Destination)} {Slot(value.Source)}",
                IrInstruction.TypeTest value =>
                    $"type-test {span} {Slot(value.Destination)} {Slot(value.Source)} " +
                    TypeReference(value.TestedType),
                IrInstruction.IsNull value =>
                    $"is-null {span} {Slot(value.Destination)} {Slot(value.Source)}",
                IrInstruction.HasProperty value =>
                    $"has-property {span} {Slot(value.Destination)} {Slot(value.Target)} " +
                    Slot(value.Key),
                IrInstruction.CreateArray value =>
                    $"create-array {span} {Slot(value.Destination)} {TypeReference(value.Type)} " +
                    WriteSlots(value.Elements),
                IrInstruction.CreateObject value =>
                    $"create-object {span} {Slot(value.Destination)} {TypeReference(value.Type)} " +
                    WriteObjectValues(value.Properties),
                IrInstruction.GetProperty value =>
                    $"get-property {span} {Slot(value.Destination)} {Slot(value.Target)} " +
                    $"{Quote(value.Name)} {Boolean(value.IsOptional)} {Boolean(value.IsArrayLength)}",
                IrInstruction.SetProperty value =>
                    $"set-property {span} {Slot(value.Target)} {Quote(value.Name)} {Slot(value.Value)}",
                IrInstruction.RemoveProperty value =>
                    $"remove-property {span} {Slot(value.Target)} {Quote(value.Name)}",
                IrInstruction.GetElement value =>
                    $"get-element {span} {Slot(value.Destination)} {Slot(value.Target)} " +
                    $"{Slot(value.Index)} {Boolean(value.IsObjectAccess)} {Boolean(value.IsOptional)}",
                IrInstruction.SetElement value =>
                    $"set-element {span} {Slot(value.Target)} {Slot(value.Index)} " +
                    $"{Slot(value.Value)} {Boolean(value.IsObjectAccess)}",
                IrInstruction.RemoveElementProperty value =>
                    $"remove-element-property {span} {Slot(value.Target)} {Slot(value.Key)}",
                IrInstruction.ProviderCall value =>
                    $"provider-call {span} {OptionalSlot(value.Destination)} {Quote(value.FunctionId)} " +
                    $"{TypeReference(value.ReturnType)} {WriteSlots(value.Arguments)}",
                IrInstruction.UserCall value =>
                    $"user-call {span} {OptionalSlot(value.Destination)} {Quote(value.FunctionId)} " +
                    $"{TypeReference(value.ReturnType)} {WriteSlots(value.Arguments)}",
                _ => throw Failure($"Instruction '{instruction.GetType().Name}' is not supported."),
            };
        }

        private string WriteTerminator(IrTerminator terminator)
        {
            string span = WriteSpan(terminator.Span);

            return terminator switch
            {
                IrTerminator.Jump value =>
                    $"jump {span} bb{value.TargetBlock.ToString(CultureInfo.InvariantCulture)}",
                IrTerminator.Branch value =>
                    $"branch {span} {Slot(value.Condition)} " +
                    $"bb{value.TrueBlock.ToString(CultureInfo.InvariantCulture)} " +
                    $"bb{value.FalseBlock.ToString(CultureInfo.InvariantCulture)}",
                IrTerminator.Return value =>
                    $"return {span} {OptionalSlot(value.Value)}",
                IrTerminator.Throw value =>
                    $"throw {span} {Slot(value.Error)}",
                IrTerminator.Resume =>
                    $"resume {span}",
                _ => throw Failure($"Terminator '{terminator.GetType().Name}' is not supported."),
            };
        }

        private string WriteConstant(object? value)
        {
            return value switch
            {
                null => "null",
                bool boolean => $"bool {Boolean(boolean)}",
                long integer => $"int {integer.ToString(CultureInfo.InvariantCulture)}",
                double number => WriteFloat(number),
                string text => $"string {Quote(text)}",
                _ => throw Failure(
                    $"Constant runtime value '{value.GetType().FullName}' is not supported."
                ),
            };
        }

        private static string WriteFloat(double value)
        {
            if (double.IsNaN(value))
            {
                return "float nan";
            }

            if (double.IsPositiveInfinity(value))
            {
                return "float positive-infinity";
            }

            if (double.IsNegativeInfinity(value))
            {
                return "float negative-infinity";
            }

            if (BitConverter.DoubleToInt64Bits(value) == long.MinValue)
            {
                return "float negative-zero";
            }

            return $"float {value.ToString("R", CultureInfo.InvariantCulture)}";
        }

        private static string WriteSlots(IEnumerable<int> slots)
        {
            return $"[{string.Join(", ", slots.Select(Slot))}]";
        }

        private static string WriteBlocks(IEnumerable<int> blocks)
        {
            return $"[{string.Join(
                ", ",
                blocks.Order().Select(
                    static block => $"bb{block.ToString(CultureInfo.InvariantCulture)}"
                )
            )}]";
        }

        private static string WriteObjectValues(
            IEnumerable<IrInstruction.ObjectPropertyValue> properties
        )
        {
            return $"[{string.Join(
                ", ",
                properties.Select(
                    static property => $"{Quote(property.Name)}: {Slot(property.Value)}"
                )
            )}]";
        }

        private string TypeReference(TypeSymbol type)
        {
            return typeIds.TryGetValue(type, out int id)
                ? $"t{id.ToString(CultureInfo.InvariantCulture)}"
                : throw Failure($"Type '{type.DisplayName}' is missing from the type table.");
        }

        private MuIrSerializationException Failure(string message)
        {
            return new MuIrSerializationException(
                $"Function '{currentFunctionId}', block {currentBlockId}: {message}"
            );
        }

        private void Line(string value)
        {
            writer.Write(value);
            writer.Write('\n');
        }

        private static string GetCompilationMode(CompilationMode mode)
        {
            return mode switch
            {
                CompilationMode.Expression => "expression",
                CompilationMode.Program => "program",
                _ => throw new MuIrSerializationException(
                    $"Compilation mode '{mode}' is not supported."
                ),
            };
        }

        private static string GetIntrinsicType(TypeSymbol type)
        {
            return type.Kind switch
            {
                TypeKind.Bool => "bool",
                TypeKind.Int => "int",
                TypeKind.Float => "float",
                TypeKind.Number => "number",
                TypeKind.String => "string",
                TypeKind.Primitive => "primitive",
                TypeKind.ErrorValue => "error",
                TypeKind.Unknown => "unknown",
                TypeKind.Object => "object",
                TypeKind.Void => "void",
                TypeKind.Null => "null",
                _ => throw new MuIrSerializationException(
                    $"Type '{type.DisplayName}' is not supported."
                ),
            };
        }

        private static string GetSlotKind(IrSlotKind kind)
        {
            return kind switch
            {
                IrSlotKind.Parameter => "parameter",
                IrSlotKind.Local => "local",
                IrSlotKind.Temporary => "temporary",
                _ => throw new MuIrSerializationException(
                    $"Slot kind '{kind}' is not supported."
                ),
            };
        }

        private static string GetSlotMutability(IrSlotMutability mutability)
        {
            return mutability switch
            {
                IrSlotMutability.Mutable => "mutable",
                IrSlotMutability.ReadOnly => "readonly",
                _ => throw new MuIrSerializationException(
                    $"Slot mutability '{mutability}' is not supported."
                ),
            };
        }

        private static string GetUnaryOperator(IrUnaryOperator value)
        {
            return value switch
            {
                IrUnaryOperator.Identity => "identity",
                IrUnaryOperator.Negate => "negate",
                IrUnaryOperator.LogicalNot => "logical-not",
                IrUnaryOperator.BitwiseNot => "bitwise-not",
                _ => throw new MuIrSerializationException(
                    $"Unary operator '{value}' is not supported."
                ),
            };
        }

        private static string GetBinaryOperator(IrBinaryOperator value)
        {
            return value switch
            {
                IrBinaryOperator.Add => "add",
                IrBinaryOperator.Subtract => "subtract",
                IrBinaryOperator.Multiply => "multiply",
                IrBinaryOperator.Divide => "divide",
                IrBinaryOperator.Remainder => "remainder",
                IrBinaryOperator.LeftShift => "left-shift",
                IrBinaryOperator.RightShift => "right-shift",
                IrBinaryOperator.LessThan => "less-than",
                IrBinaryOperator.LessThanOrEqual => "less-than-or-equal",
                IrBinaryOperator.GreaterThan => "greater-than",
                IrBinaryOperator.GreaterThanOrEqual => "greater-than-or-equal",
                IrBinaryOperator.StructuralEqual => "structural-equal",
                IrBinaryOperator.StructuralNotEqual => "structural-not-equal",
                IrBinaryOperator.IdentityEqual => "identity-equal",
                IrBinaryOperator.IdentityNotEqual => "identity-not-equal",
                IrBinaryOperator.BitwiseAnd => "bitwise-and",
                IrBinaryOperator.BitwiseXor => "bitwise-xor",
                IrBinaryOperator.BitwiseOr => "bitwise-or",
                _ => throw new MuIrSerializationException(
                    $"Binary operator '{value}' is not supported."
                ),
            };
        }

        private static string GetConversionKind(IrConversionKind value)
        {
            return value switch
            {
                IrConversionKind.ValueConversion => "value",
                IrConversionKind.CheckedCast => "checked",
                _ => throw new MuIrSerializationException(
                    $"Conversion kind '{value}' is not supported."
                ),
            };
        }

        private static string Quote(string value)
        {
            StringBuilder builder = new ();
            builder.Append('"');

            foreach (Rune rune in value.EnumerateRunes())
            {
                switch (rune.Value)
                {
                    case '"':
                        builder.Append("\\\"");
                        break;

                    case '\\':
                        builder.Append("\\\\");
                        break;

                    case '\n':
                        builder.Append("\\n");
                        break;

                    case '\r':
                        builder.Append("\\r");
                        break;

                    case '\t':
                        builder.Append("\\t");
                        break;

                    case < 0x20:
                        builder.Append(CultureInfo.InvariantCulture, $"\\u{{{rune.Value:X}}}");
                        break;

                    default:
                        builder.Append(rune.ToString());
                        break;
                }
            }

            builder.Append('"');
            return builder.ToString();
        }

        private static string WriteSpan(TextSpan span)
        {
            return $"{span.Start.ToString(CultureInfo.InvariantCulture)} " +
                span.Length.ToString(CultureInfo.InvariantCulture);
        }

        private static string Slot(int id) => $"%{id.ToString(CultureInfo.InvariantCulture)}";

        private static string OptionalSlot(int? id) => id is null ? "none" : Slot(id.Value);

        private static string Boolean(bool value) => value ? "true" : "false";
    }
}
