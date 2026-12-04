# Command Quick Info preview

This document previews Quick Info for all 20 MuIR instructions, 5 terminators, 18 binary operators, 4 unary operators, 2 conversion kinds, and 8 known attributes. Each item is shown independently for review.

Argument numbering starts at 1 and follows serialized order after the command name. The two source-span integers are grouped into one argument of pseudo-type `span`. A list or a tagged constant also counts as one argument.

Span arguments show both components as `#1A #1B`. Constants use the same logical index for their tag and optional payload, displayed as `#NA #NB?`; the payload is omitted for null.

Attribute arguments describe the payload inside braces, excluding the target selector. Their numbering also starts at 1.

Pseudo-types describe serialized operands, not the types of values stored in slots.

| Pseudo-type | Meaning |
|---|---|
| `span` | A source range encoded as two non-negative integers: start offset and length. |
| `integer` | A non-negative integer. |
| `boolean` | A Boolean flag encoded as `true` or `false`. |
| `string` | A quoted string. |
| `slot` | A reference to a slot in the current function. |
| `block` | A reference to a basic block in the current function. |
| `type` | A reference to an entry in the type table. |
| `constant` | A constant encoded as `null`, or as a type tag and its Boolean, integer, floating-point, or string payload. |
| `unary-operator` | A unary operator token. |
| `binary-operator` | A binary operator token. |
| `conversion-kind` | A conversion token: `value` or `checked`. |
| `[slot]` | An ordered, bracketed list of slot references. |
| `[string: slot]` | A bracketed list of quoted property names paired with value-slot references. |
| `integer...` | A sequence of integers, written without brackets in a source line map. |
| `[string]` | A bracketed list of quoted strings. |
| `slot \| none` | A slot reference, or the literal `none` when no value is produced or returned. |

## Instructions

### constant

*(instruction)* `constant`

Loads a constant value into a slot.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `destination: slot` - Slot receiving the constant.
- `#3` - `type: type` - Static type of the constant.
- `#4A #4B?` - `value: constant` - Constant value with its runtime representation.

---

### copy

*(instruction)* `copy`

Copies a value between slots.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `destination: slot` - Slot receiving the value.
- `#3` - `source: slot` - Slot providing the value.

---

### load-global

*(instruction)* `load-global`

Loads a provider global into a slot.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `destination: slot` - Slot receiving the global value.
- `#3` - `globalId: string` - Provider identifier of the global.

---

### unary

*(instruction)* `unary`

Applies a unary operation.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `destination: slot` - Slot receiving the result.
- `#3` - `operator: unary-operator` - Unary operation to apply.
- `#4` - `operand: slot` - Slot containing the operand.

---

### binary

*(instruction)* `binary`

Applies a binary operation.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `destination: slot` - Slot receiving the result.
- `#3` - `operator: binary-operator` - Binary operation to apply.
- `#4` - `left: slot` - Slot containing the left operand.
- `#5` - `right: slot` - Slot containing the right operand.

---

### convert

*(instruction)* `convert`

Converts a value to another type.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `destination: slot` - Slot receiving the converted value.
- `#3` - `source: slot` - Slot containing the value to convert.
- `#4` - `targetType: type` - Type to convert to.
- `#5` - `kind: conversion-kind` - Conversion mode.

---

### truthiness

*(instruction)* `truthiness`

Converts a value to its Boolean truthiness result.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `destination: slot` - Slot receiving the Boolean result.
- `#3` - `source: slot` - Slot containing the value to evaluate.

---

### type-test

*(instruction)* `type-test`

Tests whether a value conforms to a type.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `destination: slot` - Slot receiving the Boolean result.
- `#3` - `source: slot` - Slot containing the value to test.
- `#4` - `testedType: type` - Type to test against.

---

### is-null

*(instruction)* `is-null`

Tests whether a value is null.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `destination: slot` - Slot receiving the Boolean result.
- `#3` - `source: slot` - Slot containing the value to test.

---

### has-property

*(instruction)* `has-property`

Tests whether an object contains a property.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `destination: slot` - Slot receiving the Boolean result.
- `#3` - `target: slot` - Slot containing the object.
- `#4` - `key: slot` - Slot containing the property name.

