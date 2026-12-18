# 10. Statements

## 10.1. Statement categories

Program mode supports:

- block statements;
- local variable declarations;
- local assignments;
- property assignments;
- array element assignments;
- property removal;
- call statements;
- conditional statements;
- `while` statements;
- `for` statements;
- `break`;
- `continue`;
- `return`;
- protected statements;
- `throw`;
- empty statements.

An explicit empty statement produces a redundant-empty-statement warning unless it is used directly as the body of an `if`, `else`, `while`, or `for` statement. Empty statements synthesized during syntax-error recovery do not produce this warning.

## 10.2. Semicolons

Semicolons are mandatory for simple statements.

Blocks and control-flow statements do not require a trailing semicolon.

Type declarations end at their closing brace.
A following semicolon is an ordinary empty statement, produces the usual
warning, and prevents further top-level declarations.

> [!EXAMPLE]
> ```mulang
> var value = 1;
> if (value > 0) {
>     value = value + 1;
> }
> ```

> [!EARLIER]
> Language version 1.2 requires a terminating semicolon as
> part of each type declaration. Versions 1 and 1.1 do not support source type
> declarations.

## 10.3. Blocks

A block contains zero or more statements enclosed in braces.

A block establishes a lexical scope.

> [!EXAMPLE]
> ```mulang
> {
>     var temporary = 1;
> }
> ```

## 10.4. Variable declarations

A variable declaration introduces one local variable.

Multiple declarators in one statement are not supported.

The variable is not in scope within its own initializer.

A declaration without an initializer MUST have an explicit type annotation and is subject to definite-assignment analysis.

