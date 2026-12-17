# Roadmap

## Current state

The latest stable package release is `0.4.0`; the latest prerelease is
`0.5.0-alpha.3`, with finalized public API baselines.
MuLang `1.3` retains the complete
object-literal model, user-defined and inline structural object types,
`primitive`, and source-level exception handling, and adds explicit binding
modifiers and host-declared mutable globals. MuIR 3 provides lifetime and
exception regions, property mutability, source metadata, and well-known
diagnostic attributes plus global stores and mutable parameter slots, while
retaining MuIR 1 and 2 readability.

The compiler, .NET exporter, standard library, language server, Visual Studio
extension, specifications, API baselines, packages, and VSIX have completed the
stable release cycle. Language samples now separate valid programs, warnings,
and intentional semantic errors, and the MuIR serialization fixtures cover the
current format capabilities. Compiler-backed hover, document highlights,
definition navigation, workspace references, and dedicated property
classification are available through the language server. Visual Studio renders
the categorized hover model through native theme-aware Quick Info.

MuIR editor support is implemented for formats 1, 2, and 3, with a dedicated
`.muir` content type and TextMate grammar, semantic highlighting, hover,
document-local definitions, references and occurrence highlights, document
symbols, and structural folding. Consultation is independent of MuLang source
compilation and host configuration; it does not publish diagnostics or validate
execution eligibility. Invalid documents retain lexical fallback without stale
semantic results.

The tooling release added MuIR command Quick Info with operand
details and optional original names, expanded structural type hover with
cycle-safe references, and native Visual Studio label classification.
Generated unresolved and null hover placeholders use distinct delimiters
without changing language types or source spellings. Public API baselines
include the additive hover label classification.

## Goal: package release `0.5.0`

Complete the MuLang `1.3` binding and per-execution hosting contracts together
with compiler, IR, runtime, configuration, tooling, specifications, and API
governance. The canonical writer emits only MuIR 3; old readers remain
compatibility inputs, not downlevel output targets.

## Sequence

1. **Stabilize and release.** Validate the language server and VSIX across
   supported Visual Studio versions, retain cross-platform compiler and package
   validation, verify compatibility against the latest published prerelease, document
   intentional breaks, and complete the release checks before tagging or
   publishing. This work does not itself authorize either operation.

## Follow-up and non-blocking work

Formatting requires a separately defined canonical source style.
Incremental parsing and incremental semantic-token responses are performance
optimizations rather than initial `0.5.0` release requirements.

MuIR live diagnostics remain deferred and may later reuse `MuIrReader`.
They remain independent of successful-read-only MuIR consultation.

## Implemented in the `0.5.0` cycle

`0.5.0-alpha.1` removes obsolete public symbols already present in `0.3.0`
or earlier, together with their superseded compatibility code.

The initial MuLang `1.3` work for `0.5.0-alpha.2` implements semicolon-free
type declarations and freely interleaved top-level type and function
declarations before statements. Type declarations end at their closing brace;
a following semicolon is an ordinary empty statement with the usual warning
and starts the statement section. `Latest` and default compilation,
environment, standard-library composition, and editor settings select `1.3`.
Explicit MuLang `1.2` retains required semicolons and type-first ordering.
No nested declarations or new shadowing rules are included in this step.

`0.5.0-alpha.3` adds `%` for explicit mutable and `$` for explicit read-only
locals, parameters, source/inline type properties, and Full literal properties.
The `DefaultLocalsMutability` setting changes only unmodified locals; standard
profiles retain mutable locals and read-only parameters. It is dormant before
1.3. Explicit modifiers are independent of that setting. Catch variables reject
both modifiers, as do Legacy literal properties.

Host globals remain read-only by default and may opt into mutable bindings only
in 1.3. Source, IR, and runtime enforce declared types and permissions.
All functions within an execution share its binding state without host-map
write-back. The host and providers supply independent mutable graphs for
distinct executions; the runtime does not clone them. Within one execution,
aliases, cycles, and provider return-of-argument remain preserved.

The uniform hosting contract applies to every supported language version:
one context per independent execution, eager validation of all declared initial
globals before source/provider execution, supported synchronous provider reentry
with shared accounting, and rejection of completed/concurrent/improper entries.
The canonical context factory puts cancellation last and retains the exact
obsolete old signature as a forwarding bridge. Uniform fingerprints change for
all versions; caches and persisted compilation artifacts must be regenerated.
MuIR 3 is canonical and includes `store-global`; readers 1 and 2 remain.

`0.5.0-alpha.4` revises MuIR 3 in place: unified `get-item`, `set-item`,
`remove-item`, and `has-item` instructions with static or computed keys
replace the property and element instructions, `length` serves strings and
arrays, optional access lowers to explicit control flow, and unary `identity`
is removed. Formats 1 and 2 convert to the revised instructions. MuLang 1.3
adds the intrinsic string `length` property, and the standard-library
`stringLength` function is retired after MuLang 1.2.

## Future declaration work

Extend the mixed declaration section to the start of each function body.
Support lexically scoped local types and nested functions, including
further nesting, but not declarations inside arbitrary statement blocks.
Once an executable statement appears, no further type or function declaration
is permitted in that body. Preserve MuLang `1.2` placement rules.

Make declarations visible throughout their declaring body and its nested
functions, with forward references and direct or mutual recursion. Complete
types before binding function signatures, independently of source order;
function recursion remains subject to the existing profile setting.
Variable capture is explicitly out of scope: nested functions cannot access
enclosing parameters or locals, including top-level locals. Pass those values
through explicit arguments; host globals remain accessible.

Use common shadowing rules with independently configurable policies for
variables, types, and functions. Keep their namespaces separate, always reject
duplicates in the same scope, and resolve the nearest declaration without
falling back to an outer declaration when its use is incompatible. Preserve
the default prohibition on shadowing.

For variables, `Globals` permits shadowing host globals, `NestedScopes`
permits shadowing enclosing locals or parameters within the same function,
and a new `NestedFunctions` flag permits reusing names of locals or parameters
across enclosing function boundaries, including the program body. Check all
locals in the relevant enclosing lexical scopes, including declarations
appearing later in the source. These independent permissions control name
collisions, never capture or access to outer variables.

For types and functions, only `Globals` and `NestedFunctions` apply:
`Globals` covers host symbols, while `NestedFunctions` covers enclosing
source declaration scopes, including the program top level. `NestedScopes`
does not apply because statement blocks cannot declare types or functions.

Update declaration syntax, binding and flow analysis, profile validation and
fingerprints, diagnostics, specifications, editor configuration, highlighting,
hover, samples, and tests together. Preserve existing language-version behavior
and assess any necessary further IR or exporter changes explicitly.

## Other deferred work

Add VS Code support through a dedicated language-client extension that reuses
the existing language server and shared TextMate grammars and language
configuration assets. Define configuration-file and editor-settings precedence,
cross-platform server distribution, packaging, and release integration without
duplicating compiler functionality or introducing editor dependencies into the
language server.

Standard-library expansion, comments, first-class functions, and
function types remain potential future work and are not part of the tooling
release.
