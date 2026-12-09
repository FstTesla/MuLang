# Roadmap

## Current state

The latest stable package release is `0.3.0`; `0.4.0-beta.5` is prepared
against `0.4.0-beta.4` for the tooling-focused release cycle.
MuLang `1.2` provides the complete
object-literal model, user-defined and inline structural object types,
`primitive`, and source-level exception handling. MuIR 2 provides lifetime and
exception regions, property mutability, source metadata, and well-known
diagnostic attributes while retaining MuIR 1 readability.

The compiler, .NET exporter, standard library, language server, Visual Studio
extension, specifications, API baselines, packages, and VSIX have completed the
stable release cycle. Language samples now separate valid programs, warnings,
and intentional semantic errors, and the MuIR serialization fixtures cover the
current format capabilities. Compiler-backed hover, document highlights,
definition navigation, workspace references, and dedicated property
classification are available through the language server. Visual Studio renders
the categorized hover model through native theme-aware Quick Info.

MuIR editor support is implemented for formats 1 and 2, with a dedicated
`.muir` content type and TextMate grammar, semantic highlighting, hover,
document-local definitions, references and occurrence highlights, document
symbols, and structural folding. Consultation is independent of MuLang source
compilation and host configuration; it does not publish diagnostics or validate
execution eligibility. Invalid documents retain lexical fallback without stale
semantic results.

The `0.4.0-beta.5` editor updates add MuIR command Quick Info with operand
details and optional original names, expanded structural type hover with
cycle-safe references, and native Visual Studio label classification.
Generated unresolved and null hover placeholders use distinct delimiters
without changing language types or source spellings. Public API baselines
include the additive hover label classification; package compatibility
targets `0.4.0-beta.4` without suppressions.

## Goal: package release `0.4.0`

Use the stable MuLang `1.2` and MuIR 2 contracts as the foundation for a
tooling-focused release. Language syntax, semantics, standard profiles, and
the MuIR format remain frozen throughout the `0.4.0` cycle except for
release-blocking correctness fixes.

## Sequence

1. **Stabilize and release.** Validate the language server and VSIX across
   supported Visual Studio versions, retain cross-platform compiler and package
   validation, update editor documentation and samples, and publish beta and
   RC prereleases before tagging `0.4.0`.

## Follow-up and non-blocking work

Formatting requires a separately defined canonical source style.
Incremental parsing and incremental semantic-token responses are performance
optimizations rather than initial `0.4.0` release requirements.

MuIR live diagnostics remain deferred and may later reuse `MuIrReader`.
They may ship in `0.4.x` without blocking the first tooling release.

## Next release cycle after `0.4.0`

For package release `0.5.0`, remove obsolete public symbols already present
in `0.3.0` or earlier, together with their superseded compatibility code.
Identify the affected APIs and their supported replacements before removal;
update dependent code, tests, samples, and documentation together. Record
intentional API removals and necessary compatibility suppressions in the API
governance files, and document the breaking changes and migration paths.

The initial MuLang `1.3` work for `0.5.0-alpha.2` implements semicolon-free
type declarations and freely interleaved top-level type and function
declarations before statements. Type declarations end at their closing brace;
a following semicolon is an ordinary empty statement with the usual warning
and starts the statement section. `Latest` and default compilation,
environment, standard-library composition, and editor settings select `1.3`.
Explicit MuLang `1.2` retains required semicolons and type-first ordering.
No nested declarations or new shadowing rules are included in this step.

Next, extend the mixed declaration section to the start of each function body.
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

Add a feature-flag-controlled declaration-mutability mode for MuLang `1.3`.
When enabled, local variables and user-defined function parameters are read-only
by default; an explicit modifier makes their bindings read-write. Keep `$`
valid as an explicit, redundant read-only modifier in this mode. With the flag
disabled, preserve existing defaults: mutable locals and read-only parameters.

Choose the final modifier before implementation, with `%` as a candidate, and
define the flag, its defaults in standard profiles, and modifier availability
when the flag is disabled. Binding mutability is independent of object-property
and array-element capabilities; this mode does
not change their defaults or host-global mutability. Read-only locals retain
the existing definite-assignment and single-assignment rules. Read-write
parameters permit rebinding inside the callee, not `ref`/`out` passing or
reassignment of the caller's binding.

Allow host-declared globals to opt into mutable bindings while remaining
read-only by default. The host declares each global's type, mutability, and
initial value; source code cannot elevate its permissions. Keep binding
mutability separate from object-property and array-element capabilities.
All functions within an execution share its global bindings, including nested
functions, without introducing variable capture.

Make global state private to each execution, with no cross-execution
persistence or shared mutable state and no automatic write-back to host
inputs. Each execution must receive an independent value graph, including
mutable objects and arrays reachable from read-only globals, while preserving
aliases and cycles within that execution. Copying only the global-value map
is insufficient. Decide before implementation whether the host must supply
independent values or the runtime must acquire a deep copy.

Prefer a complete, coherent breaking change over incomplete compatibility
layers. Update global-symbol and environment APIs and fingerprints, assignment
binding and diagnostics, IR/MuIR global-write representation and validation,
the .NET runtime and exporter, editor support, documentation, and tests
together. Enforce declared types and write permissions throughout compilation,
IR validation, and execution.

Update declaration syntax, binding and flow analysis, profile validation and
fingerprints, diagnostics, specifications, editor configuration, highlighting,
hover, samples, and tests together. Preserve existing language-version behavior
and assess any necessary IR or exporter changes without assuming a format bump.

## Deferred beyond `0.4.0`

Add VS Code support through a dedicated language-client extension that reuses
the existing language server and shared TextMate grammars and language
configuration assets. Define configuration-file and editor-settings precedence,
cross-platform server distribution, packaging, and release integration without
duplicating compiler functionality or introducing editor dependencies into the
language server.

Standard-library expansion, comments, first-class functions, and
function types remain potential future work and are not part of the tooling
release.
