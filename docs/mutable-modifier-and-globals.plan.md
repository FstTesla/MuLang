# Mutable modifiers and per-execution globals

## Goal and scope

Implement explicit binding-mutability modifiers and host-declared mutable
globals together for MuLang 1.3. Preserve earlier language semantics while
introducing a uniform execution/hosting contract across supported versions.
Complete the compiler, portable IR, .NET runtime, provider contracts, editor,
specification, API governance, and tests as one coordinated change.

Breaking API changes are acceptable where necessary for a complete contract.
Do not add compatibility layers that leave these semantics partially supported.
The explicitly requested exception is the obsolete bridge for the existing
`DotNetRuntimeContext.Create` signature.

Do not implement nested functions, local types, captures, new shadowing
policies, deep cloning, cross-execution persistence, or concurrent use of an
execution context. Existing top-level declaration placement remains unchanged.
Target package release `0.5.0-alpha.3`, with explicit incremental comparison
base `0.5.0-alpha.2`. Use that range for release-specific notes and API/package
compatibility checks, verifying the published baseline through repository
tooling. This plan does not authorize commits, tags, pushes, or publication.

## Confirmed language decisions

### Modifiers and defaults

Use `%` for an explicitly mutable binding and `$` for an explicitly read-only
binding. Place the modifier immediately after the declaration name and before
an optional-property marker or type annotation where applicable.

Both modifiers are available in MuLang 1.3 independently of the new feature
flag, except on catch variables and Legacy object-literal properties as
specified below. Explicit modifiers matching the default are valid and redundant.
Reject repetition and combinations of `%` and `$` in one modifier position.
Do not change `%` as the binary remainder operator or `$` in existing array
capability and literal syntax.

| Declaration | Default in 1.3 | `%` | `$` | New flag applies |
|---|---|---|---|---|
| Local variable, including top-level and `for` locals | Mutable unless the flag selects read-only defaults | Mutable | Read-only | Yes |
| User-defined function parameter | Read-only | Mutable | Read-only, redundant | No |
| Catch variable | Always read-only | Invalid | Invalid | No |
| Object property in a type or Full literal | Mutable | Mutable, redundant | Read-only | No |
| Legacy object-literal property | Mutable under the existing Legacy rules | Invalid | Invalid | No |
| Host global | Read-only unless explicitly mutable in the host schema | Not source-declared | Not source-declared | No |

Add the profile setting `DefaultLocalsMutability`, with values `Mutable` and
`ReadOnly`. Its standard default is `Mutable`, preserving mutable unmodified
locals. This is a choice of implicit local binding mutability, not permission
to use an explicit modifier; it must not control parameters, catch variables,
properties, array elements, or globals. Follow existing API/configuration
conventions for the builder method and JSON spelling.

Apply property modifiers consistently to source-declared types, inline object
types, and Full object-literal property declarations, including open objects
and quoted property names. Preserve existing optional-property and initializer
rules. A custom 1.3 profile selecting `ObjectLiteralSyntax.Legacy` keeps
object-literal properties without either mutability modifier; `%` and `$`
are invalid in that position. Preserve the Legacy `:`/`?:` initializer
grammar. This exception does not disable modifiers on source-declared or
inline type properties, locals, or parameters in that profile.

Read-only is shallow and concerns the binding/property capability, not deep
immutability. Retain the current definite-assignment and single-assignment
rules for read-only locals, including loop lifetime behavior. Mutable
parameters are initially assigned and can be rebound inside the callee:
there is no `ref`/`out` parameter passing or reassignment of the caller's
binding. Existing reference aliases and permitted content mutations remain.

### Earlier language versions

Preserve the accepted modifier syntax and variable/parameter defaults of
MuLang 1, 1.1, and 1.2. In particular, do not enable `%` declaration modifiers
or parameter `$` syntax in those targets.

The local-default setting must not change earlier language semantics. Treat
it as dormant before 1.3, following the profile prerequisite convention, and
document that behavior. Keep the existing default/latest version at 1.3.

### Mutable global declarations

The host declares each global's identifier, language name, type, and binding
mutability, and supplies its initial runtime value. Read-only remains the
default; source code cannot elevate the host's permissions.

Only the global's host-declared capability authorizes assignment. Do not add a
`MutationFeatures` flag for global rebinding, and do not couple it to the new
local-default setting or object/array mutation flags.

An environment containing any mutable global is invalid for a language target
before 1.3, even when that global is unused. Reject it explicitly rather than
silently converting it to read-only. Check at environment construction and at
the applicable compile/IR/runtime boundaries, including programmatic IR.

