# MuLang Language Specification

This document is a draft specification for MuLang language version 1.3. It defines source syntax and semantics independently of any implementation or host platform. Unless explicitly stated otherwise, the rules describe this version; differences in earlier versions are identified as compatibility variants.

The [language changelog](changelog.md) describes the additions and incompatibilities between language versions, separately from package releases.

The key words **MUST**, **MUST NOT**, **REQUIRED**, **SHOULD**, **SHOULD NOT**, and **MAY** are to be interpreted as normative requirements.

## Examples

Unless stated otherwise, examples use program mode and the standard language-version-1.3 profile. An example consisting of a single expression uses expression mode. Examples explicitly targeting an older version use that version's syntax and standard profile unless a custom setting is stated.

Text outside each code block identifies any required host declarations, expected result, compile-time diagnostic, or runtime error. Examples are informative; the surrounding rules remain normative.

## Contents

1. [Overview](01-overview.md)
2. [Source text and grammar notation](02-source-text-and-grammar.md)
3. [Lexical structure](03-lexical-structure.md)
4. [Types](04-types.md)
5. [Assignability and conversions](05-assignability-and-conversions.md)
6. [Variables and scope](06-variables-and-scope.md)
7. [User-defined functions](07-user-defined-functions.md)
8. [Expressions](08-expressions.md)
9. [Operators](09-operators.md)
10. [Statements](10-statements.md)
11. [Host environment and runtime values](11-host-environment-and-runtime-values.md)
12. [Errors and diagnostics](12-errors-and-diagnostics.md)
13. [Execution controls](13-execution-controls.md)
14. [Language profiles](14-language-profiles.md)
15. [Grammar summary](15-grammar-summary.md)
