# Language changelog

This changelog records changes to MuLang syntax and semantics by language
version, independently of package releases, public .NET APIs, and MuIR format
versions. For implementation fixes, changes affecting existing language
targets, and host migration details, see the repository
[stable changelog](https://github.com/FstTesla/MuLang/blob/main/CHANGELOG.md)
and [detailed changelog](https://github.com/FstTesla/MuLang/blob/main/CHANGELOG.detailed.md).

Language version numbers do not follow Semantic Versioning. Minor versions may
introduce documented incompatibilities; a major version denotes a substantial
new language edition. Selecting an older language version retains its
version-specific rules rather than adopting those of the latest target.
Version-dependent features may also require particular
[profile settings](14-language-profiles.md).

Breaking changes are classified as:

- **Binary**: existing compiled artifacts cannot be reused under the new
  contract. This includes portable IR and its persisted textual MuIR form,
  not just native binaries or .NET assemblies.
- **Source**: previously valid MuLang source requires changes to compile
  under the new target.
- **Behavioral**: source still compiles, but its guaranteed meaning, inferred
  types, observable results, or diagnostics change.

An entry may have more than one classification. These classifications describe
the migration between language targets, not a change to an explicitly retained
older target. Host API signatures and MuIR wire-format evolution are documented
in the repository changelogs instead.

Changing the selected language version or profile can require recompilation
because compiled artifacts retain their target identity. It does not, by
itself, imply a new MuIR wire-format version. Implementation changes such as
the revised checked-cast rules, constant-folding defaults, and non-finite
number formatting are recorded in the repository changelogs because they
also affect older language targets.

| Language version | Package availability |
|---|---|
| 1 | Stable since `0.1.0` |
| 1.1 | First available in `0.2.0-alpha.1`; stable since `0.2.0` |
| 1.2 | First available in `0.3.0-alpha.1`; stable since `0.3.0` |
| 1.3 | First available in `0.5.0-alpha.2`; not yet included in a stable package |

The 1.3 binding modifiers, local-default setting, and mutable globals first
appear in `0.5.0-alpha.3`; the intrinsic string `length` property first
appears in `0.5.0-alpha.4`.

## 1.3

Changes from language version 1.2.

### Breaking changes

- **Source, behavioral:** A [type declaration](04-types.md#451-source-declared-object-types)
  ends at its closing brace. A following `;` is an ordinary empty statement
  with the usual warning and begins the statement section. If another type or
  function declaration follows, the program is invalid. Remove declaration
  semicolons when migrating; retain version 1.2 to preserve the old grammar.
- **Source:** The standard-library function
  [`stringLength`](../standard-library/functions.md#stringlength) is not
  available to 1.3 targets. Replace `stringLength(text)` with `text.length`.

### New features

- Top-level type and function declarations may be
  [freely interleaved](07-user-defined-functions.md#71-availability-and-placement)
  before statements. Function signatures may reference types declared later
  in that section. Declarations after statements and nested declarations
  remain invalid.
- [Binding modifiers](06-variables-and-scope.md#61-local-variables) use `%` for
  explicit mutable and `$` for explicit read-only locals, parameters, and
  source/inline type or Full literal properties. Redundant forms are valid;
  repeated and conflicting forms are not. Catch variables reject both;
  Legacy literal properties retain their modifier-free grammar.
- [`DefaultLocalsMutability`](14-language-profiles.md#1414-default-local-mutability)
  optionally defaults unmodified locals to read-only while standard profiles
  retain mutable locals. Explicit modifiers override it. Parameter defaults
  remain read-only, and catch, property, array, and global capabilities are
  unaffected.
- [Host-declared mutable globals](06-variables-and-scope.md#63-global-variables)
  permit typed rebinding shared by all functions in an execution. Read-only
  remains the host default. Earlier targets reject any environment containing
  a mutable global, even when unused.
- Strings expose an intrinsic read-only
  [`length`](08-expressions.md#851-intrinsic-length) property counting Unicode
  scalar values, including optional access through nullable strings.

## 1.2

Changes from language version 1.1.

### Breaking changes

- **Source:** `catch`, `error`, `finally`, `primitive`, `throw`, `type`, and
  `try` become [reserved keywords](03-lexical-structure.md#34-reserved-keywords).
  Rename identifiers and host-declared names using these spellings, or retain
  an earlier language target. Earlier targets retain the identifiers but
  report migration warnings on their occurrences.
- **Source, behavioral:** The standard profile uses
  [declaration-oriented object literals](08-expressions.md#84-object-literals):
  initializers use `=`, while `:` introduces an explicit property type.
  Literals declare their own optional and read-only capabilities instead of
  inheriting them from a contextual type. Translate the initializers and
  preserve the required capabilities explicitly, or select
  `ObjectLiteralSyntax.Legacy` as a migration mode.

### New features

- The intrinsic abstract type [`primitive`](04-types.md#42-primitive-types)
  unifies Boolean, numeric, and string values while preserving their concrete
  representation. It supports nullable lifting, checked refinement, type
  tests, contextual string concatenation, and compatible read-only array views.
  [Common-type inference](05-assignability-and-conversions.md#531-primitive-conversion)
  accepts mixed primitive arrays, conditional branches, and null-coalescing
  operands that previously had no common type.
- [Source-declared and inline structural object types](04-types.md#45-structured-object-types)
  support closed and open shapes, forward references, recursive definitions,
  and optional or read-only properties. In version 1.2, named declarations
  require a terminating `;` and precede every function and statement.
- [Object property declarations](08-expressions.md#84-object-literals) support
  explicit types, read-only capability, and optional properties without
  initializers. An omitted optional property is absent, not present with `null`.
- The intrinsic [`error`](04-types.md#48-the-error-type) type exposes structured,
  read-only error information.
- [Protected statements](10-statements.md#1013-protected-statements),
  application-error [`throw` and rethrow](10-statements.md#1014-throw)
  support catchable failures and cleanup. The standard profile enables
  source-declared types and exception handling; both can be disabled
  independently.

## 1.1

Changes from language version 1.

### Breaking changes

- **Source:** `infty` and `nan` become
  [reserved keywords](03-lexical-structure.md#34-reserved-keywords).
  Rename source identifiers and host-declared names using these spellings,
  or retain language version 1. Version 1 retains the source identifiers but
  reports migration warnings on their occurrences.

### New features

- [Read-only array views](04-types.md#46-array-types) (`T[]$`) and
  [literals](08-expressions.md#83-array-literals) (`$[...]`) support
  representation-safe covariance, shape-based type tests and casts, and
  identity-preserving views over mutable arrays.
- [Read-only locals](06-variables-and-scope.md#61-local-variables) use `$`
  after the declaration name and support immediate or delayed initialization,
  mutually exclusive assignment paths, and definite-assignment checking.
- [Binary, octal, and hexadecimal integer literals](03-lexical-structure.md#37-integer-literals)
  use the case-insensitive prefixes `0b`, `0o`, and `0x`.
- [Non-finite floating-point literals](03-lexical-structure.md#38-float-literals)
  use `infty` and `nan`, with optional leading signs.

## 1

Initial language baseline, rather than a migration from an earlier version.

### New features

- Statically checked expression and program modes, explicit nullability,
  primitive values, arrays, structural objects, and host-provided declarations.
- User-defined functions, recursion, lexical scopes, definite assignment,
  conditionals, loops, multi-level loop control, and returns.
- Structural and identity equality, runtime type tests, checked casts,
  optional access, null coalescing, and profile-controlled capabilities.
- Object literals use the legacy `:` and `?:` initializer grammar. Source
  object-type declarations, inline object types, `primitive`, `error`,
  source-level exception handling, and read-only syntax are unavailable.
