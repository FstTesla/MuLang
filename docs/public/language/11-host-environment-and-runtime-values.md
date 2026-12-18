# 11. Host environment and runtime values

## 11.1. Static environment

The host supplies an immutable static environment containing:

- global variable declarations;
- function declarations;
- structured object declarations.

Each global declaration specifies a stable provider identifier, a source name,
a type, and binding mutability. Read-only is the default (`IsMutable = false`).
An environment containing any mutable global MUST be rejected for language
versions before 1.3, even if the program never uses that global.

Every structured object type referenced directly or indirectly by a global, function parameter, function return type, array element, nullable type, or structured property MUST be registered in the static environment. Every reference to the same stable type identifier MUST resolve to the same declaration.

Structured object declarations MAY be self-recursive or mutually recursive. The complete declaration graph MUST be available before compilation begins, and no partially defined declaration is observable.

Profile compatibility requirements for open structured types are defined in [Section 14.4](14-language-profiles.md#144-open-objects).

Source names are resolved exclusively against declarations in the source program and the static environment.

Source-declared types are not added to the static environment. They share the
program-wide type namespace with host declarations for conflict detection, but
the environment fingerprint remains independent from source declarations.
Source and host types may be structurally compatible.

> [!EXAMPLE]
> For example, this expression is valid only if the static environment declares globals named `price` and `taxRate` with compatible numeric types:
>
> ```mulang
> price * taxRate
> ```

## 11.2. Execution environment

Execution receives an environment compatible with the static environment used during compilation.

The execution environment supplies:

- global values;
- implementations of host-provided functions;
- representations of object and array values;
- cancellation state;
- execution-limit state.

The execution environment MUST expose no source-level operation that was not declared by the static environment or required by this specification.

Source type names require no runtime registration or reflection. Execution
observes only the resulting structural shape and capabilities.

The host is trusted. A MuLang type restricts operations available to MuLang source but does not restrict operations that the host itself may perform on a value.

> [!EXAMPLE]
> If the static environment declares `next(int): int`, source may call only that declared operation:
>
> ```mulang
> next(41)
> ```
>
> Other methods or members of the host implementation are not implicitly visible.

Provider functions are synchronous. A provider invocation MAY receive an
invocation-scoped runtime context exposing:

- cancellation observation;
- runtime object and array kind checks;
- read-only array inspection;
- object property enumeration and reads;
- object and array mutation attempts;
- construction of validated arrays, structured objects, and error values;
- MuLang structural equality;
- MuLang identity equality;
- reporting of expected application failures at the provider call span.

These services MUST use the same value adapters, structural semantics,
execution controls, and runtime-error model as ordinary MuLang execution. An
invocation context MUST NOT remain usable after its provider invocation
completes. Values created through the context MUST conform to the supplied
array or structured-object type. Array mutability is determined by its array
type, and object mutation is subject to the object's declared capabilities.
Mutation methods report rejection without converting it into an exception.
Provider operations and factory enumeration participate in cancellation and
resource-budget accounting.

Object-property name enumeration is lazy. Acquiring the enumeration and
advancing it are independently subject to execution controls, and an enumerator
cannot be advanced after the provider invocation completes.

A provider-reported application failure is distinct from an unexpected
exception thrown by the provider implementation. The former is a catchable
`Application` error; the latter is an uncatchable `Provider` error.

### 11.2.1. Execution lifetime and initialization

One `DotNetRuntimeContext` serves one independent outermost execution.
Before any source code or source-triggered provider call runs, the runtime
MUST validate the presence and recursive type conformance of every declared
initial global, including unused declarations. This work consumes the
applicable cancellation, budget, and traversal limits; hosts MUST account for
its cost even for a program that never reads globals. Globals are initially
assigned bindings, not uninitialized local slots.

All functions within that execution share its global binding state.
Synchronous provider reentry on the active context is part of the same
execution and shares globals, budget, cancellation, and user-function
call-depth accounting. It MUST NOT repeat initialization or reset accounting.
Only active synchronous provider reentry is supported; an unrelated or
concurrent invocation is not reentry.

The outermost exit completes the context on success or failure, including
cancellation and provider failures. A later independent execution MUST use a
fresh context. Reusing a completed context, concurrent entry, or improper
reentry produces the uncatchable `RuntimeContract` error `MUL6019`
(`DotNetRuntimeErrorCodes.InvalidExecutionContext`).
The result-returning and exception-based delegates enforce the same lifecycle.

An invocation context created directly for a standalone provider or
standard-library call is scoped to that invocation, not an exemption from
ownership or accounting rules. It cannot be used after disposal or completion
to continue an execution.

### 11.2.2. Value ownership and isolation

The host and providers MUST supply independent mutable value graphs for
distinct executions. This includes initial globals, values reachable through
adapters, provider results, and mutable values introduced through application
error data or causes. A fresh wrapper around shared mutable backing storage
does not satisfy this requirement. Providers MUST NOT retain execution-owned
mutable values for reuse in another execution; retaining and returning them
within the same execution is permitted.

The runtime does not clone values, discover external sharing, or maintain an
ownership registry. Aliases, cycles, adapter identity, return-of-argument, and
repeated returns of the same object within an execution are preserved. No
fresh allocation per provider call is required. Genuinely immutable values
may be shared only when they cannot expose reachable shared mutable state;
a read-only binding or shallow read-only view is not sufficient.

Binding writes are not propagated to host input collections. The host MUST
also ensure that object and array adapters cannot mutate backing data shared
with another execution or unrelated host inputs. Completed writes are not
automatically rolled back on application errors.

This is a trusted embedding contract, not a sandbox against incorrect or
malicious providers. Runtime type/capability validation, cancellation,
budgeting, invocation lifetime, and error reporting remain enforced.
Providers remain responsible for their external side effects.

These lifetime, initialization, and ownership rules apply uniformly to every
supported language version; only permission to declare mutable globals is
specific to 1.3.

## 11.3. Environment compatibility

An executable result MUST be associated with the static environment against which it was compiled.

Execution MUST be rejected when declarations that can affect compilation are incompatible. Relevant declarations include names, types, function signatures, object schemas, and mutability capabilities.

Mutable and read-only array types and object-property capabilities are distinct
for compatibility purposes.
Global binding mutability is also identity-bearing.
The language version and the presence of `primitive` in any recursively
referenced type also contribute to compatibility.

Adding global mutability and the local-default profile setting changes the
uniform environment/profile fingerprint representation for all supported
language versions, including explicit older targets with unchanged language
semantics. Hosts MUST invalidate affected caches and regenerate persisted
compilation artifacts produced by earlier packages. Reading an old MuIR file
does not migrate its embedded fingerprints.

> [!EXAMPLE]
> For example, an executable compiled against a global `values: int[]` cannot be executed with an environment that redeclares the global as `values: int[]$`.

## 11.4. Boundary values

Host-specific values MUST cross the MuLang boundary through explicit representations of the operations required by their declared MuLang types. They MUST NOT acquire object properties, array behavior, or callable behavior through implicit reflection or unrelated host-language conventions.

Global values, function arguments entering MuLang, and host-provided function results MUST conform recursively to their declared MuLang types.

A boundary value declared as `primitive` MUST be represented as a Boolean,
signed 64-bit integer, binary64 floating-point value, or string. No wrapper or
tagged union is introduced, and the concrete representation is preserved.

An object representation defines the applicable subset of:

- property presence and lookup;
- property assignment;
- property removal;
- property enumeration;
- logical identity.

A host value declared with read-only properties MUST preserve those restrictions
through every alias exposed to MuLang. An adapter MAY reject operations more
strictly than its static declaration.

An array representation defines:

- element reads;
- optional element writes;
- length;
- logical identity.

An array adapter MUST support reads at every index from zero up to, but not
including, its reported length. A successful read of a `null` element is
distinct from a failed read. In particular, [structural equality](09-operators.md#99-structural-equality)
requires successful reads of the elements it compares.

A value of type `T[]` MUST support element writes. A value of type `T[]$` requires only element reads. A mutable array MAY also be observed through a read-only view that preserves its logical identity.

A value declared as `error` MUST implement the host error-value contract. The
.NET contract is `IDotNetErrorValue`, which extends the object and
per-property-capability adapters and exposes the underlying `RuntimeError`.
The adapter MUST expose exactly the built-in error properties with read-only
capability. Error identity is the identity of the underlying `RuntimeError`,
not the adapter instance.

Boundary validation and deep value operations are subject to the execution controls defined in [Section 13](13-execution-controls.md).

Boundary representations do not define or customize truthiness. Determining truthiness MUST NOT enumerate properties or elements, read object members, or perform deep traversal.

The condition-semantics profile option and truthiness rules are defined in [Section 14.8](14-language-profiles.md#148-conditions).

A host-provided object or array MAY reject a mutation or removal at runtime. Previous completed side effects are not rolled back.

The .NET runtime's optional `IDotNetObjectPropertyCapabilities` interface exposes
known read-only capability for checked conformance. Literal objects implement it
and enforce required, optional, mutable, and read-only declarations internally.

MuLang provides no source-level operation for testing whether a specific property or array element is writable or whether a property is removable. `has` reports only property presence and does not imply either capability.

Portable IR may retain optional source names as non-semantic diagnostic
attributes. Runtime stack frames keep their portable function identifier and
may additionally display the source function name. Removing those attributes
does not change dispatch, execution, type compatibility, or catchability.

> [!EXAMPLE]
> A failure raised inside source function `calculate` may be displayed as
> `calculate` while its stack frame still exposes portable ID `user:0`.
>
> A host MUST NOT dispatch by the diagnostic name:
>
> ```mulang
> calculate
> ```
>
> The executable call continues targeting `user:0`; source names are not
> reflection or callable values.

> [!EXAMPLE]
> Given a host global `item: object`, this expression tests only whether the property is present:
>
> ```mulang
> item has "value"
> ```
>
> It does not guarantee that `item.value = 1;` or `item.value~;` will succeed.
