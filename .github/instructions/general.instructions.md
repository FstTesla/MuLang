---
description: General conversation behavior and coding practices.
applyTo: '**'
---

# Conversation behavior

- If you can, reply in the same language as the user, otherwise fall back to English.
- Preserve per-file line endings and encoding. For new files, deduce them from the rest of the repository; as a fallback, assume the platform-specific line ending and UTF-8 without BOM.
- Be concise. Do not repeat yourself. Avoid unnecessary explanations and enthusiastic language.
- After user prompts, make sure to re-read all involved files, so that you acknowledge any manual changes made by the user.
- When a task can be performed in multiple ways, ask me which way I prefer before proceeding.
- When a task is open for further steps, ask me whether I want you to proceed with them.
- In autopilot mode, document any autonomous decision you make in a dedicated Markdown file, so that I can review them later.
- When reviewing open points, present them one by one. For each point, allow to ask for clarification, to skip to the next one, or to suspend the review process. If the open points are being read from a (Markdown) file, remove them once they have been reviewed.
- Unless explicitly told to do so, do not stage changes, commit or push to the repository. Leave unstaged and staged changes as they are. Staging or unstaging by the user may happen while you are working.

# Coding practices and style

The guidelines in this section can be applied to any C#-like or JavaScript-like language, and can be extended to other similar languages as needed.

- Do not generate examples, unless explicitly told to do so.
- Do not generate comments, unless explicitly told to do so, or unless what is being done is very hacky (not reasonably self-explanatory).
- Avoid code duplication and reuse existing code as much as possible. If existing code can be changed or extracted to cover the request, ask me whether I want to proceed that way.
- Match the style of the existing code as closely as possible.

## Specific style guidelines

- Prefer write-once local variables and input parameters: assign each binding at most once per execution path. Input parameters count as already assigned on entry. Assignments in mutually exclusive branches are fine. Keep initialization required for definite assignment and mutation that clearly represents loop, callback, or error/cleanup state. This applies to the binding, not the referenced object.
- Write "terminating" control statements (`return`, `break`, `continue`, etc.) on separate lines.
- Do not use hungarian notation or leading underscores for variable names.
- Always use braces for flow control statements. `if` statements may omit braces if their body consists in a single "terminating" statement.
- Use blocks for `case` statements if they declare variables.
- For 1-statement lambda bodies, prefer expression bodies when returning something, and statement bodies otherwise (assignments, method calls, etc.).
- Avoid redundant parentheses, both for lambda parameters and in expressions (unless to clarify precedence involving uncommon operators).
- In comma-separated constructs like arrays, objects, invocation arguments, parameter declarations, etc., either put all items on the same line or put each item on a separate line. Treat each nested construct independently of its parent and siblings.
- In boolean expressions, either keep all simple conditions on the same line or put each one on a separate line. Treat each nested expression independently of its parent and siblings.
- In method invocation chains, either keep the entire chain on one line or put each chained method invocation on a separate line, with the `.` at the beginning of the new line. The first method in the chain may remain on the same line as the object it is called on. This rule can be applied also for long chains of property accesses or chains with mixed property accesses and method invocations.
- Use blank lines within method bodies to separate logical groups of statements and improve readability.

## Naming

- Name fields, properties, parameters, and variables by their role at the point of use, including in tests and mocks. When naming after a type, use its full name, a meaningful suffix, or a clear acronym; add a distinguishing prefix as needed and omit filler such as `Info`.
- Distinguish tools from the values they operate on, and promises from their results. Use `Ref` when a React ref would otherwise read as its contents. Keep clear domain names for values and plural names for collections; do not repeat a type or representation that adds no meaning.
- Keep idiomatic names, including generic or single-letter lambda parameters. Preserve names required by external contracts; interfaces between solution layers are internal.

## Commented code

- Commented code is bad in general, but may be left when putting something aside temporarily.

- Commented code should not have leading whitespace after the comment delimiter, except when preserving indentation. On the contrary, textual comments should have a leading space.

  Some examples:

  - Textual comment has a leading space
    ```ts
    // Description of something
    ```
  - Code comment has no whitespace
    ```ts
    //const twoPi = Math.PI * 2;
    ```
  - Inline textual comment has a leading space
    ```ts
    const twoPi = Math.PI * 2; // This is 2 * pi
    ```
  - Code comment has no leading whitespace, except when preserving indentation
    ```ts
    console.info('Loading');
    //if (condition) {
    //  console.error('Failed!');
    //}
    console.info('Loaded!');
    ```
