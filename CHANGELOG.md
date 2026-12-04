# Changelog

This file records consolidated consumer-visible changes for stable MuLang versions.

Changes are classified as:

- breaking changes;
- new features;
- fixes.

Each release section describes the final stable outcome since the preceding stable version. Intermediate prerelease changes that were superseded before the stable release are omitted.

Each release heading identifies the stable version range covered by the section, from the preceding stable version to the released version.

## `0.3.0` → `0.4.0` - 2026-12-04

### New features

- Added [workspace configuration](https://fsttesla.github.io/MuLang/editor-support/configuration.html) for program or expression mode, language profiles, host types, globals and functions, and expected result types. Hierarchical `mulang.config.json` files support ordered include/exclude overrides, automatic reloads, live validation, and a published JSON Schema; invalid updates retain the last valid configuration.
- Added language-server semantic hover, Go to Definition, read/write occurrence highlights, related control-flow keyword highlights, and Find All References. Reference searches include unopened files and unsaved editor snapshots; Visual Studio Solution View searches solution and project files, including linked files.
- Added native Visual Studio Quick Info with theme-aware coloring and multiline signatures, plus file icons for `.mu`, `.mulang`, and `.muir` files.
- Added MuLang document outlines and code folding for statement blocks, named and inline object types, object literals, and arrays. Recoverable declarations and complete constructs remain available while editing invalid source.
- Added a public [semantic-document API](https://fsttesla.github.io/MuLang/api/MuLang.Compiler.SemanticDocumentResult.html) exposing resolved symbol identities, declaration/read/write/reference occurrences, source definitions, classified hover signatures, diagnostics, declaration hierarchies, and folding spans. Source spans use Unicode scalar offsets.
- Added [MuIR 1 and 2 editor consultation](https://fsttesla.github.io/MuLang/editor-support/editor-features.html#muir-consultation) in the language server and Visual Studio: coloring, source-aware signatures, definitions, references, occurrence highlights, outlines, and folding, plus hover documentation for instructions, terminators, operators, conversion kinds, and known attributes. Navigation is document-local; unreadable documents retain lexical coloring without stale semantic results. Consultation requires no host configuration and does not provide execution validation or MuIR diagnostics.
- Added [`MuIrReader.Analyze`](https://fsttesla.github.io/MuLang/api/MuLang.IR.Serialization.MuIrReader.html), returning the reader result together with all declared wire types, decoded tokens, scoped identifier occurrences, and structural ranges after successful parsing and materialization. MuIR document ranges use UTF-16 code units; existing reader overloads and canonical serialization remain unchanged.

### Fixes

- Fixed type-inference recovery for empty and null-only array literals without an expected element type, retaining unresolved types and reporting one inference error instead of cascading diagnostics. Compiler recovery types now display as `<unresolved>` rather than `<error>`.
- Fixed missing semantic property coloring for literal-key access and property tests, and missing symbol coloring in `try`, `catch`, `finally`, and thrown expressions, including read-only catch variables.

## `0.2.0` → `0.3.0` - 2026-10-14

### Breaking changes

- Changed the default and latest language profile, environment builder, and standalone standard-library composition from MuLang 1.1 to 1.2. Hosts that require 1.1 behavior must now select it explicitly; `primitive`, `error`, and `type` are reserved by the new language version.
- Changed the standard MuLang 1.2 [object-literal grammar](https://fsttesla.github.io/MuLang/language/08-expressions.html#84-object-literals) to declaration-oriented properties with independent optional and read-only capabilities. Hosts can select the legacy grammar as a migration mode.
- Extended language-profile identity with object-literal syntax, exception handling, and user-defined types. Standard profile fingerprints change, so persisted compilation artifacts and caches produced by version 0.2 must be regenerated.
- Changed canonical [MuIR](https://fsttesla.github.io/MuLang/ir/muir-format.html) output from format version 1 to version 2, with lifetime regions, exception regions, and diagnostic attributes. Custom MuIR consumers must support the new grammar; the reader continues accepting version 1 documents.
- Changed the binary signatures of [`EnvironmentBuilder.Build`](https://fsttesla.github.io/MuLang/api/MuLang.Core.Environment.EnvironmentBuilder.html), the [`ObjectPropertySymbol`](https://fsttesla.github.io/MuLang/api/MuLang.Core.Types.ObjectPropertySymbol.html) constructor, and [`ObjectTypeGraphBuilder.AddProperty`](https://fsttesla.github.io/MuLang/api/MuLang.Core.Types.ObjectTypeGraphBuilder.html) to update the default language version and add read-only property support. Existing compiled clients must be recompiled.

### New features

- Added MuLang 1.2 and the `primitive` intrinsic abstract type as the non-null common supertype of Boolean, integer, floating-point, and string values, including nullable lifting, checked refinement, type tests, common-type inference, and contextual string concatenation.
- Added [source-declared and inline structural object types](https://fsttesla.github.io/MuLang/language/04-types.html#451-source-declared-object-types), including open or closed shapes, forward references, recursive definitions, and optional or read-only properties.
- Added [protected statements](https://fsttesla.github.io/MuLang/language/10-statements.html#1013-protected-statements), catch handlers, cleanup, and [explicit application-error throwing and rethrow](https://fsttesla.github.io/MuLang/language/10-statements.html#1014-throw), together with the intrinsic `error` type and public error-value provider contracts.
- Added portable IR lifetime and exception regions, scoped slots, `Throw` and `Resume` terminators, structured diagnostic attributes, and source metadata, together with validation and .NET execution support.
- Added compiler options for source-document URIs and [`TextLineMap`](https://fsttesla.github.io/MuLang/api/MuLang.Core.Text.TextLineMap.html) and `TextLocation` APIs. Analysis, compilation, MuIR, runtime errors, and stack frames can now retain source locations and diagnostic display names.
- Expanded [`DotNetProviderInvocationContext`](https://fsttesla.github.io/MuLang/api/MuLang.Exporters.DotNet.DotNetProviderInvocationContext.html) with validated array, object, and error-value factories; identity and kind checks; and capability-aware mutation operations.

## `0.1.0` → `0.2.0` - 2026-10-02

### Breaking changes

- Changed the default language version from version 1 to version 1.1 for compiler, lexer, parser, profile-builder, and environment-builder APIs. Hosts that require version 1 behavior must now select it explicitly.
- Removed the public `LanguageProfile` constructor in favor of `LanguageProfileBuilder`. Standard profiles now enable constant folding, and profile and environment fingerprints also include constant-folding and array-mutability semantics; persisted IR produced by version 0.1 must be recompiled.
- Changed [`is` and `as` checked-cast semantics](https://fsttesla.github.io/MuLang/language/05-assignability-and-conversions.html#58-explicit-checked-casts) to use identity-preserving runtime conformance. Checked casts no longer perform primitive-to-string, integer-to-float, or concrete numeric-kind conversions.
- Reserved `infty` and `nan` in language version 1.1 and changed culture-independent formatting of IEEE 754 infinity and NaN to their MuLang source spellings.
- Replaced `IrInstruction.Convert.IsChecked` with `IrInstruction.Convert.Kind` and `IrConversionKind`. Parameter slots are now explicitly read-only, and custom IR producers must use mutable locals for reassigned values.
- Changed `DotNetExportResult` construction and deconstruction to use its result-returning `ExecutionDelegate`; the exception-based `Delegate` remains only as a derived compatibility view. The legacy `DotNetFunction`, matching runtime-context constructor, and string-based `MuLangRuntimeException` constructor are obsolete in favor of the context-aware provider and structured-error contracts.

### New features

- Added language version 1.1 with [read-only array types](https://fsttesla.github.io/MuLang/language/04-types.html#46-array-types), read-only array literals, read-only local variables, binary/octal/hexadecimal integer literals, and `infty` and `nan` float literals.
- Added compile-time constant folding and semantic warnings for statically redundant or deterministic conditions, null operations, type tests, checked casts, and empty statements.
- Added the versioned canonical [MuIR serialization format](https://fsttesla.github.io/MuLang/ir/muir-format.html), public reader and writer APIs, configurable resource limits, mutable/read-only IR slots, and atomic construction of recursive structured-object type graphs.
- Added a Visual Studio extension for `.mu` and `.mulang` files with lexical and semantic highlighting, live diagnostics, and an embedded language server, together with compiler APIs for analysis and source classification.
- Added structured runtime errors and result-returning execution, context-aware provider functions with metered value inspection and cancellation, explicit expected provider failures, and preserved underlying host failures for diagnostics.
- Added an explicitly opt-in [standard library](https://fsttesla.github.io/MuLang/standard-library/) with versioned symbol selection and .NET implementations for math, arrays, objects, strings, parsing, Base64, randomness, clocks, and GUIDs.

### Fixes

- Language version 1 now reports that `$` read-only syntax requires version 1.1 instead of treating it as an invalid source character.
- Missing-return diagnostics now point to the end of a top-level program or to a function's closing brace instead of highlighting the complete body.
- Statically guaranteed checked casts no longer consume runtime execution budget or fail because of cancellation or traversal limits.
