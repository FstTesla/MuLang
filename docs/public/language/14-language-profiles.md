# 14. Language profiles

Every compilation MUST select a language profile independently from its static environment and compilation mode. The selected settings remain fixed for that compilation and its execution.

A language profile selects:

- a language version;
- whether user-defined functions are enabled;
- whether user-defined object types are enabled;
- whether recursion is enabled;
- which loop forms are enabled;
- whether calls to host-provided functions are enabled;
- the available open-object operations;
- the available mutation operations;
- whether explicit multi-level loop control is enabled;
- whether trailing commas are enabled;
- whether compile-time constant evaluation is enabled;
- whether source-level exception handling is enabled;
- the object-literal property grammar;
- the condition semantics;
- the default binding mutability of locals;
- the permitted forms of variable shadowing.

Unknown settings and unsupported language versions MUST be rejected. A setting whose prerequisite is disabled remains dormant rather than making the profile invalid.

The standard profile enables user-defined functions, user-defined object
types, source-level exception handling, recursion, both loop kinds, calls to
host-provided functions, open objects, every mutation kind, explicit
loop-control levels, trailing commas, and compile-time constant evaluation.
It selects the full object-literal property grammar, uses strict Boolean
conditions, defaults unmodified locals to mutable, and prohibits variable shadowing.

Declaration ordering and terminators, reserved keywords, literal forms, and
the availability of intrinsic types and properties are determined by the language version,
not additional feature flags. The relevant syntax and type rules are defined
in the preceding sections.