All functions executing within one context observe the same global bindings.
Assignment preserves the declared static type and changes the execution's
binding only. Globals are initially supplied values, not uninitialized local
slots. Do not let a global write silently create a missing runtime global.
Separate rebinding from the existing capabilities of the value's contents.

Validate the presence and type of every declared initial global at the start
of the outermost execution, before any source code or source-triggered provider
call runs, including globals the code never accesses. Apply this rule to every
supported language version and subject validation to the applicable execution
limits. Do not repeat initialization on synchronous reentry. This deliberately
replaces lazy initial validation on first read; it does not validate external
ownership or eliminate checks needed after provider activity.

## Confirmed hosting and provider contract

### Ownership and isolation

The host and well-behaved providers are responsible for supplying independent
mutable value graphs for distinct executions. The runtime does not clone
graphs or attempt to discover sharing outside the execution.

The responsibility covers initial globals, adapter-provided reachable values,
provider results, and application-error payloads/causes that introduce mutable
values. A fresh wrapper is insufficient if its backing storage remains shared.
Providers must not retain execution-owned mutable values for reuse in another
execution. They may retain and return values within the same execution.

Preserve aliases and cycles inside an execution, including a provider returning
an argument or the same object on repeated calls. No fresh allocation per call
is required. Sharing genuinely immutable values is permitted only when it
cannot expose reachable shared mutable state. A read-only binding or shallow
read-only view alone is not proof of deep immutability.

Do not propagate binding writes automatically back to host input collections.
The host must also ensure that mutations through object/array adapters cannot
modify backing data shared with other executions or unrelated host inputs.
No automatic rollback of writes on application errors is implied.

This is an embedding contract, not a sandbox against malicious or incorrect
providers. Preserve runtime validation of types and capabilities, cancellation,
budgeting, invocation lifetime, and error reporting. Provider implementations
remain responsible for their external side effects.

### Context lifetime and reentrancy

Use one `DotNetRuntimeContext` for one independent execution. A fresh independent
execution requires a fresh context and host-supplied independent values.
Synchronous provider reentry using that context remains part of the same
execution and shares global bindings, budget, cancellation, and call-depth
accounting. Do not reset state at each nested user call or provider reentry.

Enforce an explicit outermost-entry lifecycle, with cleanup on every normal or
exceptional exit. Runtime rejection of reuse after the outer execution has
completed is confirmed, not merely an obligation delegated to the host.
Retain supported synchronous reentry during that execution. A concurrent
invocation is outside the contract; do not accidentally identify an unrelated
entry as legitimate reentry. Specify the boundary for standalone invocation
contexts created by standard-library/provider tests as well.

Apply this hosting contract uniformly when running any supported MuLang
version. The prohibition on mutable globals before 1.3 is a language/schema
constraint within that common contract, not a separate runtime model.

Provider API additions or breaking changes are permitted when needed to
express per-execution ownership, construction, or lifecycle. Reuse existing
invocation factories and services where they suffice; do not add a clone
protocol or runtime ownership registry merely to claim an unenforceable
isolation guarantee.

## Additional API change: cancellation token last

Reorder the public canonical `DotNetRuntimeContext.Create` parameters to:

1. `environment`
2. `globals`
3. `functions`
4. `executionBudget`
5. `maximumTraversalDepth`
6. `maximumUserFunctionCallDepth`
7. `cancellationToken`

The private constructor already has the desired final order in the current
worktree; preserve the user's staged changes rather than rewriting them.
Keep existing parameter names, types, defaults, and meanings where possible.

Retain the exact old public signature as an `[Obsolete]` forwarding bridge,
including its parameter names and optional defaults. Already-compiled callers
bind to the old sequence ending in `CancellationToken, int`; removing it
would cause `MissingMethodException`. Forward to the canonical implementation
without duplicating validation or context construction.

Two overloads with the same optional parameter names can make abbreviated or
named calls ambiguous. Resolve this deliberately, using the repository's
existing `OverloadResolutionPriority` precedent if appropriate, rather than
shipping two ambiguous optional overloads. Check that the selected priority
does not make the new signature inaccessible, and document any compiler-version
constraints. Do not rename the bridge's parameters to hide ambiguity.

Migrate in-repository callers, test helpers, documentation, and the package
consumer template to the canonical order. Use `CancellationToken.None` for
explicit non-cancellable arguments. Retain focused coverage of the old
positional order and precompiled binding, calls omitting optional arguments,
named arguments (including cancellation/depth), and the new full order.
The obsolete bridge is a supported compatibility entry point, not part of the
previous obsolete-API removal.