A declaration name followed by `%` explicitly introduces a mutable local;
`$` explicitly introduces a read-only local. Without a modifier, the
local-default profile setting applies, as defined in
[Section 6.1](06-variables-and-scope.md#61-local-variables).

A local variable declaration cannot be used directly as the embedded statement of an `if`, `while`, or `for`. It MUST be enclosed in a block.

> [!EXAMPLE]
> This form is valid:
>
> ```mulang
> if (true) {
>     var value = 1;
> }
> ```

## 10.5. Assignment statements

Assignment is a statement and does not produce a value.

Valid assignment targets are:

- a mutable local variable;
- an explicitly mutable user-function parameter;
- a host-declared mutable global;
- a read-only local variable that is not already assigned on any incoming control-flow path and whose assignment cannot reach a loop back-edge that retains the same variable instance;
- a known or dynamic object property;
- an array element.

The availability of object-property and array-element assignment depends on the language profile as defined in [Section 14.5](14-language-profiles.md#145-mutations). Dynamic object-property assignment additionally depends on [Section 14.4](14-language-profiles.md#144-open-objects).

The intrinsic `length` property of strings and arrays is not an assignment target.

An element accessed through a read-only array type is not an assignment target, independently of the language profile's mutable-array mutation setting.

A statically known read-only object property is not an assignment target,
including an absent read-only optional property.

Read-only parameters and globals cannot be assigned. Parameter rebinding
affects only the callee; global rebinding is shared within the current
execution. Neither requires an object/array mutation feature flag.

The assigned value MUST be statically assignable to the target type.

A host-provided object or array MAY reject property or element mutation even when it is statically valid. Such rejection produces a runtime error.

Compound assignments are not supported.

> [!EXAMPLE]
> For example, array element assignment is a statement:
>
> ```mulang
> var values = [1, 2];
> values[0] = 3;
> ```
>
> The expression form `values[0] = 3` cannot be nested inside another expression.

## 10.6. Property removal

Property removal uses postfix `~` followed by a semicolon.

The availability of property removal depends on the language profile as defined in [Section 14.5](14-language-profiles.md#145-mutations). Removal through the additional-property space of an open object additionally depends on [Section 14.4](14-language-profiles.md#144-open-objects).

The operand MUST be a property access or string-keyed element access.

The selected property MUST be statically known to be removable because:

- it belongs to the additional-property space of an open structured object; or
- it belongs to an `object` value; or
- it is a known optional property.

A known required property cannot be removed.

A known read-only property cannot be removed, regardless of optionality.

Array elements cannot be removed with this statement.

The intrinsic `length` property of strings and arrays cannot be removed.

Removal of an absent property produces a runtime error.

A host-provided object MAY reject removal from an otherwise valid dynamic property target. Such rejection produces a runtime error.

Property removal has no value and cannot occur inside an expression.

> [!EXAMPLE]
> For example, this program removes an additional property and returns `false`:
>
> ```mulang
> var item = @{ };
> item.value = 1;
> item.value~;
> return item has "value";
> ```

> [!EXAMPLE]
> A property declared as required by the literal cannot be removed:
>
> ```mulang-invalid
> var item = @{ value = 1 };
> item.value~;
> ```
>
> This program is invalid even though the object is open.

## 10.7. Call statements

A call statement consists of a function call followed by a semicolon.

The return value of a non-void function is discarded.

No other expression can be used as a statement.

> [!EXAMPLE]
> Given a host function `log(int): void`, this is a valid call statement:
>
> ```mulang
> log(42);
> ```

## 10.8. Conditional statements

An `if` condition MUST satisfy the selected condition semantics in [Section 14.8](14-language-profiles.md#148-conditions).

The `else` branch is optional and associates with the nearest unmatched `if`.

> [!EXAMPLE]
> Given a host global `condition: bool`:
>
> ```mulang
> if (condition) {
>     return 1;
> } else {
>     return 0;
> }
> ```

## 10.9. While statements

A `while` condition MUST satisfy the selected condition semantics in [Section 14.8](14-language-profiles.md#148-conditions).

The availability of `while` statements depends on the language profile as defined in [Section 14.2](14-language-profiles.md#142-loops-and-loop-control).

The condition is evaluated before every iteration.

> [!EXAMPLE]
> ```mulang
> var value = 0;
> while (value < 3) {
>     value = value + 1;
> }
> return value;
> ```

## 10.10. For statements

The `for` statement contains an initializer clause, a condition clause, and an iterator clause, separated by semicolons and enclosed in parentheses.

The availability of `for` statements depends on the language profile as defined in [Section 14.2](14-language-profiles.md#142-loops-and-loop-control).

The initializer MAY be:

- absent;
- one local variable declaration;
- one assignment statement without its terminating semicolon;
- one function call without its terminating semicolon.

The condition MAY be absent. An absent condition is equivalent to `true`.

A present condition MUST satisfy the selected condition semantics in [Section 14.8](14-language-profiles.md#148-conditions).

The iterator MAY be:

- absent;
- one assignment statement without its terminating semicolon;
- one function call without its terminating semicolon.

The `for` initializer establishes a scope containing the condition, iterator, and body.

Multiple comma-separated initializers or iterators are not supported.

> [!EXAMPLE]
> ```mulang
> var total = 0;
> for (var index = 0; index < 3; index = index + 1) {
>     total = total + index;
> }
> return total;
> ```

## 10.11. Break and continue

`break` and `continue` are valid only within `while` or `for`.

Each statement MAY include one positive integer literal indicating the number of enclosing loops affected. The literal defaults to `1` when omitted and MUST NOT exceed the number of loops enclosing the statement.

The availability of explicit loop-control levels depends on the language profile as defined in [Section 14.2](14-language-profiles.md#142-loops-and-loop-control).

`break` terminates the selected enclosing loop.

`continue` begins the next iteration of the selected enclosing loop.

When the selected loop is a `for` statement, `continue` transfers control to that loop's iterator before reevaluating its condition.

> [!EXAMPLE]
> This program uses an explicit level to leave both loops:
>
> ```mulang
> while (true) {
>     while (true) {
>         break 2;
>     }
> }
> return 0;
> ```

## 10.12. Return

`return` exits the current user-defined function or the top-level program.

User-defined function return contracts are specified in [Section 7.5](07-user-defined-functions.md#75-returns-and-control-flow).

A non-void function or program requires a return expression assignable to its declared result type.

A void function or program permits only `return` without an expression.

Every reachable path of a non-void function or program MUST return a value.

`break` and `continue` cannot cross a function boundary.

> [!EXAMPLE]
> Given a host global `condition: bool`, both reachable paths in this program return a value:
>
> ```mulang
> if (condition) {
>     return 1;
> }
> return 0;
> ```

## 10.13. Protected statements

Protected statements are available when source-level exception handling is
enabled by the selected language profile.

A protected statement consists of a `try` block followed by one `catch` clause,
one `finally` clause, or both. When both are present, `catch` MUST precede
`finally`. Multiple handlers, filters, and multiple cleanup clauses are not
supported.

> [!EXAMPLE]
> This function handles a catchable runtime error and returns its stable code:
>
> ```mulang
> func readFirst(values: int[]): string {
>     try {
>         var value = values[0];
>         return "ok";
>     } catch (failure) {
>         return failure.code;
>     }
> }
> ```

The catch parameter is optional. When present, it is a read-only local with
type `error` and is in scope only within the handler. Neither `%` nor `$` is
permitted on its declaration, independently of the local-default setting.

> [!EXAMPLE]
> Given a host function `update(): void`, this handler intentionally ignores
> the error value:
>
> ```mulang
> try {
>     update();
> } catch {
>     return;
> }
> ```

Only runtime errors explicitly marked as catchable enter a handler.
Cancellation, resource exhaustion, incompatible environments, runtime-contract
failures, unexpected provider failures, and internal failures bypass both
`catch` and `finally`.

Completed side effects are not rolled back when an error is caught.

A `finally` block executes after normal or catchable abrupt completion of the
protected block and, when present, its handler. It executes before a pending
return or loop transfer leaves the protected statement. A catchable error from
a handler also executes the associated cleanup before propagating.

If `finally` completes normally, the pending completion continues. An error
raised by `finally` replaces any pending normal completion, return, loop
transfer, or error. The replaced completion does not become the public
`cause` automatically.

> [!EXAMPLE]
> Given a host function `recordCompletion(): void`, this function always
> records completion before returning:
>
> ```mulang
> func readFirst(values: int[]): int {
>     try {
>         return values[0];
>     } finally {
>         recordCompletion();
>     }
> }
> ```

`return` is invalid anywhere within a `finally` block, including nested blocks
and loops owned by that cleanup. `break` and `continue` may target a loop
declared within the same `finally`, but MUST NOT target a loop outside it.

> [!EXAMPLE]
> Given a host function `update(): void`, the following cleanup is invalid
> because its return would replace the pending completion through ordinary
> control flow:
>
> ```mulang-invalid
> try {
>     update();
> } finally {
>     return;
> }
> ```

> [!EXAMPLE]
> Given a host global `condition: bool` and host function `update(): void`, the
> following transfer is also invalid because it leaves a loop declared outside
> the cleanup:
>
> ```mulang-invalid
> while (condition) {
>     try {
>         update();
>     } finally {
>         break;
>     }
> }
> ```

The catch parameter and the current error available to rethrow are not visible
in a sibling `finally` block.

> [!EARLIER]
> Language versions 1 and 1.1 do not support protected
> statements or source-level exception handling.

## 10.14. Throw

`throw` with an expression raises a new catchable application error. Its
operand MUST be structurally compatible with an error prototype containing:

- required `code: string`;
- required `message: string`;
- optional `cause`, whose value is `null`, an `error`, or another compatible
  error prototype;
- optional `data: unknown?`.

The operand may be an object literal or another expression with a compatible
structured-object type. Additional properties do not make the prototype
incompatible. An additional property written directly in an object literal
produces a warning because the runtime ignores it without evaluating, reading,
or copying it.

> [!EXAMPLE]
> Given a local `value: unknown?`, this statement raises an application error
> with preserved data:
>
> ```mulang
> throw {
>     code = "invalid-value",
>     message = "The value is invalid.",
>     data = value,
> };
> ```

The runtime copies `code` and `message`, assigns category `application`, adds
the throw span and MuLang stack, recursively normalizes a prototype cause, and
preserves the identity and mutability of a present `data` value. The resulting
`error` is not a mutable alias of the prototype.

> [!EXAMPLE]
> This prototype is invalid because `message` is missing:
>
> ```mulang-invalid
> throw {
>     code = "invalid-value",
> };
> ```

Within a `catch`, `throw;` rethrows the same current error. It is invalid
outside a handler, including in the associated `finally`.

> [!EXAMPLE]
> Given host functions `update(): void` and `record(error): void`, this handler
> observes and then rethrows the original error:
>
> ```mulang
> try {
>     update();
> } catch (failure) {
>     record(failure);
>     throw;
> }
> ```
