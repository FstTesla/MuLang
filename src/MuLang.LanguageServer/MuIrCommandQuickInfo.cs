using MuLang.Compiler;

namespace MuLang.LanguageServer;

internal static class MuIrCommandQuickInfo
{
    public static EditorHoverItem Instruction(string name)
    {
        (string Description, IReadOnlyList<EditorHoverArgument> Arguments) documentation = name switch
        {
            "constant" => (
                "Loads a constant value into a slot.",
                [
                    Argument("destination", "slot", "Slot receiving the constant."),
                    Argument("type", "type", "Static type of the constant."),
                    Argument("value", "constant", "Constant value with its runtime representation."),
                ]
            ),
            "copy" => (
                "Copies a value between slots.",
                [
                    Argument("destination", "slot", "Slot receiving the value."),
                    Argument("source", "slot", "Slot providing the value."),
                ]
            ),
            "load-global" => (
                "Loads a provider global into a slot.",
                [
                    Argument("destination", "slot", "Slot receiving the global value."),
                    Argument("globalId", "string", "Provider identifier of the global."),
                ]
            ),
            "store-global" => (
                "Rebinds a host-declared mutable global in the current execution.",
                [
                    Argument("globalId", "string", "Provider identifier of the mutable global."),
                    Argument("source", "slot", "Slot containing the value to assign."),
                ]
            ),
            "unary" => (
                "Applies a unary operation.",
                [
                    Argument("destination", "slot", "Slot receiving the result."),
                    Argument("operator", "unary-operator", "Unary operation to apply."),
                    Argument("operand", "slot", "Slot containing the operand."),
                ]
            ),
            "binary" => (
                "Applies a binary operation.",
                [
                    Argument("destination", "slot", "Slot receiving the result."),
                    Argument("operator", "binary-operator", "Binary operation to apply."),
                    Argument("left", "slot", "Slot containing the left operand."),
                    Argument("right", "slot", "Slot containing the right operand."),
                ]
            ),
            "convert" => (
                "Converts a value to another type.",
                [
                    Argument("destination", "slot", "Slot receiving the converted value."),
                    Argument("source", "slot", "Slot containing the value to convert."),
                    Argument("targetType", "type", "Type to convert to."),
                    Argument("kind", "conversion-kind", "Conversion mode."),
                ]
            ),
            "truthiness" => (
                "Converts a value to its Boolean truthiness result.",
                [
                    Argument("destination", "slot", "Slot receiving the Boolean result."),
                    Argument("source", "slot", "Slot containing the value to evaluate."),
                ]
            ),
            "type-test" => (
                "Tests whether a value conforms to a type.",
                [
                    Argument("destination", "slot", "Slot receiving the Boolean result."),
                    Argument("source", "slot", "Slot containing the value to test."),
                    Argument("testedType", "type", "Type to test against."),
                ]
            ),
            "is-null" => (
                "Tests whether a value is null.",
                [
                    Argument("destination", "slot", "Slot receiving the Boolean result."),
                    Argument("source", "slot", "Slot containing the value to test."),
                ]
            ),
            "has-item" => (
                "Tests whether an object contains a property.",
                [
                    Argument("destination", "slot", "Slot receiving the Boolean result."),
                    Argument("target", "slot", "Slot containing the object."),
                    ItemKey("Static property name, or slot containing the property name."),
                ]
            ),
            "length" => (
                "Reads the length of a string or array.",
                [
                    Argument("destination", "slot", "Slot receiving the length."),
                    Argument("source", "slot", "Slot containing the string or array."),
                ]
            ),
            "has-property" => (
                "Tests whether an object contains a property. Available only in MuIR formats 1 and 2.",
                [
                    Argument("destination", "slot", "Slot receiving the Boolean result."),
                    Argument("target", "slot", "Slot containing the object."),
                    Argument("key", "slot", "Slot containing the property name."),
                ]
            ),
            "create-array" => (
                "Creates an array from element values.",
                [
                    Argument("destination", "slot", "Slot receiving the array."),
                    Argument("type", "type", "Array type of the result."),
                    Argument("elements", "[slot]", "Slots containing the elements, in order."),
                ]
            ),
            "create-object" => (
                "Creates an object from named property values.",
                [
                    Argument("destination", "slot", "Slot receiving the object."),
                    Argument("type", "type", "Structured object type of the result."),
                    Argument("properties", "[string: slot]", "Property names paired with slots containing their values."),
                ]
            ),
            "get-item" => (
                "Reads an array element or object property.",
                [
                    Argument("destination", "slot", "Slot receiving the value."),
                    Argument("target", "slot", "Slot containing the target array or object."),
                    ItemKey("Static property name, or slot containing the array index or property name."),
                ]
            ),
            "set-item" => (
                "Writes an array element or object property.",
                [
                    Argument("target", "slot", "Slot containing the target array or object."),
                    ItemKey("Static property name, or slot containing the array index or property name."),
                    Argument("value", "slot", "Slot containing the value to assign."),
                ]
            ),
            "remove-item" => (
                "Removes an object property.",
                [
                    Argument("target", "slot", "Slot containing the target object."),
                    ItemKey("Static property name, or slot containing the property name."),
                ]
            ),
            "get-property" => (
                "Reads a named property or an array's length. Available only in MuIR formats 1 and 2.",
                [
                    Argument("destination", "slot", "Slot receiving the property value."),
                    Argument("target", "slot", "Slot containing the target object or array."),
                    Argument("name", "string", "Name of the property to read."),
                    Argument("isOptional", "boolean", "Whether a null target produces null."),
                    Argument("isArrayLength", "boolean", "Whether the access reads an array's length."),
                ]
            ),
            "set-property" => (
                "Writes a named object property. Available only in MuIR formats 1 and 2.",
                [
                    Argument("target", "slot", "Slot containing the target object."),
                    Argument("name", "string", "Name of the property to write."),
                    Argument("value", "slot", "Slot containing the value to assign."),
                ]
            ),
            "remove-property" => (
                "Removes a named object property. Available only in MuIR formats 1 and 2.",
                [
                    Argument("target", "slot", "Slot containing the target object."),
                    Argument("name", "string", "Name of the property to remove."),
                ]
            ),
            "get-element" => (
                "Reads an array element or a dynamically named object property. Available only in MuIR formats 1 and 2.",
                [
                    Argument("destination", "slot", "Slot receiving the value."),
                    Argument("target", "slot", "Slot containing the target array or object."),
                    Argument("index", "slot", "Slot containing the array index or property name."),
                    Argument("isObjectAccess", "boolean", "Whether the target is an object rather than an array."),
                    Argument("isOptional", "boolean", "Whether a null target produces null."),
                ]
            ),
            "set-element" => (
                "Writes an array element or a dynamically named object property. Available only in MuIR formats 1 and 2.",
                [
                    Argument("target", "slot", "Slot containing the target array or object."),
                    Argument("index", "slot", "Slot containing the array index or property name."),
                    Argument("value", "slot", "Slot containing the value to assign."),
                    Argument("isObjectAccess", "boolean", "Whether the target is an object rather than an array."),
                ]
            ),
            "remove-element-property" => (
                "Removes a dynamically named object property. Available only in MuIR formats 1 and 2.",
                [
                    Argument("target", "slot", "Slot containing the target object."),
                    Argument("key", "slot", "Slot containing the name of the property to remove."),
                ]
            ),
            "provider-call" => (
                "Invokes a provider function.",
                [
                    OptionalSlot("destination", "Slot receiving the result", "call"),
                    Argument("functionId", "string", "Provider identifier of the function to invoke."),
                    Argument("returnType", "type", "Declared return type of the function."),
                    Argument("arguments", "[slot]", "Slots containing the argument values, in parameter order."),
                ]
            ),
            "user-call" => (
                "Invokes a user-defined function.",
                [
                    OptionalSlot("destination", "Slot receiving the result", "call"),
                    Argument("functionId", "string", "Identifier of the user-defined function to invoke."),
                    Argument("returnType", "type", "Declared return type of the function."),
                    Argument("arguments", "[slot]", "Slots containing the argument values, in parameter order."),
                ]
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

        return Command("instruction", name, documentation.Description, documentation.Arguments);
    }

    public static EditorHoverItem Terminator(string name)
    {
        (string Description, IReadOnlyList<EditorHoverArgument> Arguments) documentation = name switch
        {
            "jump" => (
                "Transfers control unconditionally to another block.",
                [ Argument("target", "block", "Block to transfer control to.") ]
            ),
            "branch" => (
                "Transfers control according to a Boolean condition.",
                [
                    Argument("condition", "slot", "Slot containing the Boolean condition."),
                    Argument("trueTarget", "block", "Block selected when the condition is true."),
                    Argument("falseTarget", "block", "Block selected when the condition is false."),
                ]
            ),
            "return" => (
                "Returns from the current function.",
                [ OptionalSlot("value", "Slot containing the returned value", "return") ]
            ),
            "throw" => (
                "Propagates an error value.",
                [ Argument("error", "slot", "Slot containing the error to propagate.") ]
            ),
            "resume" => (
                "Resumes the pending control-flow completion from the active cleanup.",
                [ ]
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

        return Command("terminator", name, documentation.Description, documentation.Arguments);
    }

    public static EditorHoverItem? Attribute(string name)
    {
        (string Description, IReadOnlyList<EditorHoverArgument> Arguments)? documentation = name switch
        {
            "source-document" => (
                "Identifies the original source document.",
                [ Argument("uri", "string", "Absolute URI of the source document.") ]
            ),
            "source-line-map" => (
                "Maps source offsets to source lines.",
                [
                    Argument("sourceLength", "integer", "Length of the source in Unicode scalar values."),
                    Argument("lineCount", "integer", "Number of source lines."),
                    Argument("lineStarts", "integer...", "Line-start offsets, beginning with zero, written without brackets."),
                ]
            ),
            "provider-global-name" => (
                "Associates a provider global identifier with its source name.",
                [
                    Argument("providerId", "string", "Provider identifier of the global."),
                    Argument("sourceName", "string", "Name used in MuLang source."),
                ]
            ),
            "provider-function-name" => (
                "Associates a provider function identifier with its source name.",
                [
                    Argument("providerId", "string", "Provider identifier of the function."),
                    Argument("sourceName", "string", "Name used in MuLang source."),
                ]
            ),
            "source-name" => (
                "Records the source name of a function or slot.",
                [ Argument("name", "string", "Source name displayed for the target.") ]
            ),
            "qualified-source-name" => (
                "Records the qualified source name of a function.",
                [ Argument("name", "string", "Qualified name used in MuLang source.") ]
            ),
            "declaration-span" => (
                "Records the source range of a function or slot declaration.",
                [ Argument("sourceSpan", "span", "Source range, encoded as start offset and length.") ]
            ),
            "source-type-names" => (
                "Records source aliases for a structured type.",
                [
                    Argument("count", "integer", "Number of source type names."),
                    Argument("names", "[string]", "Distinct source type names, sorted in ordinal order."),
                ]
            ),
            _ => null,
        };

        return documentation is { } value
            ? Item("attribute", name, SemanticHoverPartKind.Keyword, value.Description) with
            {
                Arguments = value.Arguments,
            }
            : null;
    }

    public static EditorHoverItem BinaryOperator(string name) => Item(
        "binary operator",
        name,
        SemanticHoverPartKind.Operator,
        name switch
        {
            "add" => "Adds the operands.",
            "subtract" => "Subtracts the right operand from the left operand.",
            "multiply" => "Multiplies the operands.",
            "divide" => "Divides the left operand by the right operand.",
            "remainder" => "Computes the remainder of dividing the left operand by the right operand.",
            "left-shift" => "Shifts the bits of the left operand left by the right operand.",
            "right-shift" => "Shifts the bits of the left operand right by the right operand.",
            "less-than" => "Tests whether the left operand is less than the right operand.",
            "less-than-or-equal" => "Tests whether the left operand is less than or equal to the right operand.",
            "greater-than" => "Tests whether the left operand is greater than the right operand.",
            "greater-than-or-equal" => "Tests whether the left operand is greater than or equal to the right operand.",
            "structural-equal" => "Tests whether the operands are structurally equal.",
            "structural-not-equal" => "Tests whether the operands are not structurally equal.",
            "identity-equal" => "Tests whether the operands are equal by identity.",
            "identity-not-equal" => "Tests whether the operands are not equal by identity.",
            "bitwise-and" => "Computes the bitwise AND of the operands.",
            "bitwise-xor" => "Computes the bitwise exclusive OR of the operands.",
            "bitwise-or" => "Computes the bitwise OR of the operands.",
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        }
    );

    public static EditorHoverItem UnaryOperator(string name) => Item(
        "unary operator",
        name,
        SemanticHoverPartKind.Operator,
        name switch
        {
            "identity" => "Returns the operand unchanged. Available only in MuIR formats 1 and 2.",
            "negate" => "Negates a numeric operand.",
            "logical-not" => "Applies logical negation to a Boolean operand.",
            "bitwise-not" => "Inverts each bit of an integer operand.",
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        }
    );

    public static EditorHoverItem ConversionKind(string name) => Item(
        "conversion kind",
        name,
        SemanticHoverPartKind.Keyword,
        name switch
        {
            "value" => "Applies an implicit, contextual, or compiler-required value conversion.",
            "checked" => "Checks runtime conformance to the target type and raises an error if the value does not conform.",
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        }
    );

    private static EditorHoverItem Command(
        string category,
        string name,
        string description,
        IReadOnlyList<EditorHoverArgument> arguments
    ) => Item(category, name, SemanticHoverPartKind.Keyword, description) with
    {
        Arguments =
        [
            Argument("sourceSpan", "span", "Source range, encoded as start offset and length."),
            .. arguments,
        ],
    };

    private static EditorHoverItem Item(
        string category,
        string name,
        SemanticHoverPartKind kind,
        string description
    ) => new (category, [ new EditorHoverPart(kind, name) ])
    {
        Description = [ new EditorHoverPart(SemanticHoverPartKind.Text, description) ],
    };

    private static EditorHoverArgument Argument(string name, string type, string description) =>
        new (name, type, [ new EditorHoverPart(SemanticHoverPartKind.Text, description) ]);

    private static EditorHoverArgument ItemKey(string description) =>
        Argument("key", "string | slot", description);

    private static EditorHoverArgument OptionalSlot(string name, string description, string operation) =>
        new (
            name,
            "slot | none",
            [
                new EditorHoverPart(SemanticHoverPartKind.Text, $"{description}, or "),
                new EditorHoverPart(SemanticHoverPartKind.Keyword, "none"),
                new EditorHoverPart(SemanticHoverPartKind.Text, $" for a void {operation}."),
            ]
        );
}