## Implementation sequence and dependencies

### 1. Establish contracts and baseline

- Read current instructions and dirty/staged changes; preserve work outside
  this implementation, especially existing runtime-constructor and
  standard-library test edits.
- Inventory public APIs, fingerprints, all supported execution paths, adapter
  contracts, versioned readers/writers, and test fixtures.
- Establish current build/tests without implicit restores. Resolve and verify
  the confirmed `0.5.0-alpha.2` base before preparing `0.5.0-alpha.3` notes.
- Finalize the binding-mutability API representation and the unambiguous `Create`
  overload arrangement before implementing the dependent surfaces.

### 2. Core declarations, profiles, and fingerprints

- Extend `GlobalSymbol`, `EnvironmentBuilder.AddGlobal`, schema composition,
  and relevant standard-library declaration paths with explicit mutability.
  Keep ordinary and standard-library globals read-only unless opted in.
- Reject mutable globals when constructing an environment targeting an older
  version; retain the restriction when composing schemas.
- Add the local-default feature to `LanguageProfile`, its builder, validation,
  standard profiles, and profile serialization/configuration.
- Include semantic mutability capabilities in environment fingerprints and
  `DefaultLocalsMutability` in profile fingerprints using a uniform canonical
  representation across supported language versions. Accept resulting
  fingerprint changes even for earlier targets whose language behavior is
  unchanged, consistently with previous fingerprint extensions. Do not add
  legacy canonicalization branches to preserve their previous hashes.
  Document invalidation of affected caches and the requirement to regenerate
  persisted compilation artifacts explicitly.
- Record additions and intentional replacements in `PublicAPI.Unshipped.txt`
  without rewriting shipped baselines before publication.

### 3. Parser, binding, flow, and semantic model

- Extend local, parameter, object-property type, and literal syntax nodes to
  retain the explicit modifier token and span, distinguishing absence from
  redundant `%`/`$`.
- Parse `%` contextually, retain arithmetic remainder, and diagnose duplicate,
  conflicting, misplaced, and unavailable-version modifiers.
- Keep catch variables modifier-free and intrinsically read-only.
- Resolve effective local mutability from explicit syntax first, then the
  profile default. Parameters default read-only regardless of that feature.
- Bind assignments to mutable parameters and globals using their proper
  identities; preserve local flow rules and avoid local-only casts or slot
  assumptions for the new assignment targets.
- Do not infer the contents of mutable globals across calls/branches or
  constant-fold their reads as immutable values.
- Update semantic read/write roles, classified hover, modifier hover spans,
  and declaration display while retaining name-only navigation identities.

### 4. Portable IR and MuIR 3

- Reuse slot mutability to represent mutable parameters, revising validation
  and flow rules that currently require parameter slots to be read-only.
  Parameters are assigned at entry; mutable ones permit subsequent writes.
- Introduce an explicit global-store instruction with stable provider identity,
  source operand, and source span; update all instruction visitors, type
  projection, optimizations, read/write accounting, and validators.
- Validate global existence, type, capability, and target language version
  against the environment, including hand-built IR.
- Introduce MuIR 3 for the new required executable global-store construct and
  changed parameter-mutability semantics. Do not silently extend the frozen
  MuIR 2 wire contract.
- Make the current writer canonicalize to version 3 and retain readers for
  formats 1 and 2, including existing name/region conversions. Old formats
  must not accept version-3-only instructions or mutable parameter semantics.
  Keep historical fixtures rather than rewriting them all as new output.
- Write only canonical MuIR 3. Do not introduce downlevel output or a target
  format selector; retain reading of MuIR 1, 2, and 3.

Core contracts precede steps 3 and 4; .NET execution changes depend on the IR
shape. Nested functions and new shadowing are not prerequisites.

### 5. Runtime, provider integration, and execution lifecycle

- Replace frozen global-value storage with per-context binding state while
  keeping the environment/schema immutable and separate from runtime values.
- Implement checked global reads/writes; reject absent globals, incompatible
  values, and unauthorized stores through normal runtime error mechanisms.
- Validate every declared initial global before executing the outermost entry,
  even when unused; do not defer initial presence/type validation to reads.
- Update both ordinary exported delegates and exception-region interpretation,
  parameter-slot storage, and user-function execution. Reentry must share the
  same global cells and execution accounting.
