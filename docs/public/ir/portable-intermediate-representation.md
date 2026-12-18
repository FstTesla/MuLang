# Portable intermediate representation

The compiler MUST lower validated source into a runtime-independent typed intermediate representation before export.

When enabled by the selected language profile, the compiler MUST perform compile-time constant evaluation as defined in the [language specification](../language/08-expressions.md#811-compile-time-constant-evaluation) after binding and before lowering. Folded expressions are represented by ordinary typed IR constants; the IR does not require a distinct constant-expression form.

The portable IR compilation unit SHOULD contain:

- compilation mode metadata;
- the language-profile fingerprint;
- the environment fingerprint;
- a distinguished top-level entry function;
- zero or more user-defined functions;
- one function-global parameter, local, and temporary slot namespace per function;
- an explicit hierarchy of slot lifetime regions;
- an independent hierarchy of exception regions;

- constants;
- local slots;
- basic blocks;
- typed load and store instructions;
- global reads and explicit global stores;
- unified item reads, writes, removals, and presence tests for array elements
  and static or dynamic object properties;
- intrinsic string and array length reads;
- provider calls by stable symbolic identifier;
- user-defined calls by compiler-assigned stable identifier;
- implicit and contextual conversions;
- checked casts;
- explicit null tests, presence tests, and branches for null-coalescing
  evaluation and optional access;
- truthiness normalization from one non-void source slot to one `bool` destination slot;
- branches and jumps;
- returns;
- explicit error propagation and cleanup resumption;
- source-span associations.

The IR MUST encode evaluation order and short-circuit behavior explicitly.
`GetItem` reports an error on a null target or an absent property.
Optional source access uses `IsNull` for nullable targets and `HasItem` for
properties that may be absent. A failed presence test or a null target
branches to a path that assigns `null` without performing the read.
Unary plus has no IR operator because it never changes its numeric operand.
Comparisons with the `null` literal can use `IsNull` and, for inequality,
logical negation without allocating a slot of the internal null type.

`GetItem`, `SetItem`, `RemoveItem`, and `HasItem` take an `IrItemKey`, which is
either a static property name or a computed slot. The static type of the
target, ignoring nullability, selects array-element or object-property access.
`Length` reads the element count of an array or the Unicode scalar count of a
string.

The IR validator MUST require a truthiness-normalization destination to have type `bool`, its source to have a non-void type, both slots to exist, and the source to be definitely defined.

Every function has lifetime root region `0`. Every basic block and slot records
one owning lifetime region. Entering a non-root region through its entry block
creates a new semantic instance of every slot owned by that region. A slot is
visible only in blocks owned by its region or descendants.

Every slot records mutable or read-only capability. Parameter slots belong to
lifetime root region `0` and are implicitly defined at function entry.
Parameters are read-only by default; mutable parameters are permitted for a
1.3 environment and may subsequently be instruction destinations.
Read-only parameters cannot be instruction destinations. Temporary slots are mutable.
A read-only local may have no definition or mutually exclusive definitions,
but no path within one lifetime-region activation may define it twice. Leaving
and re-entering the owning region resets its definition state.

`StoreGlobal(Span, GlobalId, Source)` consumes a definitely assigned source slot
and rebinds the global identified by its stable provider ID. Validation MUST
require an existing mutable global, an assignable source type, and a language
target of at least 1.3. No mutation feature flag authorizes or disables this
binding write. An environment containing any mutable global is invalid before
1.3, including at compile, IR validation, and runtime boundaries. Exporters
MUST update the existing execution-local binding rather than creating a
missing one. Global loads MUST observe writes from all functions in the same
execution and cannot treat mutable bindings as immutable constants.

Exporters MAY reuse one physical storage location for every activation of a
scoped slot. They MUST NOT clear storage on region entry or use a value retained
from an earlier activation to satisfy definite assignment.

Array types transported through IR retain their read-only capability. Array creation records that capability, mutable-to-read-only conversions are representation-preserving, acquisition of mutable capability requires a checked conversion, and an array-element `SetItem` MUST be rejected when the target slot has a read-only array type.

The `primitive` intrinsic type is transported as an ordinary static type.
Constants stored under that static type retain a concrete Boolean, integer,
floating-point, or string value. Conversions to `primitive` preserve the value,
while checked casts and type tests inspect the concrete representation.

Conversion instructions use an explicit conversion kind that distinguishes checked casts from value conversions. Checked casts validate the same runtime conformance relation as type-test instructions and return the original runtime value unchanged. Value conversions may change representation where the language specifies an implicit, contextual, or compiler-required conversion. Statically guaranteed casts SHOULD lower directly to a typed copy rather than a conversion instruction.

Provider-call validation accepts arguments assignable through read-only array covariance.

Structured object types transported through IR MAY be self-recursive or mutually recursive. Structural equivalence and validation operate coinductively and MUST terminate for finite type graphs.

Structured object types in executable IR are purely structural. Lowering MUST
erase provider type IDs, language-facing type names, and
named-versus-anonymous origin from type identity while preserving openness,
properties, optionality, capabilities, and recursive edges. Provider symbol
IDs and the environment fingerprint remain unchanged.

The same rule applies to source-declared and inline object types. Only shapes
reachable from lowered function signatures, slots, constants, conversions,
type tests, object creation, arrays, or nested properties enter the projected
graph. Unused source declarations do not appear in portable IR. Reachable
source and provider type names MAY survive only as optional diagnostic
attributes; changing them does not change the projected structural graph or
executable behavior.

Portable IR exposes an immutable collection of standardized diagnostic
attributes. Initial targets are the program, functions, function-local slots,
and projected types. Attributes may preserve source names, qualified function
names, declaration spans, referenced provider-symbol names, and ordered type
aliases.

Compiler-produced declaration spans cover the complete function declaration,
the complete function-parameter declaration, or the explicit catch parameter.
A local-variable declaration span ends after its name, binding modifier, or
type annotation and excludes any initializer assignment and expression. The
compiler does not currently emit a source-document attribute.

Attributes are non-semantic. Removing every attribute MUST NOT change
validation of executable structure, environment compatibility, type identity
or assignability, control flow, dispatch, runtime conformance, cancellation,
resource accounting, or execution results. Validators separately reject
attribute targets that do not exist and malformed standardized payloads.

Structurally equivalent object types share executable type identity even when
their diagnostic alias lists differ. Projection merges aliases, removes
anonymous synthetic names, removes duplicates, and orders names ordinally.
Runtime diagnostics MAY prefer an attribute name while retaining the portable
function ID, slot ID, provider ID, or structural display as the authoritative
fallback.

`CreateObject` carries the complete structured object type separately from its
present property values. Values must be unique, declared or valid additional
open-object properties, and type-compatible. Every required property must be
present; optional properties may be omitted without synthesizing a value.
Object creation is the only instruction that may establish the initial value or
absence of a read-only property.

Property write and removal instructions MUST reject statically known read-only
properties. Required known properties MUST also be rejected by removal.

Runtime exporters MUST NOT perform name resolution, type inference, overload resolution, or high-level control-flow interpretation.

Exception regions are independent from lifetime regions. Each exception region
contains one protected component, an optional handler, and an optional cleanup,
and is either disjoint from or strictly nested within another exception region.
Component block collections contain direct members only. Every handler owns a
dedicated lifetime region and one read-only `error` slot.

`Throw` consumes an `error` slot. `Resume` is valid only in cleanup. `Jump`,
`Branch`, and `Return` derive the cleanup regions crossed by their selected
transfer from the exception-region hierarchy. Catchable errors select the
innermost applicable handler; uncatchable errors bypass handlers and cleanup.

Portable IR MAY be persisted and exchanged as a MuIR document with the `.muir` extension. MuIR is versioned independently from the MuLang language and profile versions. A host that reads MuIR MUST validate the reconstructed program against its selected environment through the ordinary IR validator before export or execution.

The normative MuIR version 3 format is defined in the [MuIR serialization format](muir-format.md).
The writer emits only version 3; versions 1 and 2 remain readable for
compatibility but reject global stores and mutable parameter semantics.