`LanguageProfiles.Latest`, the default profile builder, the default environment
builder, [standard-library selection](../standard-library/index.md#explicit-composition),
and editor defaults select version 1.3. Hosts targeting an earlier version
MUST select matching environment and profile versions. When using the standard
library, the selection must target that same version.

> [!EARLIER]
> Earlier standard profiles differ as follows; settings
> not listed retain the standard values described above.
> All earlier versions lack the intrinsic string [`length`](08-expressions.md#851-intrinsic-length)
> property. Array `length` is available in every version.
>
> | Version | Differences from the current standard profile and language rules |
> |---|---|
> | 1.2 | Type declarations require `;` and precede every function declaration. `%` declaration modifiers and both parameter modifiers are unavailable; locals default to mutable and parameters remain read-only. |
> | 1.1 | Source-declared and inline object types and exception handling are unavailable; their settings are disabled. The object-literal grammar is `Legacy`, and `primitive` and `error` are unavailable. |
> | 1 | The same restrictions as version 1.1, with no read-only syntax, prefixed integer literals, or `infty` and `nan` literals. |
>
> Earlier targets retain the identifier spellings specified in
> [Section 3.4](03-lexical-structure.md#34-reserved-keywords), with migration
> warnings where a later supported target reserves them.
>
> For example, this expression is valid in the standard profile but rejected
> as unavailable syntax in language version 1:
>
> ```mulang-invalid
> $[1, 2]
> ```

## 14.1. User-defined functions and recursion

The language semantics of user-defined functions are defined in [Section 7](07-user-defined-functions.md).

When user-defined functions are disabled, a function declaration and a call resolved to a user-defined function are compile-time errors. Calls to host-provided functions remain independently configurable.

When recursion is disabled, no user-defined function may call itself directly or participate in a cycle of calls among user-defined functions.

Calls to host-provided functions do not create recursion among user-defined functions. The recursion setting is dormant when user-defined functions are disabled.

> [!EXAMPLE]
> When recursion is disabled, this declaration produces a compile-time error:
>
> ```mulang-invalid
> func recurse(): int {
>     return recurse();
> }
> ```

## 14.2. Loops and loop control

The profile independently permits `while` statements and `for` statements.

When a loop form is disabled, use of that loop form is a compile-time error.

When explicit multi-level loop control is disabled, a numeric level written on `break` or `continue` is a compile-time error, including level `1`. Plain `break;` and `continue;` remain available within enabled loops.

The multi-level loop-control setting is dormant when both loop forms are disabled.

> [!EXAMPLE]
> When explicit multi-level loop control is disabled, `break;` remains valid but the explicit level in this loop produces a compile-time error:
>
> ```mulang-invalid
> while (true) {
>     break 1;
> }
> ```

## 14.3. Host-provided function calls

When calls to host-provided functions are disabled, a call resolved to such a function is a compile-time error.

Host-provided function declarations remain valid in the static environment and need not be used by the source program.

> [!EXAMPLE]
> Given a host function `log(int): void`, this statement is rejected when host-provided calls are disabled:
>
> ```mulang-invalid
> log(1);
> ```

## 14.4. Open objects

The open-objects setting has three ordered capability levels:

| Capability | Disabled | Property existence | Enabled |
|---|---|---|---|
| `has` with a literal key naming a known property of a closed structured type | Yes | Yes | Yes |
| Dynamic `has` tests | No | Yes | Yes |
| `@{ ... }` literals | No | No | Yes |
| Host-declared open structured types | No | No | Yes |
| Dynamic member and element access | No | No | Yes |
| Dynamic property assignment and removal | No | No | Yes |

The property-existence setting permits `has` with a computed key on a closed structured type and permits `has` on the generic `object` type. It does not permit reading the selected property value.

The disabled and property-existence settings reject a static environment containing an open structured type, including an unused type.

The generic `object` type remains a valid abstract supertype under every setting. When open objects are disabled, it exposes no dynamic operations. Under the property-existence setting, it exposes only `has`.

In every setting, `object` remains valid for assignment, argument passing, return values, arrays and properties, equality, identity equality, `is`, and `as`.

Closed structured types and their statically known properties remain available under every setting.

> [!EXAMPLE]
> Under the property-existence setting, this expression may be valid for `item: object`:
>
> ```mulang
> item has "name"
> ```
>
> The corresponding value read remains unavailable:
>
> ```mulang-invalid
> item["name"]
> ```

## 14.5. Mutations

The profile independently controls:

- assignment to object properties;
- assignment to array elements;
- property removal.

Property removal does not depend on object-property assignment.

Mutation restrictions apply regardless of whether a value originated from a literal, global, parameter, property, array element, or function result.

Binding rebinding is separate from these flags. Mutable locals, parameters, and
host-declared globals do not require a mutation flag; content mutations remain
subject to the appropriate flag and value capability.

> [!EXAMPLE]
> When array-element assignment is disabled, this statement produces a compile-time error even though the array originated from a mutable literal:
>
> ```mulang-invalid
> var values = [1];
> values[0] = 2;
> ```

## 14.6. Trailing commas

When trailing commas are disabled, a trailing comma is a compile-time error in array, closed-object, and open-object literals.

Trailing commas in argument and parameter lists are always invalid.

> [!EXAMPLE]
> When trailing commas are enabled, this literal is valid:
>
> ```mulang
> [1, 2,]
> ```
>
> The call `log(1, 2,)` remains invalid in every profile.

## 14.7. Shadowing

A duplicate declaration in the same scope is invalid under every shadowing policy.

Nested-scope shadowing permits a declaration in a nested lexical scope to shadow an enclosing local variable or function parameter. It does not permit shadowing a global.

Global shadowing permits locals and function parameters to shadow globals. It does not permit shadowing enclosing locals or parameters.

The two permissions MAY be combined. When neither is selected, both forms of shadowing are prohibited.

> [!EXAMPLE]
> When nested-scope shadowing is enabled, this program is valid:
>
> ```mulang
> var value = 1;
> {
>     var value = 2;
> }
> return value;
> ```

## 14.8. Conditions

Under strict Boolean semantics, `if`, `while`, `for`, and conditional-expression conditions MUST have type `bool`. The operands of `!`, `&&`, and `||` MUST also have type `bool`.

Under truthiness semantics, every non-void type is accepted in those contexts and its value is normalized to `bool` as follows:

| Value | Boolean result |
|---|---|
| `null` | `false` |
| `false` | `false` |
| `int` zero | `false` |
| `float` positive zero, negative zero, or NaN | `false` |
| empty `string` | `false` |
| every other supported value | `true` |

A value with static type `number` is interpreted according to its concrete `int` or `float` representation. A value with static type `unknown` or `unknown?` is interpreted according to its concrete value. Every non-null object and array is truthy, including an empty value.

Truthiness is contextual. It does not add an implicit conversion to `bool`, a source-level Boolean cast, flow-sensitive narrowing, or changes to equality and identity. `void` remains invalid. A value that cannot be represented by any supported MuLang type produces a runtime error.

All standard language profiles use strict Boolean semantics.

> [!EXAMPLE]
> Under strict Boolean semantics, this condition is invalid:
>
> ```mulang-invalid
> if (1) {
>     return 1;
> }
> return 0;
> ```
>
> Under truthiness semantics, it is valid and returns `1`. Empty arrays are also truthy when their element type is established by context:
>
> ```mulang
> var values: int[] = [];
> if (values) {
>     return 1;
> }
> return 0;
> ```

## 14.9. Compile-time constant evaluation

When enabled, compile-time constant evaluation follows [Section 8.11](08-expressions.md#811-compile-time-constant-evaluation).

When disabled, the same expressions retain their ordinary execution-time behavior, and failures that occur while evaluating them are runtime errors.

All standard language profiles enable compile-time constant evaluation.

> [!EXAMPLE]
> With constant evaluation enabled, `1 / 0` is a compile-time error. With it disabled, the same expression compiles and produces a runtime error when executed.

## 14.10. Object literal syntax

`ObjectLiteralSyntax.Full` selects the declaration grammar with `%`, `$`, `?`,
explicit types, and `=` initializers. The standard profile selects `Full`.
`ObjectLiteralSyntax.Legacy` selects the initializer-only `:` and `?:` grammar
as an optional migration mode.
Legacy literal properties reject both capability modifiers even in 1.3;
modifiers in source-declared and inline types remain available.

The configured value contributes to the language-profile fingerprint even while
dormant. Syntax from the unselected mode produces a targeted diagnostic.

> [!EARLIER]
> Language versions 1 and 1.1 always use the legacy grammar;
> the setting is dormant and their standard profiles select `Legacy`.

## 14.11. Exception handling

The exception-handling setting controls protected statements, explicit
throwing, and rethrow.

The standard profile enables exception handling. A customized
profile may disable it while retaining the built-in `error` type,
which remains available for host values and portable IR contracts.

> [!EXAMPLE]
> Given host functions `update(): void` and `recover(): void`, this statement is
> valid when exception handling is enabled:
>
> ```mulang
> try {
>     update();
> } catch {
>     recover();
> }
> ```

> [!EXAMPLE]
> The same statement produces an unavailable-feature diagnostic when exception
> handling is disabled. The following declaration remains valid in that
> profile because the `error` type is independently available. Given a host
> global `currentFailure: error`:
>
> ```mulang
> var failure: error = currentFailure;
> ```

> [!EARLIER]
> Language versions 1 and 1.1 do not define exception-handling
> syntax or the `error` type. The setting is dormant and their standard profiles
> disable it.

## 14.12. User-defined object types

`UserDefinedTypesFeature` controls top-level object type declarations and
inline object type bodies together.

The standard profile enables the feature. A customized profile may
disable it; declarations and inline bodies still parse and each occurrence
produces a targeted feature diagnostic rather than unrelated syntax errors.
Open source and inline types additionally require the open-objects setting.

The configured value contributes to the language-profile fingerprint,
including while dormant.

> [!EXAMPLE]
> With the feature enabled, this declaration and inline annotation are valid:
>
> ```mulang
> type Named { value: int }
> var value: { value: int } = { value: int = 1 };
> ```

> [!EARLIER]
> Language versions 1 and 1.1 do not define source object
> types or inline object type bodies; `type` remains an identifier. The setting
> is dormant and their standard profiles disable it.

## 14.13. Feature diagnostics

Use of syntax or behavior disabled by the selected profile is a compile-time error.

## 14.14. Default local mutability

`DefaultLocalsMutability` selects `Mutable` (the standard default) or `ReadOnly`
for local declarations without an explicit binding modifier. The builder
method is `WithDefaultLocalsMutability`; workspace JSON uses
`defaultLocalsMutability` with `mutable` or `readOnly`.

The setting applies to top-level, block, and `for` initializer locals.
Explicit `%` and `$` always override it in 1.3, even when redundant. It does
not affect parameters, catch variables, properties, array elements, or globals,
and does not enable or disable explicit modifier syntax.
Read-only locals retain the definite-assignment and single-assignment rules in
[Section 6.1](06-variables-and-scope.md#61-local-variables).

The configured value contributes to the profile fingerprint, including while
dormant. Profile and environment fingerprints use the new uniform canonical
representation for every supported language version; regenerate persisted
compilation artifacts and invalidate caches produced by earlier packages even
when explicitly targeting an older language version.

> [!EARLIER]
> The setting is dormant in language versions 1, 1.1, and 1.2; unmodified locals
> remain mutable and their accepted modifier syntax is unchanged.