- Enforce outermost execution lifetime consistently through result-returning
  and exception-based delegates, including cancellation/provider failures.
- Keep provider values direct and execution-owned by contract, preserving
  adapter identity, mutation capabilities, cycles, and aliases.
- Implement the canonical `Create` order and obsolete bridge; migrate callers
  and helpers without changing optional limits or cancellation propagation.

### 6. Editor, configuration, specification, and release governance

- Add the local-default setting and global mutability to workspace JSON
  parsing/schema, validation, and configuration documentation. Older-version
  invalid global declarations must surface configuration diagnostics.
- Update TextMate fallback where necessary and compiler-driven highlighting,
  hover, navigation/write roles, MuIR 3 opcode documentation, and consulted
  document support.
- Update the relevant language sections for variables/scope, functions,
  object types/literals, diagnostics, profiles, grammar, and host values.
  Present 1.3 as the normative baseline and older versions as compatibility
  variants; put historical changes in the language changelog.
- Update IR/MuIR and hosting/provider documentation, existing samples, roadmap,
  package release notes, and migration guidance consistently.
- Document binary/source/behavioral API changes, the `Create` bridge, lifecycle
  restrictions, fingerprint changes, and MuIR 3 adoption.
- Run compatibility checks against the selected published package baselines;
  add only necessary targeted suppressions for documented intentional breaks.
  Leave the preserved `Create` signature in the shipped API baseline.

## Focused acceptance coverage

| Area | Required cases |
|---|---|
| Modifiers | Unmodified, `%`, and `$` locals/parameters/type and Full-literal properties; redundant forms; conflicts/repetition; optional/quoted/open properties; Legacy literal properties reject both modifiers; remainder operator unaffected |
| Local default | Flag on/off; explicit modifiers override; top-level, block, and `for` locals; catch/parameter/property/global defaults unchanged |
| Compatibility | Old syntax and defaults unchanged; old declaration modifiers rejected; feature dormant before 1.3; any mutable global invalid before 1.3 even if unused |
| Flow | Read-only uninitialized local assigned once; repeated writes and loops retain existing diagnostics; mutable parameter rebind leaves caller binding unchanged |
| Globals | Default read-only; permitted repeated mutable writes; all initial declarations validated before source/provider execution, including unused globals; type mismatch; missing initial value; all functions see updates; no source/profile permission escalation |
| Runtime paths | Ordinary export, exception regions, user calls, provider reentry, normal and error exits, cancellation, shared budget and call-depth limits |
| Isolation contract | Independent host-created contexts/graphs; no input-map write-back; intra-execution aliases/cycles and provider return-of-argument preserved; deeply immutable sharing allowed |
| Lifetime | New context for a new execution; completed context rejected; active synchronous reentry allowed; provider invocation context does not outlive its call |
| IR/MuIR | Global-store validation; mutable parameter entry assignment/writes; formats 1/2 remain readable; version-3 round trips; older formats reject new constructs |
| Provider values | Existing factories/adapters and standard library obey the common execution ownership contract, including mutable values reachable through results/errors |
| Editor | `%` roles and spans; `%` remainder retained; `$` read-only hover; mutable parameter/global write occurrences; JSON flag/global capability diagnostics; MuIR 3 consultation |
| `Create` | New token-last order; old full positional binary binding; omitted/default arguments; named arguments; no overload ambiguity; bridge forwards all limits/token unchanged |

Do not add tests asserting that the runtime discovers arbitrary external
sharing or clones values: those guarantees are deliberately outside its
responsibility. Use a few focused cases in existing suites, not broad
constant/accessor tests.

## Validation and completion

- Run targeted parser/binder/flow/runtime tests first, then the full Debug and
  Release cross-platform suites with builds/tests using `--no-restore`.
- Build affected assemblies with PublicApiAnalyzers enabled and verify the
  public API delta, including the obsolete bridge. Use locked restore
  separately only when baseline/dependency assets are required.
- Pack against dynamically resolved published predecessors, verify exact
  packages and consumer compilation/execution with `eng/internal/Verify-Packages.ps1`,
  and exercise both `Create` signatures without hiding intentional warnings.
- Build documentation with warnings as errors, and build/verify the Windows
  VSIX containing the updated language server.
- Inspect the final diff for unrelated edits, preserved source-language
  compatibility, lost identity/capabilities, or reset-on-reentry behavior.
  Preserve per-file encoding and line endings and follow the NUnit constraint
  formatting exception.
- Clean only temporary artifacts created for this work. Do not stage, commit,
  push, tag, or publish unless separately requested.
