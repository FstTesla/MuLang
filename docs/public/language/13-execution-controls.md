# 13. Execution controls

Execution MUST support cancellation.

Execution MUST support a configurable resource budget and a configurable maximum active user-function call depth.

The resource budget limits work performed by source evaluation, function calls, and recursive validation or traversal of values. Exhausting the budget produces a runtime error.

It includes eager validation of every declared initial global before the
outermost execution, including unused declarations. Synchronous provider
reentry shares the remaining budget and cancellation state without repeating
initialization.

Runtime services exposed to provider functions participate in the same resource
budget. Array reads, object-property reads or enumeration, and structural
operations MUST NOT provide an unmetered path around execution controls.
Each advancement of a provider-facing object-property enumeration consumes
budget and observes cancellation.

Counting Unicode scalar values for [string `length`](08-expressions.md#851-intrinsic-length)
at runtime MUST consume budget in proportion to the work performed and
observe cancellation during traversal. A length already computed by
[constant evaluation](08-expressions.md#811-compile-time-constant-evaluation)
requires no runtime traversal.

The exact accounting units are implementation-defined. For a given implementation, language version, profile, source program, input values, and host-function behavior, accounting MUST be deterministic.

Cancellation MUST be observed at deterministic safe points frequently enough to interrupt loops, calls, and deep value traversal. Observing cancellation produces a runtime error.

Provider functions receive the execution cancellation state through their
invocation context and SHOULD observe it during long-running host operations.

The call-depth limit counts active user-defined function invocations. The top-level program and host-provided function calls do not count toward the limit. Exceeding the limit produces a runtime error.
Active user-function frames remain counted across synchronous provider reentry;
reentry does not reset depth. A completed context cannot begin another
execution with fresh accounting; the host must construct a new one.

> [!EXAMPLE]
> For example, this program is valid source but eventually produces a call-depth runtime error unless execution is cancelled or its resource budget is exhausted first:
>
> ```mulang-runtime-error
> func recurse(): int {
>     return recurse();
> }
> return recurse();
> ```
>
> Similarly, this loop can be interrupted by cancellation or budget exhaustion:
>
> ```mulang-runtime-error
> while (true) {
> }
> ```