---

### create-array

*(instruction)* `create-array`

Creates an array from element values.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `destination: slot` - Slot receiving the array.
- `#3` - `type: type` - Array type of the result.
- `#4` - `elements: [slot]` - Slots containing the elements, in order.

---

### create-object

*(instruction)* `create-object`

Creates an object from named property values.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `destination: slot` - Slot receiving the object.
- `#3` - `type: type` - Structured object type of the result.
- `#4` - `properties: [string: slot]` - Property names paired with slots containing their values.

---

### get-property

*(instruction)* `get-property`

Reads a named property or an array's length.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `destination: slot` - Slot receiving the property value.
- `#3` - `target: slot` - Slot containing the target object or array.
- `#4` - `name: string` - Name of the property to read.
- `#5` - `isOptional: boolean` - Whether a null target produces null.
- `#6` - `isArrayLength: boolean` - Whether the access reads an array's length.

---

### set-property

*(instruction)* `set-property`

Writes a named object property.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `target: slot` - Slot containing the target object.
- `#3` - `name: string` - Name of the property to write.
- `#4` - `value: slot` - Slot containing the value to assign.

---

### remove-property

*(instruction)* `remove-property`

Removes a named object property.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `target: slot` - Slot containing the target object.
- `#3` - `name: string` - Name of the property to remove.

---

### get-element

*(instruction)* `get-element`

Reads an array element or a dynamically named object property.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `destination: slot` - Slot receiving the value.
- `#3` - `target: slot` - Slot containing the target array or object.
- `#4` - `index: slot` - Slot containing the array index or property name.
- `#5` - `isObjectAccess: boolean` - Whether the target is an object rather than an array.
- `#6` - `isOptional: boolean` - Whether a null target produces null.

---

### set-element

*(instruction)* `set-element`

Writes an array element or a dynamically named object property.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `target: slot` - Slot containing the target array or object.
- `#3` - `index: slot` - Slot containing the array index or property name.
- `#4` - `value: slot` - Slot containing the value to assign.
- `#5` - `isObjectAccess: boolean` - Whether the target is an object rather than an array.

---

### remove-element-property

*(instruction)* `remove-element-property`

Removes a dynamically named object property.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `target: slot` - Slot containing the target object.
- `#3` - `key: slot` - Slot containing the name of the property to remove.

---

### provider-call

*(instruction)* `provider-call`

Invokes a provider function.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `destination: slot | none` - Slot receiving the result, or `none` for a void call.
- `#3` - `functionId: string` - Provider identifier of the function to invoke.
- `#4` - `returnType: type` - Declared return type of the function.
- `#5` - `arguments: [slot]` - Slots containing the argument values, in parameter order.

---

### user-call

*(instruction)* `user-call`

Invokes a user-defined function.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `destination: slot | none` - Slot receiving the result, or `none` for a void call.
- `#3` - `functionId: string` - Identifier of the user-defined function to invoke.
- `#4` - `returnType: type` - Declared return type of the function.
- `#5` - `arguments: [slot]` - Slots containing the argument values, in parameter order.

## Terminators

### jump

*(terminator)* `jump`

Transfers control unconditionally to another block.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `target: block` - Block to transfer control to.

---

### branch

*(terminator)* `branch`

Transfers control according to a Boolean condition.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `condition: slot` - Slot containing the Boolean condition.
- `#3` - `trueTarget: block` - Block selected when the condition is true.
- `#4` - `falseTarget: block` - Block selected when the condition is false.

---

### return

*(terminator)* `return`

Returns from the current function.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `value: slot | none` - Slot containing the returned value, or `none` for a void return.

---

### throw

*(terminator)* `throw`

Propagates an error value.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
- `#2` - `error: slot` - Slot containing the error to propagate.

---

### resume

*(terminator)* `resume`

Resumes the pending control-flow completion from the active cleanup.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.

## Binary operators

### add

*(binary operator)* `add`

Adds the operands.

---

### subtract

*(binary operator)* `subtract`

Subtracts the right operand from the left operand.

