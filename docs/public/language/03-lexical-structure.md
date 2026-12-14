# 3. Lexical structure

## 3.1. Whitespace

Whitespace separates tokens and otherwise has no semantic meaning.

Whitespace consists of spaces, horizontal tabs, carriage returns, and line feeds.

## 3.2. Comments

Comments are not supported. Character sequences commonly used to introduce comments MUST be tokenized according to the normal operator and punctuation rules or reported as invalid tokens.

> [!EXAMPLE]
> Consequently, this source does not contain a comment and produces a lexical or syntax error:
>
> ```mulang-invalid
> var value = 1; // not a comment
> ```

## 3.3. Identifiers

An identifier starts with a Unicode letter or underscore and continues with Unicode letters, decimal digits, or underscores.

Identifiers are case-sensitive.

An identifier that exactly matches a reserved keyword cannot be used as an identifier.

> [!EXAMPLE]
> For example, `value`, `Value`, and `valüe2` are distinct identifiers, while `return` cannot be used as an identifier.

## 3.4. Reserved keywords

The reserved keywords are:

- `as`
- `bool`
- `break`
- `catch`
- `continue`
- `else`
- `error`
- `false`
- `finally`
- `float`
- `for`
- `func`
- `has`
- `if`
- `infty`
- `int`
- `is`
- `nan`
- `null`
- `number`
- `object`
- `primitive`
- `return`
- `string`
- `throw`
- `true`
- `try`
- `type`
- `unknown`
- `var`
- `void`
- `while`

Host-defined function, global, type, and parameter names MUST NOT use reserved
keywords in the language version targeted by the environment.

> [!EARLIER]
> Language versions 1 and 1.1 treat `catch`, `error`,
> `finally`, `primitive`, `throw`, `try`, and `type` as identifiers. Version 1
> also treats `infty` and `nan` as identifiers. Each source identifier occurrence
> whose spelling is reserved in a later supported version produces a migration
> warning while remaining an identifier. A host schema targeting an earlier
> version may continue using those names.

## 3.5. Boolean literals

The boolean literals are `true` and `false`.

## 3.6. Null literal

The null literal is `null`.

`null` is a value but is not a denotable type.

## 3.7. Integer literals

A decimal integer literal is a non-empty sequence of decimal digits without a decimal separator or exponent.

Prefixed integer literals use the following case-insensitive prefixes:

- `0b` for base 2, followed by one or more digits from `0` through `1`;
- `0o` for base 8, followed by one or more digits from `0` through `7`;
- `0x` for base 16, followed by one or more digits from `0` through `9`, `a` through `f`, or `A` through `F`.

A prefix and its following alphanumeric sequence form one integer-literal token. A missing digit or a character outside the selected base is a lexical error.

Digit separators and non-decimal float literals are not supported.

In a position where a literal is permitted, an immediately preceding `+` or `-` token is part of the signed literal.

Whitespace between the sign and numeric token has no semantic meaning.

The complete signed value MUST be representable as a signed 64-bit integer. A value outside that range is a compile-time error.

> [!EXAMPLE]
> These expressions are valid integer literals:
>
> ```mulang
> 0
> 0b101010
> 0o52
> 0x2A
> -9223372036854775808
> -0x8000000000000000
> +42
> ```
>
> This literal produces a compile-time error because it is outside the `int` range:
>
> ```mulang-invalid
> 0x8000000000000000
> ```

> [!EARLIER]
> Language version 1 accepts only decimal integer literals
> and reports a complete prefixed token as unavailable syntax.

## 3.8. Float literals

A finite float literal consists of a numeric portion containing a decimal separator, an exponent, or both. In a position where a literal is permitted, an immediately preceding `+` or `-` token is part of the signed literal.

Float literals use `.` as the decimal separator and are independent of host culture.

The complete finite value MUST be representable as a finite IEEE 754 binary64 value. A numeric portion that overflows to infinity is a compile-time error.

The keyword literals `infty` and `nan` denote positive infinity and NaN. An immediately preceding `+` or `-` token is part of the literal under the same conditions as for finite numeric literals. `-infty` denotes negative infinity. Both signed forms of `nan` denote NaN without preserving a distinct sign.

Float values and operations use IEEE 754 binary64 semantics.

> [!EXAMPLE]
> These are `float` literals:
>
> ```mulang
> 1.0
> 6.022e23
> -infty
> nan
> ```

> [!EARLIER]
> Language version 1 treats `infty` and `nan` as
> identifiers, not floating-point literals.

## 3.9. String literals

String literals are delimited by double quotes.

The supported escape sequences are:

- `\"` for a double quote;
- `\\` for a backslash;
- `\n` for a line feed;
- `\r` for a carriage return;
- `\t` for a horizontal tab;
- `\0` for the null character;
- `\uXXXX` for a four-hex-digit Unicode code unit;
- `\UXXXXXXXX` for an eight-hex-digit Unicode scalar value.

Unicode escapes MUST NOT encode an unpaired surrogate or a value outside the Unicode scalar range.

An invalid escape sequence or unterminated string is a lexical error.

String values are sequences of Unicode scalar values and are compared ordinally.

> [!EXAMPLE]
> For example, this literal contains a line feed and the Unicode scalar value U+1F680:
>
> ```mulang
> "first\nsecond \U0001F680"
> ```

## 3.10. Binding and capability tokens

`%` explicitly selects a mutable local, parameter, or object-property binding.
It remains the binary remainder operator in expressions.

`$` explicitly selects a read-only local, parameter, or object-property binding
and is a postfix array type-capability token. `$[` is the single opening token
of a read-only array literal. Catch variables accept neither binding modifier.
At a declaration name, one modifier may appear before any optional-property
marker or type annotation; repetition and combinations are invalid.

`$[` is one token and MUST NOT be split into `$` followed by `[`.

`?` followed by `:` is always tokenized as two ordinary tokens. The selected
object-literal grammar determines whether that sequence is an optional legacy
initializer marker or an optional modifier followed by a type annotation.

> [!EXAMPLE]
> For example, this declaration uses a read-only array type and literal:
>
> ```mulang
> var values: int[]$ = $[1, 2, 3];
> ```

> [!EARLIER]
> Language version 1 rejects `$` and `$[` as unavailable
> syntax. Version 1.1 supports read-only locals and array syntax, but not the
> read-only object-property modifier.
> Versions 1, 1.1, and 1.2 reject `%` declaration modifiers and `$` parameter
> modifiers while retaining `%` as the remainder operator.
