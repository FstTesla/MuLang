# Detailed changelog

This file records consumer-visible changes for stable, release-candidate, beta, and alpha versions, including releases with no consumer-visible changes.

Changes are classified as:

- breaking changes;
- new features;
- fixes.

Breaking entries use one or more compatibility labels:

- **Binary**: existing compiled consumers or persisted compilation artifacts
  cannot be reused without recompilation, regeneration, or migration. This
  includes textual MuIR wire contracts as well as .NET binary contracts.
- **Source**: previously valid MuLang or host integration source requires edits
  to compile against the new contract.
- **Behavioral**: source still compiles, but execution, inference, diagnostics,
  defaults, or other observable contract behavior changes.

Labels are cumulative. A changed optional argument default is behavioral, not
by itself a binary-signature change; already compiled .NET callers retain the
old embedded argument until recompiled. Deprecations retained for migration
are explicitly identified and do not by themselves imply an immediate binary
or source incompatibility.

Language-version history is maintained separately in the
[language changelog](https://fsttesla.github.io/MuLang/language/changelog.html).

Stable entries describe the incremental change since the preceding prerelease. The main `CHANGELOG.md` provides the consolidated history between stable versions.

Each release heading identifies the incremental version range covered by the section, from the comparison version to the released version.

## `0.5.0-alpha.3` → `0.5.0-alpha.4` - 2026-12-17

### Breaking changes

- **Binary, source:** Replaced `IrInstruction.GetProperty`, `SetProperty`, `RemoveProperty`, `HasProperty`, `GetElement`, `SetElement`, and `RemoveElementProperty` with `GetItem`, `SetItem`, `RemoveItem`, and `HasItem`, whose `IrItemKey` is either `IrItemKey.Named` or `IrItemKey.Computed`. The target type selects array-element or object-property access, replacing `IsObjectAccess`. Added `IrInstruction.Length` for strings and arrays, replacing `IsArrayLength`. Removed `IrUnaryOperator.Identity`; the remaining operator values are unchanged. Hand-built IR and IR visitors must migrate and recompile.
- **Binary:** Redefined MuIR 3 in place, because it has not been part of a stable release. `get-item`, `set-item`, `remove-item`, `has-item`, and `length` replace the property and element instructions, their `isOptional`, `isArrayLength`, and `isObjectAccess` flags, and the unary `identity` operator. Regenerate MuIR 3 documents written by `0.5.0-alpha.3` that use the removed instructions; they are now rejected as unknown constructs, while documents using only unchanged constructs keep their meaning. Formats 1 and 2 remain readable: their instructions convert to format 3, optional reads become explicit control flow, and `identity` becomes `copy`.
- **Behavioral:** Optional access now lowers to explicit `is-null`, `has-item`, and branch control flow, and item reads no longer return `null` for null targets or absent properties. Optional access to a required property therefore reports a missing-property runtime error when a non-null host object lacks it, instead of producing `null`.
- **Behavioral:** MuIR 1 and 2 readers reject `isObjectAccess` flags inconsistent with the target type. Per-function slot and block limits include temporaries and blocks generated while expanding optional accesses.
- **Binary, source:** `IStandardLibrarySymbol` implementations must expose `LanguageVersion? MaximumLanguageVersion`. The constructors of `StandardLibraryFunction`, `StandardLibraryGlobal`, and `StandardLibraryType` now take `maximumLanguageVersion` immediately after `minimumLanguageVersion`. Pass `null` for no upper bound or use named arguments for `capability` and `dependencies`. Update implementations and recompile callers.
- **Binary, source, behavioral:** Removed `StandardLibraryComposer.Compose(selection, languageVersion)`. Pass the target to `StandardLibrarySelection.Create` or `CreateFromModules` instead, then call `Compose(selection)`. Version checks now run during selection. When composing with a host, select for `host.LanguageVersion`; mismatches are rejected.
- **Source, behavioral:** MuLang 1.3 selection omits `stringLength` from modules and rejects explicit requests for it, even alongside its module. Use the intrinsic string `length` property instead, or select for MuLang 1 through 1.2.

### New features

- Added the MuLang 1.3 intrinsic read-only string `length` property, counting Unicode scalar values like `stringLength`, including optional access through nullable strings. Earlier targets keep reporting an unknown property. With constant folding enabled, the compiler evaluates string literal lengths at compile time. Runtime counting observes cancellation and consumes execution budget in proportion to the string length.
- `StandardLibrarySelection.LanguageVersion` identifies the target shared by `Compose` and `Bind`. Selection defaults to the latest version and excludes retired module members before resolving dependencies and computing capabilities.
- Added MuIR Quick Info and lexical coloring for the item instructions and `length`, using the `string | slot` key pseudo-type. Instructions of formats 1 and 2 remain documented for those documents. Updated the MuIR, portable IR, language, standard-library, and editor documentation and samples.

### Fixes

- Structural array comparisons now report `InvalidRuntimeValue` if an adapter fails to read an element within its declared bounds. A successfully read `null` remains a valid element.
- Fixed comparisons against the `null` literal (`==`, `!=`, `===`, `!==`) producing invalid IR when not folded. The compiler now tests the other operand for null without creating a slot of the internal null type.

## `0.5.0-alpha.2` → `0.5.0-alpha.3` - 2026-12-10

### Breaking changes

- **Binary:** Extended the `GlobalSymbol` constructor and `EnvironmentBuilder.AddGlobal` signatures with optional final `bool isMutable = false`, exposing `GlobalSymbol.IsMutable`. Existing source calls retain read-only defaults, but already compiled hosts using the old signatures must be recompiled.
- **Binary:** Added global binding mutability and `DefaultLocalsMutability` to uniform environment/profile fingerprint canonicalization for every supported language version, including explicitly selected older targets whose language semantics are unchanged. Invalidate affected caches and regenerate persisted compilation artifacts; reading historical MuIR does not migrate embedded fingerprints.
- **Binary:** The canonical writer now emits MuIR 3 exclusively, adding required executable `store-global` and mutable parameter semantics. Upgrade downstream readers before consuming new output. Readers retain formats 1 and 2 and their historical conversions; those formats reject the new instruction and mutable parameters. No downlevel writer or format selector is provided.
- **Behavioral:** A runtime context now serves one independent outermost execution on every supported language target. Normal and exceptional completion, cancellation, and provider failures complete the context; later reuse, concurrent entry, and improper reentry are rejected with uncatchable `RuntimeContract` error `MUL6019`. Supported synchronous provider reentry shares globals, budget, cancellation, and user-function call-depth accounting rather than resetting them.
- **Behavioral:** Every declared initial global, including unused declarations, is validated for presence and recursive type conformance before source code or source-triggered provider calls execute. Previously unused missing/invalid values now fail early; initialization consumes cancellation, traversal, and execution-budget limits. Globals remain checked after provider activity, and binding writes do not update host input collections or imply rollback.
- **Behavioral:** Hosts and providers must supply independent mutable value graphs for distinct executions, including adapter backing storage, provider results, and mutable application-error data/causes. The runtime does not clone graphs or detect external sharing. Intra-execution aliases, cycles, provider return-of-argument, and repeated returns are preserved; shallow read-only capability is not proof of deep immutability.

### New features

- Added MuLang 1.3 `%` explicit mutable and `$` explicit read-only modifiers on locals, user-function parameters, source/inline type properties, and Full literal properties, including quoted/open/optional properties. Redundant modifiers are valid; repetition and combinations are rejected. Catch variables reject both, and Legacy literal properties retain their modifier-free `:`/`?:` grammar. Earlier targets retain their syntax/defaults; remainder and array capability syntax are unchanged.
- Added `DefaultLocalsMutability` (`Mutable = 0`, `ReadOnly = 1`), `LanguageProfile.DefaultLocalsMutability`, and `LanguageProfileBuilder.WithDefaultLocalsMutability`. Standard profiles retain mutable locals; `ReadOnly` affects only unmodified top-level, block, and `for` locals. Explicit modifiers override it in 1.3. The setting is dormant before 1.3 and does not change parameters, catch variables, properties, arrays, or globals.
- Added host-declared mutable globals with read-only defaults, typed execution-local rebinding visible to every function in the execution, and explicit `IrInstruction.StoreGlobal(Span, GlobalId, Source)`. Mutable globals require a 1.3 environment even when unused and need no object/array mutation feature flag. Mutable parameters are initialized at entry and can be rebound without changing the caller's binding.
- Reordered canonical `DotNetRuntimeContext.Create` optional arguments to `executionBudget`, `maximumTraversalDepth`, `maximumUserFunctionCallDepth`, `cancellationToken`. Retained the exact obsolete old signature and defaults as a forwarding bridge, preserving already-compiled positional callers. `OverloadResolutionPriority(1)` selects the new overload for omitted/named arguments with C# 13+; older compilers can use the full seven-argument canonical positional order.
- Added workspace `profile.defaultLocalsMutability` (`mutable`/`readOnly`) and global `isMutable` (default `false`) settings, schema documentation, and older-target mutable-global configuration diagnostics. Added MuIR 3 consultation, `store-global` opcode hover and lexical coloring, source-slot references, and mutable-parameter `%` signatures. Hover and Quick Info show mutability modifiers only when they differ from the symbol category's default; source locals use the active profile's default rather than remembering redundant source modifiers. Updated language/hosting specifications, samples, and migration documentation.

## `0.5.0-alpha.1` → `0.5.0-alpha.2` - 2026-12-09

### Breaking changes

- **Source, behavioral:** Changed `LanguageProfiles.Latest`, default compilation/profile construction, `EnvironmentBuilder.Build`, standalone standard-library composition, and editor defaults from MuLang 1.2 to 1.3. Type declarations now end at the closing brace; a following semicolon is an ordinary empty statement with the usual warning and starts the statement section, after which further declarations are invalid. Select matching explicit 1.2 profiles and environments to retain the previous syntax and declaration ordering. The optional `Build` argument changes without changing its binary signature; recompile callers to pick up the new default.
- **Binary:** Default environment/profile fingerprints change with the move to MuLang 1.3, so regenerate artifacts and caches built with implicit defaults; explicitly selected older profiles remain unchanged.

### New features

- Added `LanguageVersion.Version1_3` and `LanguageProfiles.Version1_3`. MuLang 1.3 permits freely interleaved top-level type and function declarations before statements, with forward type references completed before function signatures. Declarations after statements and nested declarations remain invalid. Existing feature flags, structural typing, and MuIR 1/2 wire formats are unchanged.
- Added `1.3` workspace profile and language-version configuration, with updated schema, semantic document ranges, and standalone language samples.

## `0.4.0` → `0.5.0-alpha.1` - 2026-12-09

### Breaking changes

- **Binary, source:** Removed public compatibility APIs that were already obsolete in `0.3.0`. Consumers using the removed APIs must migrate and recompile; supported language versions and MuIR 1/2 wire formats are unchanged.
- **Binary, source:** Removed the `MuLangCompiler.Analyze` and `Compile` overloads taking separate result-type and profile arguments. Supply `MuLangCompilationOptions.ExpectedResultType` and `.Profile` through the options overloads instead.
- **Binary, source:** Removed `TypeKind.Error` and `TypeSymbols.Error`; use `ErrorRecovery`. Removed the string-based `MuLangRuntimeException` constructor; construct a `RuntimeError` and pass it to the exception. Removed the object-payload `RuntimeError` constructor and `Data` property; use the explicit `RuntimeErrorData` constructor and `ErrorData`, distinguishing absent data from present `null`.
- **Binary, source:** Removed `DotNetFunction`, its `DotNetRuntimeContext` constructor, and the legacy delegate adapter. Use `DotNetProviderFunction` with `DotNetRuntimeContext.Create`. Removed the object-payload `MuLangProviderException` constructor, `Payload` property, and `ThrowApplicationError` overload; use their `RuntimeErrorData` overloads and `ErrorData`.
- **Binary, source:** Removed legacy `IrBasicBlock` and `IrFunction` constructors and deconstructors that omit lifetime ownership or lifetime/exception regions. Supply the complete metadata and use the complete deconstruction shapes. Removed named `IrSlot` constructors, its `Name` property, and named deconstruction shapes; specify mutability and lifetime ownership explicitly and keep diagnostic names in `IrProgram.Attributes`.

## `0.4.0-beta.5` → `0.4.0` - 2026-12-04

No consumer-visible changes.

## `0.4.0-beta.4` → `0.4.0-beta.5` - 2026-12-04

### New features

- Added MuIR hover documentation for instructions, terminators, unary and binary operators, conversion kinds, and all eight known MuIR 2 attributes. Commands and attributes include numbered operand descriptions, grouping source-span pairs and tagged constants as logical arguments. Visual Studio Quick Info and standard Markdown or plain-text hover expose the same documentation; matching words in strings, comments, and unknown attribute payloads do not produce these hovers.
- Extended `mulang/quickInfo` with optional classified `description` parts and `arguments` containing logical indices, display labels, operand names, pseudo-types, and descriptions, while retaining existing signature fields. See the [MuIR language-server integration details](https://fsttesla.github.io/MuLang/editor-support/language-server.html#muir-documents).
- Improved MuIR symbol signatures to prefer available source names, distinguish parameters, locals, and temporaries, and show read-only slots and parameters with `$`. Type signatures now use MuLang syntax, preserve source aliases, expand anonymous object shapes, and represent unnamed recursive objects with `«tX»` references while expanding their declarations without recursive duplication.
- Added [`SemanticHoverPartKind.Label`](https://fsttesla.github.io/MuLang/api/MuLang.Compiler.SemanticHoverPartKind.html) for classified block and region identifiers, rendered with native label coloring in Visual Studio Quick Info.

### Fixes

- Changed generated hover type placeholders to `‹unresolved›` and `‹null›`, avoiding ambiguity with angle-bracket markup while preserving literal source text and operators.
- Aligned MuIR terminator coloring with instruction operator coloring; `ins` and `term` remain structural keywords.

## `0.4.0-beta.3` → `0.4.0-beta.4` - 2026-11-10

### New features

- Added MuLang document outlines for types, properties, functions, parameters, and variables, plus code folding for multiline statement blocks, named and inline types, object literals, and arrays. The language server supports hierarchical or flat outlines and UTF-16 positions through the existing Visual Studio integration. Syntax-derived results retain recoverable declarations and complete constructs during source errors; comments and incomplete or single-line constructs do not generate folds.
- Added `SemanticDocumentResult.DocumentSymbols`, `SemanticDocumentResult.FoldingSpans`, `SemanticDocumentSymbol`, and `SemanticDocumentSymbolKind` APIs for consuming declaration hierarchies, declaration/name spans, and structural folding ranges without reparsing source. Compiler spans use Unicode scalar offsets; expression mode supplies folds without a declaration outline.
- Added MuIR 1 and 2 consultation in the existing language server and Visual Studio extension: `.muir` activation and file icons, lexical fallback, semantic coloring, classified hover with IR signatures and available original names, document-local definitions and references, read/write occurrence highlights, document symbols, and structural folding. Slot, block, and region identities remain scoped to their containing function, and distinct wire type IDs remain separate even for structurally equivalent types.
- Added `.muir` URI and `muir` language-ID routing, flat or hierarchical MuIR outlines, and a `label` semantic-token classification for blocks and regions without changing existing token indices. Files remain editable; unreadable or unsupported documents retain lexical coloring without partial or stale semantic results. Consultation requires no MuLang host configuration and adds no MuIR diagnostics, execution validation, source-MuLang navigation, or generation commands.
- Added `MuIrReader.Analyze` returning `MuIrAnalysisResult`, with the ordinary `ReadResult` and a `MuIrDocument` available only after complete parsing and materialization succeed. The document exposes every wire type in ID order, including unused and structurally equivalent declarations, decoded `MuIrToken` values, `MuIrOccurrence` identities and roles, and declaration and structural `MuIrRange` values. Ranges count UTF-16 code units in the MuIR document, not Unicode scalar offsets in the original MuLang source; unknown attribute payloads remain tokens without inferred symbols. Existing reader overloads, accepted formats, and canonical writer output are unchanged.
- Added live `mulang.config.json` diagnostics in the language server and Visual Studio JSON editor: malformed JSON produces a `MULCFG001` error, and invalid settings produce a `MULCFG002` warning. The first validation failure carries its source range; comments and trailing commas remain supported, and no schema download is required. Unsaved settings are validated without applying them, closing an unsaved file restores on-disk diagnostics, and fixing or deleting the file clears its diagnostics. Invalid updates retain the last valid configuration.

### Fixes

- Deferred document-symbol registration in Visual Studio clients that support dynamic registration until the first MuLang or MuIR document is opened, addressing navigation-bar startup ordering without changing static registration for other clients.
- Fixed MuLang and MuIR folding ranges to include the final brace or bracket rather than leaving it visible outside the collapsed region. Line-only clients now include the closing line, including for two-line regions.
- Fixed configuration enum validation to reject numeric and differently cased alternatives while retaining the documented camel-case values, and rejected non-string `$schema` values.
- Fixed configuration reloads after removing an overlapping workspace folder so open documents retain the configuration of the remaining workspace.

## `0.4.0-beta.2` → `0.4.0-beta.3` - 2026-10-22

### New features

- Added native Visual Studio Quick Info with theme-aware syntax coloring and multiline function and structural-type signatures. Standard LSP hover retains Markdown and plain-text support.
- Added [`SemanticDocumentResult.GetHover`](https://fsttesla.github.io/MuLang/api/MuLang.Compiler.SemanticDocumentResult.html) for querying hover from an existing semantic document and [classified hover signature parts](https://fsttesla.github.io/MuLang/api/MuLang.Compiler.SemanticHoverItem.html) for custom editor rendering. Hover now also works on declaration-level read-only `$` and optional-property `?` modifiers without treating them as separate symbol occurrences.
- Published editor-support guides covering installation, editor features, workspace configuration, and LSP integration, together with a hosted [workspace configuration JSON Schema](https://fsttesla.github.io/MuLang/schemas/mulang.config.schema.json) for schema-aware editing.

### Fixes

- Fixed object-initializer property identities to match their effective contextual type declarations. Go to Definition, document highlights, and references now connect those initializers to the corresponding properties while keeping unrelated properties and explicit nested type contexts distinct.
- Fixed Visual Studio Find All References to search files included in the current solution or its projects, including linked files outside the solution directory, rather than unrelated files on disk. Results now include declaration/read/write/reference kinds and source-line previews.
- Fixed type-inference recovery for empty and null-only array literals without an expected element type. Their inferred locals now remain `<unresolved>`, and the compiler reports a single type-inference diagnostic instead of cascading errors.
- Fixed dynamic element-access hover to describe the key symbol, literal, or operator without appending an unrelated enclosing-access signature.
- Fixed Visual Studio file-icon resource resolution for the signed extension assembly.

## `0.4.0-beta.1` → `0.4.0-beta.2` - 2026-10-19

### New features

- Added compiler-backed semantic hover for variables, parameters, functions, types, properties, scalar literals, arithmetic/logical/relational/bitwise/coalescing/conditional operators, unresolved calls and properties, and dynamic element access, including categorized signatures without declaration-keyword prefixes, configured host symbols, inferred types, modifiers, structural signatures, UTF-16 LSP ranges, and Markdown or plain-text rendering.
- Added a public semantic-document compiler API with resolved symbol identities, declaration, read, write, and reference occurrences, source definitions, hover content, diagnostics, and source line maps.
- Added LSP document highlights, source-definition navigation, and Find All References. Highlights cover semantic symbols and associated `if`/`else`, `try`/`catch`/`finally`, loop-transfer, and function-transfer keywords. References search unopened `.mu` and `.mulang` files across the configured workspace, prefer unsaved editor snapshots, respect hierarchical configuration, distinguish shadowed or same-named unrelated symbols, and include explicit intrinsic type tokens and well-known `throw`/`error` properties.
- Added complete semantic property classification for declarations, member access, literal-key access, and property tests. Visual Studio now maps properties to its native theme-aware `property name` classification.

### Fixes

- Fixed semantic hover recovery after source errors. Locals whose type cannot be inferred and parameters with unresolved declared types display `name: <unresolved>`, undefined variable names use the same signature without becoming navigable or semantically colored, and the compiler uses `<unresolved>` as its recovery-type display name.
- Fixed missing semantic coloring for symbols in `try`/`catch`/`finally` blocks and thrown expressions, including read-only catch variables.

## `0.3.0` → `0.4.0-beta.1` - 2026-10-16

### New features

- Added per-workspace-folder language-server configuration for program or expression mode, language profiles and feature overrides, host types, globals and functions, and expected result types. Diagnostics and semantic highlighting use the selected configuration, supplied through LSP configuration requests or change notifications.
- Added hierarchical `mulang.config.json` files with ordered include/exclude glob overrides, a JSON Schema, and support for JSON comments and trailing commas. Configurations replace rather than merge individual compilation settings; the last matching override wins.
- Added configuration-file discovery and automatic reloads in Visual Studio Folder and Solution views. Configuration changes refresh diagnostics for open documents; invalid updates report an error and retain the last valid configuration.
- Added MuLang file icons for `.mu` and `.mulang` files in Visual Studio.

## `0.3.0-rc.1` → `0.3.0` - 2026-10-14

### Breaking changes

- **Binary:** Stabilized the prerelease binary-signature changes to the `ObjectPropertySymbol` constructor and `ObjectTypeGraphBuilder.AddProperty`. Existing clients compiled against version 0.2 using those signatures must be recompiled. `EnvironmentBuilder.Build` retains its binary signature; recompilation only picks up its changed optional language-version default.

## `0.3.0-alpha.7` → `0.3.0-rc.1` - 2026-10-14

No consumer-visible changes.

## `0.3.0-alpha.6` → `0.3.0-alpha.7` - 2026-10-13

### Breaking changes

- **Binary, source, behavioral:** Changed the prerelease `IrProgramAttributes.SourceDocument` contract from an arbitrary string to an absolute `Uri`. Custom IR producers must pass a URI, and MuIR documents with a relative or non-URI `source-document` attribute are now rejected.

### New features

- Added `MuLangCompilationOptions` and compiler overloads for associating an absolute source-document URI with analysis and compilation. Analysis and compilation results now expose that URI and a Unicode-scalar source line map.
- Added `TextLineMap` and `TextLocation` APIs for converting source offsets, lines, and columns and materializing locations. .NET execution now enriches runtime errors and MuLang stack frames with these locations when compiled IR retains source metadata.
- Added optional MuIR `source-line-map` metadata, validation that mapped spans stay within the source, a configurable reader limit, and writer options for omitting the line map or all diagnostic attributes.

## `0.3.0-alpha.5` → `0.3.0-alpha.6` - 2026-10-12

### Breaking changes

- **Source:** Reserved `type` as a keyword in MuLang 1.2. Source identifiers and host-provided type, global, function, or parameter names using that spelling must be renamed or continue targeting MuLang 1.1.
- **Binary:** Extended language-profile identity with the user-defined-types setting. Every standard profile fingerprint changes, so persisted compilation artifacts and caches produced by earlier prereleases must be regenerated.
- **Binary:** Replaced the prerelease MuIR 2 grammar with the canonical required `attributes` section and removed the positional slot-name operand. Earlier prerelease MuIR 2 documents are rejected; MuIR 1 remains readable and its positional slot names are converted into attributes.
- **Behavioral; source deprecation:** Marked the `IrSlot` constructor parameter and property named `Name` obsolete and ignored. Producers must populate `IrProgram.Attributes` slot attributes.

### New features

- Added MuLang 1.2 top-level closed and open structural object type declarations with program-wide visibility, forward references, direct and mutual recursion, source/host conflict diagnostics, and a separate namespace from values and functions.
- Added closed and open inline object bodies as primary type syntax in every type position, including recursively nested properties and ordinary nullable, mutable-array, and read-only-array suffixes.
- Added `UserDefinedTypesFeature`, `LanguageProfile.UserDefinedTypes`, and `LanguageProfileBuilder.WithUserDefinedTypes`. The standard MuLang 1.2 profile enables the feature; disabled profiles retain parse recovery and produce targeted declaration and inline-type diagnostics.
- Extended contextual object literals, casts, type tests, semantic highlighting, TextMate highlighting, portable IR projection, MuIR canonicalization, and .NET export paths to source-declared and inline shapes. Compatibility remains purely structural; lowering erases names from executable type identity, omits unused declarations, and retains reachable names only as optional diagnostic attributes.
- Added immutable well-known IR attributes for program, function, slot, and type diagnostic names, provider-symbol aliases, qualified names, and declaration spans, together with shared fallback resolution APIs and structural validation.
- Added compiler emission of user-function, parameter, local, catch-variable, provider global/function, and source/provider type aliases, including full declaration spans for functions and parameters and initializer-free spans for locals. Structurally equivalent projected object types merge their diagnostic aliases without changing type identity.
- Added MuIR 2 canonical attribute serialization, legacy MuIR 1 slot-name conversion, bounded unknown-attribute skipping, configurable attribute reader limits, and source-aware runtime stack-frame display names that retain portable function IDs.

## `0.3.0-alpha.4` → `0.3.0-alpha.5` - 2026-10-09

### New features

- Expanded .NET provider invocation contexts with validated factories for typed arrays, structured objects, and MuLang error values; object and array kind and identity checks; and adapter-mediated array and object mutation that honors declared capabilities.

## `0.3.0-alpha.3` → `0.3.0-alpha.4` - 2026-10-08

### Breaking changes

- **Binary:** Extended language-profile identity with the source-level exception-handling setting. Every standard profile fingerprint changes, so persisted compilation artifacts and caches produced by earlier prereleases must be regenerated.

### New features

- Added MuLang 1.2 [protected statements](https://fsttesla.github.io/MuLang/language/10-statements.html#1013-protected-statements) with `try`, optional `catch`, optional `finally`, and [explicit application-error throwing and handler-scoped rethrow](https://fsttesla.github.io/MuLang/language/10-statements.html#1014-throw).
- Added the [`ExceptionHandlingFeature` profile option](https://fsttesla.github.io/MuLang/language/14-language-profiles.html#1411-exception-handling), `LanguageProfile.ExceptionHandling`, and `LanguageProfileBuilder.WithExceptionHandling`. The standard MuLang 1.2 profile enables the feature, while the built-in `error` type remains independently available when the feature is disabled.
- Added read-only optional catch parameters of type `error`, catchable-error selection, nested protected statements, and cleanup-aware normal completion, returns, and loop transfers.
- Added recursive error-prototype normalization for explicit `throw`, including optional causes and identity-preserving application data. Extra inline object-literal properties produce warnings and are ignored by the runtime.
- Added source diagnostics for malformed protected statements, unavailable exception syntax, invalid throw prototypes, rethrow outside a handler, returns from cleanup, and loop transfers escaping cleanup.

### Fixes

- Fixed portable IR validation to accept multiple disjoint top-level exception regions in one function, as permitted by the exception-region contract.

## `0.3.0-alpha.2` → `0.3.0-alpha.3` - 2026-10-07

### Breaking changes

- **Binary:** Replaced the prerelease MuIR version 2 function grammar with explicit lifetime-region and exception-region counts, declarations, slot and block lifetime ownership, and deterministic exception-component block sets. Earlier prerelease MuIR 2 documents are rejected; MuIR version 1 remains readable through synthesized lifetime root region `0`.
- **Behavioral:** Extended portable IR functions, slots, and blocks with lifetime and exception-region metadata. Custom IR producers targeting the prerelease APIs must provide structurally valid ownership and control-flow relationships; legacy construction APIs remain available for migration.
- **Source (deprecation):** Renamed the canonical compiler recovery symbols to `TypeKind.ErrorRecovery` and `TypeSymbols.ErrorRecovery`. The existing `Error` names remain obsolete compatibility aliases; obsolete-use diagnostics may affect hosts treating warnings as errors.

### New features

- Added scoped IR slots through explicit lifetime regions. A lexical scope with local slots receives a new activation on every entry, so read-only locals declared inside loops remain read-only in portable IR while exporters may reuse physical storage without clearing it.
- Added region-aware slot visibility, definite-assignment, and path-sensitive read-only validation, including rejection of illegal region entry, active-region restart, use outside ownership, repeated definition within one activation, and stale values after re-entry.
- Added the intrinsic `error` type to MuLang 1.2 and MuIR 2, together with `RuntimeErrorData`, explicit absent-versus-present-null payloads, and the public `IDotNetErrorValue` provider contract.
- Added portable exception regions with protected, handler, and cleanup components, mandatory handler error slots, `Throw` and `Resume` terminators, and context-sensitive cleanup dispatch for jumps, branches, returns, and errors.
- Added .NET execution of programmatically constructed exception-region IR. Catchable errors select handlers and run applicable cleanup, while cancellation, resource, provider, environment, runtime-contract, and other uncatchable failures bypass MuLang cleanup.
- Added the MuLang 1.2 `error` keyword and migration warning when the spelling is used as an identifier in earlier language versions.

## `0.3.0-alpha.1` → `0.3.0-alpha.2` - 2026-10-07

### Breaking changes

- **Source, behavioral:** Changed the standard MuLang 1.2 [object-literal grammar](https://fsttesla.github.io/MuLang/language/08-expressions.html#84-object-literals) from `:` and `?:` initializers to declaration-oriented properties with ordered `$`, `?`, explicit `: Type`, and `= expression` components. MuLang 1 and 1.1 retain the legacy grammar, and MuLang 1.2 hosts can select `ObjectLiteralSyntax.Legacy` as a migration mode.
- **Binary:** Extended MuIR format version 2 structured-object property entries with independent `required` or `optional` presence and `mutable` or `readonly` capability tokens. The reader continues accepting version 1 and interprets its properties as mutable.
- **Binary:** Changed language-profile, environment, and structural type identity to include the object-literal grammar and per-property read-only capability. Persisted compilation artifacts, environment fingerprints, and structural schemas produced by `0.3.0-alpha.1` must be regenerated.
- **Binary:** Extended `ObjectPropertySymbol` and `ObjectTypeGraphBuilder.AddProperty` with an optional trailing `isReadOnly` argument. Recompile hosts built against the earlier prerelease API; ordinary source calls remain valid.

### New features

- Added [read-only structured-object properties](https://fsttesla.github.io/MuLang/language/08-expressions.html#84-object-literals) whose value and presence are frozen after construction, including static assignment and removal diagnostics and runtime enforcement through less-specific aliases. Structural assignment and checked provider conformance permit compatible mutable properties to be observed through read-only views, while read-only properties cannot satisfy mutable requirements.
- Added optional object-property declarations whose initializer may be omitted when an explicit type is present. Omitted properties remain absent rather than receiving `null`, while mutable optional properties may still be added, assigned, and removed.
- Added explicit object-property types and structural contextual validation. Full-syntax literals retain their concrete property capabilities while expected property types guide initializer binding, after which ordinary structural assignability validates the result. Legacy contextual typing continues inheriting capabilities from the expected type.
- Added `ObjectLiteralSyntax`, `LanguageProfile.ObjectLiteralSyntax`, and `LanguageProfileBuilder.WithObjectLiteralSyntax` so hosts can select the Full or Legacy grammar. The setting contributes to profile fingerprints and has no effect before MuLang 1.2.
- Added the optional `IDotNetObjectPropertyCapabilities` adapter contract so .NET providers can expose read-only property metadata without changing `IDotNetObjectValue`.
- Extended portable IR validation to reject object creation that omits required properties, supplies undeclared properties to closed objects, writes read-only properties, or removes required or read-only properties. Provider conformance now rejects read-only provider properties where mutable properties are required.
- Added semantic classification and TextMate highlighting for the new object-property syntax.

## `0.2.0` → `0.3.0-alpha.1` - 2026-10-02

### Breaking changes

- **Binary, source, behavioral:** Changed the default and latest standard language profile, environment builder, and standalone standard-library composition from MuLang 1.1 to 1.2. This changes the profile and environment fingerprints produced through those defaults; persisted or cached IR compiled with the previous defaults must be recompiled. Hosts that require 1.1 keyword, type-inference, or fingerprint behavior must select `LanguageProfiles.Version1_1` and build or compose their environment for `LanguageVersion.Version1_1` explicitly.
- **Source:** Reserved `primitive` as a keyword in MuLang 1.2. Source identifiers and host-provided type, global, function, or parameter names using that spelling must be renamed or continue targeting MuLang 1.1.
- **Binary, behavioral:** Changed canonical MuIR output from format version 1 to version 2. The reader continues accepting version 1 documents, while rewriting them upgrades the document header to version 2.

### New features

- Added MuLang 1.2 and the `primitive` intrinsic abstract type as the non-null common supertype of `bool`, `int`, `float`, `number`, and `string`, including nullable lifting, checked refinement, type tests, mixed-primitive common-type inference, and covariant read-only array views.
- Added contextual string concatenation for `primitive` and `primitive?` values while preserving their concrete Boolean, integer, floating-point, or string representation. The abstract type does not enable dynamic arithmetic, relational, bitwise, or unary operations.
- Added migration warnings when `primitive` is used as an identifier in earlier language versions, together with lexical and Visual Studio highlighting, portable IR validation, MuIR version 2 serialization, and .NET runtime and provider-boundary conformance.

## `0.2.0-rc.1` → `0.2.0` - 2026-10-02

No consumer-visible changes.

## `0.2.0-alpha.7` → `0.2.0-rc.1` - 2026-10-02

No consumer-visible changes.

## `0.2.0-alpha.6` → `0.2.0-alpha.7` - 2026-10-01

### Breaking changes

- **Source (deprecation):** Marked `MuLangRuntimeException(string, string, TextSpan, Exception?)` obsolete. Custom runtimes and exporters should construct a structured `RuntimeError` and use `MuLangRuntimeException(RuntimeError, Exception?)`; MuLang no longer uses the compatibility overload internally. Obsolete-use diagnostics may affect hosts treating warnings as errors.
- **Source (deprecation):** Marked the legacy `DotNetFunction` delegate and matching `DotNetRuntimeContext` constructor obsolete. Providers should implement `DotNetProviderFunction` and register functions through `DotNetRuntimeContext.Create`. Obsolete-use diagnostics may affect hosts treating warnings as errors.
- **Binary, source, behavioral:** Changed `DotNetExportResult` to store and deconstruct its result-returning `ExecutionDelegate` instead of its exception-based `Delegate`. The exporter now generates the result-returning surface directly; `Delegate` is a derived compatibility view and is no longer init-settable.

### New features

- Added structured runtime errors with stable categories, explicit catchability, source spans, MuLang stack frames, public causes, and application payloads while preserving the existing `MuLangRuntimeException.Code` and `Span` API.
- Added `ExecutionResult` and `DotNetExportResult.ExecutionDelegate` as the canonical result-returning execution surface, including preserved underlying host failures for diagnostics. The existing exception-based delegate is now derived from it as a compatibility view.
- Added the context-aware `DotNetProviderFunction` and `DotNetProviderInvocationContext` contracts for cancellation, metered read-only array inspection, controlled lazy object-property enumeration and reads, MuLang structural equality, and application-error reporting.
- Added `MuLangProviderException` as the explicit contract for expected provider application failures. Expected failures become catchable `Application` errors; unexpected provider exceptions become uncatchable `Provider` errors.
- Turned the previously placeholder `MuLang.StandardLibrary` and `MuLang.StandardLibrary.DotNet` packages into a functional, explicitly opt-in standard library. The compiler, exporter, and facade packages do not import it automatically.
- Added a versioned symbol catalog for math, arrays, objects, strings, parsing, Base64 text encoding, randomness, clocks, and GUIDs. Types, globals, functions, and proposed modules expose canonical static properties, read-only collections, and ordinal lookup by provider ID or language/display name.
- Added normalized symbol selections with dependency expansion, deduplication, per-symbol language-version and capability metadata, and modules whose aggregate requirements are derived from their members. Hosts can select individual symbols, complete modules, or both.
- Added runtime-independent environment composition and matching .NET binding from the same selection, including composition with host declarations. `DotNetStandardLibrary` captures configurable services and produces immutable runtime globals and provider functions only for selected symbols.
- Added .NET implementations with Unicode-scalar string indexing, ordinal and culture-independent text behavior, MuLang structural equality for array membership, sorted object projections, read-only collection results, nullable parse and decoding failures, and application errors for invalid ranges, overflow, and impossible conversions.
- Added configurable random sources and time providers for the selected Random, Clock, and GUID functions, with thread-safe random and system-clock defaults.
- Added declaration collision checks and catalog-wide .NET declaration-to-implementation parity validation, including duplicate identifiers and names, host conflicts, unsupported or noncanonical selections, and incompatible runtime globals.

## `0.2.0-alpha.5` → `0.2.0-alpha.6` - 2026-09-30

### New features

- Added language version 1.1 [read-only local variables](https://fsttesla.github.io/MuLang/language/06-variables-and-scope.html#61-local-variables), denoted by `$` after the declaration name. They support declaration-time or delayed initialization, mutually exclusive assignment sites, definite-assignment analysis, portable IR validation, and semantic highlighting.
- Added semantic warnings for redundant empty statements, statically constant Boolean and truthiness conditions, deterministic null coalescing and null comparisons, redundant or always-null optional access, always-true type tests, and checked casts to equivalent types. Warning analysis is independent of the constant-folding profile setting; constant-evaluation failures use `MUL3031` as a warning when folding is disabled and retain the existing error when folding is enabled.

## `0.2.0-alpha.4` → `0.2.0-alpha.5` - 2026-09-29

### New features

- Added a Visual Studio 2022 and 2026 VSIX for `.mu` and `.mulang` files with TextMate lexical highlighting, compiler-bound semantic highlighting, live diagnostics, and an embedded out-of-process .NET 10 language server.
- Added tagged VSIX artifacts with release-derived numeric extension versions. Beta, release-candidate, and stable GitHub Releases include the VSIX as a downloadable asset.
- Added editor-oriented compiler APIs for analysis without IR generation, lexical classification, and binding-based semantic classification. `LanguageProfiles.Latest` selects the latest standard profile, and `SourceText.GetUtf16Offset` maps MuLang scalar offsets to UTF-16 offsets for editor protocols.
- Added language version 1.1 binary (`0b`), octal (`0o`), and hexadecimal (`0x`) integer literals with case-insensitive prefixes, signed 64-bit boundary handling, version-1 diagnostics, specification coverage, and Visual Studio lexical highlighting.

### Fixes

- Changed missing-return diagnostic `MUL4004` to identify the end of a top-level program or the closing brace of a function instead of highlighting the complete program or function body.

## `0.2.0-alpha.3` → `0.2.0-alpha.4` - 2026-09-28

### Breaking changes

- **Source:** Reserved `infty` and `nan` as keywords in language version 1.1. Environment schemas targeting version 1.1 can no longer expose provider types, globals, functions, or parameters with those language names; version 1 continues to treat them as identifiers.
- **Behavioral:** Changed the culture-independent string conversion of positive infinity, negative infinity, and NaN from `Infinity`, `-Infinity`, and `NaN` to the source-compatible spellings `infty`, `-infty`, and `nan`.
- **Behavioral:** Changed the [portable IR slot contract](https://fsttesla.github.io/MuLang/ir/portable-intermediate-representation.html) so parameter slots are explicitly read-only. The existing `IrSlot` constructor now gives parameter slots read-only capability, and `IrValidator` rejects instructions that define them. Custom IR producers must use a mutable local for values that require reassignment.

### New features

- Added the language version 1.1 `infty` and `nan` float literals for IEEE 754 positive infinity and NaN. The parser accepts separate leading signs, including `-infty`, `+nan`, and `-nan`, while finite decimal literals that overflow remain compile-time errors.
- Added lexical warning `MUL1005` for every use in an earlier language version of an identifier spelling that becomes reserved in a later supported version. Version 1 code may still use `infty` and `nan`, but now receives migration warnings because version 1.1 reserves them.
- Added the versioned, canonical, textual [MuIR (`.muir`) format](https://fsttesla.github.io/MuLang/ir/muir-format.html) for serializing and deserializing portable `IrProgram` graphs. `MuLang.IR` now provides UTF-8 and text APIs, explicit polymorphic wire tokens, source-span preservation, strict parsing diagnostics, configurable resource limits, and byte-stable round trips.
- Added atomic construction of immutable self-recursive and mutually recursive structured-object type graphs for provider environments and portable IR. Type equivalence and MuIR canonicalization now terminate coinductively, normalize object properties ordinally, merge bisimilar wire graphs, and support forward type references. Lowering projects provider object types to structural IR-only graphs, and MuIR omits provider IDs, type names, and named-versus-anonymous origin.
- Added mutable/read-only capability to IR slots while preserving existing construction. Local and temporary slots default to mutable, MuIR persists the capability, and `IrValidator` requires a read-only local to have exactly one syntactic definition site.

## `0.2.0-alpha.2` → `0.2.0-alpha.3` - 2026-09-24

### Breaking changes

- **Binary, source:** Renamed language version 2 to language version 1.1 without changing its semantics or numeric value. `LanguageVersion.Version2` and `LanguageProfiles.Version2` are now `LanguageVersion.Version1_1` and `LanguageProfiles.Version1_1`. The enum rename affects source references; the profile property rename also affects compiled callers.
- **Binary, source:** Removed the public `LanguageProfile` constructor. Hosts must now create or customize profiles through [`LanguageProfileBuilder`](https://fsttesla.github.io/MuLang/api/MuLang.Core.LanguageProfileBuilder.html).
- **Source, behavioral:** Enabled [compile-time constant folding](https://fsttesla.github.io/MuLang/language/08-expressions.html#811-compile-time-constant-evaluation) in both standard language profiles. Integer overflow, integer division or remainder by zero, invalid shift counts, and failed checked casts in required constant expressions now produce compilation error `MUL3031` and no executable artifact instead of failing at runtime. Hosts that require the previous behavior must disable constant folding in their profile.
- **Binary:** Changed every standard language-profile fingerprint by adding constant folding to the profile identity. Cached or persisted IR compiled with earlier fingerprints must be recompiled.

### New features

- Added primitive constant folding before lowering for intrinsic operators, value conversions, checked casts, type tests, truthiness, null coalescing, conditional expressions, and conditional Boolean operators while preserving evaluation order and short-circuit behavior.
- Added the [`ConstantFoldingFeature`](https://fsttesla.github.io/MuLang/language/14-language-profiles.html#149-compile-time-constant-evaluation) profile option, the `LanguageProfile.ConstantFolding` property, and `LanguageProfileBuilder.WithConstantFolding`. Disabling the feature preserves runtime evaluation and runtime failures for constant expressions.

## `0.2.0-alpha.1` → `0.2.0-alpha.2` - 2026-09-24

### Breaking changes

- **Source, behavioral:** Changed [`is` and `as` checked-cast semantics](https://fsttesla.github.io/MuLang/language/05-assignability-and-conversions.html#58-explicit-checked-casts) to use the same runtime-conformance relation. A statically permitted `value as T` now succeeds exactly when `value is T` is `true` for the same unchanged value, and a successful cast preserves the runtime representation and identity. Consequently, `as` no longer converts primitive values or `null` to `string`, promotes `int` to `float`, or converts between the concrete runtime kinds represented by `number`. Use string concatenation for primitive formatting, `integer + 0.0` to promote a statically typed `int`, and standard-library numeric functions for intentional numeric transformations.
- **Binary, source:** Replaced `IrInstruction.Convert.IsChecked` with the `IrInstruction.Convert.Kind` property and `IrConversionKind` enum. Custom IR producers and exporters must distinguish value conversions from checked casts through the new constructor parameter.
- **Behavioral:** Restricted `TypeRelations.ClassifyConversion` and `IrConversionKind.ValueConversion` to conversions generated by the compiler. Cast-only numeric, object, and array type pairs now classify as `None`; custom IR producers must use `TypeRelations.IsCastable` and `CheckedCast` for identity-preserving runtime conformance.

### New features

- Added warning `MUL3030` when an `is` test is statically known to be false while retaining the expression and its runtime result.
- Added logical-identity tracking to recursive runtime conformance so cyclic object and array graphs can be tested and cast without exhausting the traversal-depth limit.
- Added `TypeRelations.IsCastable` for checking whether two static types permit a runtime-conformance cast.

### Fixes

- Removed redundant runtime-conformance execution for statically guaranteed `as` casts, preventing avoidable execution-budget, cancellation, and traversal failures.

## `0.1.0` → `0.2.0-alpha.1` - 2026-09-24

### Breaking changes

- **Source, behavioral:** Changed the default language version from version 1 to version 1.1 for compiler, lexer, parser, profile-builder, and environment-builder APIs. Hosts that require version 1 behavior must now select it explicitly.
- **Binary:** Changed environment fingerprints for schemas containing array signatures because array mutability capability now contributes to type canonicalization. Previously persisted IR using those fingerprints must be recompiled.

### New features

- Added language version 1.1 with covariant read-only array views (`T[]$`) and read-only array literals (`$[...]`).
- Added read-only array common-type inference for conditional expressions, null coalescing, and nested array literals. Compatible array operands may now produce a read-only common type where compilation previously failed.
- Added shape-based array `is` and `as` validation, identity-preserving mutable-to-read-only views, and checked acquisition of mutable capability. `$[...]` values expose only read capability, while readonly views originating from mutable arrays can recover write capability through a successful checked cast.
- Array elements are revalidated against their static element type on every read, and provider arguments are recursively validated before invocation. Shape changes introduced through another mutable alias therefore produce a runtime type error before an invalid value is observed by MuLang code or a provider.
- Read-only provider parameters are source-level contracts. Trusted .NET provider implementations receive the original validated adapter and may observe additional host interfaces implemented by that value.
- Added the independent `IDotNetReadOnlyArrayValue` adapter contract while preserving the existing `IDotNetArrayValue` API for mutable provider arrays.

### Fixes

- Changed language version 1 handling of `$` and `$[` to report that the syntax requires language version 1.1 instead of reporting invalid source characters.

## `0.1.0-rc.1` → `0.1.0` - 2026-09-23

No consumer-visible changes.

## `0.1.0-alpha.5` → `0.1.0-rc.1` - 2026-09-22

No consumer-visible changes.

## `0.1.0-alpha.4` → `0.1.0-alpha.5` - 2026-09-22

No consumer-visible changes.

## `0.1.0-alpha.3` → `0.1.0-alpha.4` - 2026-09-22

No consumer-visible changes.

## `0.1.0-alpha.2` → `0.1.0-alpha.3` - 2026-09-22

### Breaking changes

- **Binary, source:** Replaced the `MuLang` package with the separately referenceable `MuLang.Core`, `MuLang.IR`, `MuLang.Compiler`, `MuLang.Exporters.DotNet`, `MuLang.StandardLibrary`, and `MuLang.StandardLibrary.DotNet` packages. Existing .NET hosts must replace their `MuLang` reference with at least `MuLang.Compiler` and `MuLang.Exporters.DotNet`. See the [package architecture](https://fsttesla.github.io/MuLang/packages.html) for the complete dependency graph.
- **Binary, source:** Replaced `MuLang.MuLangCompiler.CompileExpression` and `CompileProgram` with [`MuLang.Compiler.MuLangCompiler.Compile`](https://fsttesla.github.io/MuLang/api/MuLang.Compiler.MuLangCompiler.html). Compilation now produces portable IR through `CompilationResult.Program`; .NET hosts must explicitly call [`DotNetExporter.Export`](https://fsttesla.github.io/MuLang/api/MuLang.Exporters.DotNet.DotNetExporter.html) instead of reading `CompilationResult.Delegate`.

### New features

- Added the public [`MuLang.IR`](https://fsttesla.github.io/MuLang/api/MuLang.IR.IrProgram.html) model and validation APIs, enabling runtime-independent compilation and custom exporters as defined by the [portable intermediate representation specification](https://fsttesla.github.io/MuLang/ir/portable-intermediate-representation.html).
- Exposed compiler, IR, and .NET runtime diagnostic codes as public constants.
- Exposed `ObjectTypeSymbol.CreateAnonymous`, `TypeSymbols.Null`, and `TypeSymbols.Error` for compiler and IR integrations.

## `0.1.0-alpha.1` → `0.1.0-alpha.2` - 2026-09-18

### Breaking changes

- **Behavioral:** Changed the numeric value of [`OpenObjectsFeature.Enabled`](https://fsttesla.github.io/MuLang/api/MuLang.Core.OpenObjectsFeature.html) from `1` to `2`. Previously compiled .NET callers retain the embedded old constant until recompiled.

### New features

- Added [`OpenObjectsFeature.PropertyExistenceOnly`](https://fsttesla.github.io/MuLang/api/MuLang.Core.OpenObjectsFeature.html#MuLang_Core_OpenObjectsFeature_PropertyExistenceOnly), which enables dynamic `has` tests without enabling open-object creation, access, mutation, or provider-declared open types. See the [open-object profile semantics](https://fsttesla.github.io/MuLang/language/14-language-profiles.html#144-open-objects) for details.