---

### multiply

*(binary operator)* `multiply`

Multiplies the operands.

---

### divide

*(binary operator)* `divide`

Divides the left operand by the right operand.

---

### remainder

*(binary operator)* `remainder`

Computes the remainder of dividing the left operand by the right operand.

---

### left-shift

*(binary operator)* `left-shift`

Shifts the bits of the left operand left by the right operand.

---

### right-shift

*(binary operator)* `right-shift`

Shifts the bits of the left operand right by the right operand.

---

### less-than

*(binary operator)* `less-than`

Tests whether the left operand is less than the right operand.

---

### less-than-or-equal

*(binary operator)* `less-than-or-equal`

Tests whether the left operand is less than or equal to the right operand.

---

### greater-than

*(binary operator)* `greater-than`

Tests whether the left operand is greater than the right operand.

---

### greater-than-or-equal

*(binary operator)* `greater-than-or-equal`

Tests whether the left operand is greater than or equal to the right operand.

---

### structural-equal

*(binary operator)* `structural-equal`

Tests whether the operands are structurally equal.

---

### structural-not-equal

*(binary operator)* `structural-not-equal`

Tests whether the operands are not structurally equal.

---

### identity-equal

*(binary operator)* `identity-equal`

Tests whether the operands are equal by identity.

---

### identity-not-equal

*(binary operator)* `identity-not-equal`

Tests whether the operands are not equal by identity.

---

### bitwise-and

*(binary operator)* `bitwise-and`

Computes the bitwise AND of the operands.

---

### bitwise-xor

*(binary operator)* `bitwise-xor`

Computes the bitwise exclusive OR of the operands.

---

### bitwise-or

*(binary operator)* `bitwise-or`

Computes the bitwise OR of the operands.

## Unary operators

### identity

*(unary operator)* `identity`

Returns the operand unchanged.

---

### negate

*(unary operator)* `negate`

Negates a numeric operand.

---

### logical-not

*(unary operator)* `logical-not`

Applies logical negation to a Boolean operand.

---

### bitwise-not

*(unary operator)* `bitwise-not`

Inverts each bit of an integer operand.

## Conversion kinds

### value

*(conversion kind)* `value`

Applies an implicit, contextual, or compiler-required value conversion.

---

### checked

*(conversion kind)* `checked`

Checks runtime conformance to the target type and raises an error if the value does not conform.

## Attributes

### source-document

*(attribute)* `source-document`

Identifies the original source document.

**Arguments**
- `#1` - `uri: string` - Absolute URI of the source document.

---

### source-line-map

*(attribute)* `source-line-map`

Maps source offsets to source lines.

**Arguments**
- `#1` - `sourceLength: integer` - Length of the source in Unicode scalar values.
- `#2` - `lineCount: integer` - Number of source lines.
- `#3...` - `lineStarts: integer...` - Line-start offsets, beginning with zero, written without brackets.

---

### provider-global-name

*(attribute)* `provider-global-name`

Associates a provider global identifier with its source name.

**Arguments**
- `#1` - `providerId: string` - Provider identifier of the global.
- `#2` - `sourceName: string` - Name used in MuLang source.

---

### provider-function-name

*(attribute)* `provider-function-name`

Associates a provider function identifier with its source name.

**Arguments**
- `#1` - `providerId: string` - Provider identifier of the function.
- `#2` - `sourceName: string` - Name used in MuLang source.

---

### source-name

*(attribute)* `source-name`

Records the source name of a function or slot.

**Arguments**
- `#1` - `name: string` - Source name displayed for the target.

---

### qualified-source-name

*(attribute)* `qualified-source-name`

Records the qualified source name of a function.

**Arguments**
- `#1` - `name: string` - Qualified name used in MuLang source.

---

### declaration-span

*(attribute)* `declaration-span`

Records the source range of a function or slot declaration.

**Arguments**
- `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.

---

### source-type-names

*(attribute)* `source-type-names`

Records source aliases for a structured type.

**Arguments**
- `#1` - `count: integer` - Number of source type names.
- `#2` - `names: [string]` - Distinct source type names, sorted in ordinal order.
