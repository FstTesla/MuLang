# 15. Grammar

This grammar describes the complete syntax for MuLang language version 1.3.
A selected language profile may reject otherwise recognized function, loop,
mutation, open-object, trailing-comma, or exception-handling constructs as
defined in [Section 14](14-language-profiles.md).

> [!EARLIER]
> Language version 1.2 requires `program-root` to contain
> all type declarations before all function declarations, then statements, and
> requires a `";"` after the object body of every `type-declaration`. Language
> versions 1, 1.1, and 1.2 reject `%` declaration modifiers and both parameter
> modifiers. Their local-default setting is dormant. Language
> versions 1 and 1.1 do not define source type declarations, inline object types,
> `primitive`, `error`, or exception-handling syntax and always use legacy object
> literals. They treat `catch`, `error`, `finally`, `primitive`, `throw`, `try`,
> and `type` as identifiers. Version 1 also lacks read-only syntax and prefixed
> integer literals and treats `infty` and `nan` as identifiers.

The grammar uses the following notation: `=` defines a rule and `;` ends it;
`|` separates alternatives; parentheses group; `?`, `*`, and `+` denote zero or
one, zero or more, and one or more occurrences; `n * x` denotes exactly `n`
occurrences of `x`; and `x - y` denotes any `x` that is not also a `y`.
Quoted text denotes literal characters in the lexical grammar and tokens in the
syntactic and expression grammars.

## 15.1. Lexical grammar

```ebnf
source-text
    = (whitespace | token)* ;

whitespace
    = space | horizontal-tab | carriage-return | line-feed ;

token
    = identifier
    | keyword
    | integer-literal
    | float-literal
    | string-literal
    | punctuator ;

identifier
    = (identifier-start identifier-part*) - keyword ;

identifier-start
    = unicode-letter | "_" ;

identifier-part
    = identifier-start | unicode-decimal-digit ;

keyword
    = "as" | "bool" | "break" | "catch" | "continue" | "else" | "error"
    | "false" | "finally" | "float" | "for" | "func" | "has" | "if"
    | "infty" | "int" | "is" | "nan" | "null" | "number" | "object"
    | "primitive" | "return" | "string" | "throw" | "true" | "try"
    | "type" | "unknown" | "var" | "void" | "while" ;

integer-literal
    = decimal-integer-literal
    | binary-integer-literal
    | octal-integer-literal
    | hexadecimal-integer-literal ;

decimal-integer-literal
    = decimal-digit+ ;

binary-integer-literal
    = "0" ("b" | "B") binary-digit+ ;

octal-integer-literal
    = "0" ("o" | "O") octal-digit+ ;

hexadecimal-integer-literal
    = "0" ("x" | "X") hexadecimal-digit+ ;

float-literal
    = decimal-digit+ "." decimal-digit+ exponent?
    | decimal-digit+ exponent ;

exponent
    = ("e" | "E") ("+" | "-")? decimal-digit+ ;

binary-digit
    = "0" | "1" ;

octal-digit
    = binary-digit | "2" | "3" | "4" | "5" | "6" | "7" ;

decimal-digit
    = octal-digit | "8" | "9" ;

hexadecimal-digit
    = decimal-digit
    | "a" | "b" | "c" | "d" | "e" | "f"
    | "A" | "B" | "C" | "D" | "E" | "F" ;

string-literal
    = '"' (string-character | escape-sequence)* '"' ;

string-character
    = source-character - ('"' | "\" | carriage-return | line-feed) ;

escape-sequence
    = "\" ('"' | "\" | "n" | "r" | "t" | "0")
    | "\u" 4 * hexadecimal-digit
    | "\U" 8 * hexadecimal-digit ;

punctuator
    = "@{" | "$[" | "?.[" | "?." | "??" | "===" | "!==" | "==" | "!="
    | "<=" | ">=" | "<<" | ">>" | "&&" | "||"
    | "(" | ")" | "{" | "}" | "[" | "]" | "," | "." | ":" | ";" | "?"
    | "+" | "-" | "*" | "/" | "%" | "<" | ">" | "=" | "!" | "&" | "^"
    | "|" | "~" | "$" ;
```

`source-character` is any Unicode scalar value. `space`, `horizontal-tab`,
`carriage-return`, and `line-feed` are U+0020, U+0009, U+000D, and U+000A.
`unicode-letter` is any character in Unicode general category L, and
`unicode-decimal-digit` is any character in general category Nd.

Tokens are formed from the longest matching character sequence, so `===` is a
single token rather than `==` followed by `=`. An identifier that exactly
matches a keyword is a keyword. A `0` followed by a base prefix forms one
integer-literal token together with all immediately following letters and
digits; any of them outside the selected base is a lexical error. `[` followed
by `]` always forms two tokens. A character that cannot start a token is a
lexical error.

## 15.2. Syntactic grammar

Type and function declarations are top-level and precede all statements.
A type declaration ends at its closing brace; a following `";"` is an ordinary
empty statement and starts the statement section.

```ebnf
expression-root
    = expression end-of-file ;

program-root
    = (type-declaration | function-declaration)* statement* end-of-file ;

type-declaration
    = "type" identifier object-type-body ;

function-declaration
    = "func" identifier
      "(" parameter-list? ")"
      ":" function-return-type
      block ;

parameter-list
    = parameter ("," parameter)* ;

parameter
    = identifier binding-modifier? ":" type ;

binding-modifier
    = "%" | "$" ;

function-return-type
    = type
    | "void" ;

statement
    = block
    | variable-declaration ";"
    | assignment ";"
    | removal ";"
    | call-expression ";"
    | if-statement
    | while-statement
    | for-statement
    | try-statement
    | throw-statement ";"
    | "break" integer-literal? ";"
    | "continue" integer-literal? ";"
    | return-statement ";"
    | ";" ;

block
    = "{" statement* "}" ;

variable-declaration
    = "var" identifier binding-modifier?
      (":" type ("=" expression)?
      | "=" expression) ;

assignment
    = assignable "=" expression ;

assignable
    = identifier
    | property-access
    | element-access ;

removal
    = removable "~" ;

removable
    = property-access
    | element-access ;

if-statement
    = "if" "(" expression ")" statement
      ("else" statement)? ;

while-statement
    = "while" "(" expression ")" statement ;

for-statement
    = "for" "(" for-initializer? ";"
                expression? ";"
                for-iterator? ")"
      statement ;

for-initializer
    = variable-declaration
    | assignment
    | call-expression ;

for-iterator
    = assignment
    | call-expression ;

return-statement
    = "return" expression? ;

try-statement
    = "try" block
      (catch-clause finally-clause?
      | finally-clause) ;

catch-clause
    = "catch" ("(" identifier ")")? block ;

finally-clause
    = "finally" block ;

throw-statement
    = "throw" expression? ;

type
    = primary-type nullable-suffix?
      (array-suffix read-only-suffix? nullable-suffix?)* ;

primary-type
    = "bool"
    | "int"
    | "float"
    | "number"
    | "primitive"
    | "error"
    | "string"
    | "unknown"
    | "object"
    | named-type
    | object-type-body ;

named-type
    = source-type-name
    | host-type-name ;

object-type-body
    = closed-object-type
    | open-object-type ;

closed-object-type
    = "{" object-type-property-list? "}" ;

open-object-type
    = "@{" object-type-property-list? "}" ;

object-type-property-list
    = object-type-property ("," object-type-property)* ","? ;

object-type-property
    = (identifier | string-literal) binding-modifier? "?"? ":" type ;

array-suffix
    = "[" "]" ;

read-only-suffix
    = "$" ;

nullable-suffix
    = "?" ;
```

Catch variables accept no binding modifier. An `assignable` or `removable`
target MUST NOT contain an optional property or element access anywhere in its
target chain. `source-type-name` and `host-type-name` are identifiers naming a
source-declared or host-defined type, and `end-of-file` denotes the end of the
token sequence.

## 15.3. Expression grammar

Precedence and associativity follow
[Section 9.2](09-operators.md#92-precedence): each rule below binds more
tightly than the rules above it.

```ebnf
expression
    = conditional-expression ;

conditional-expression
    = coalescing-expression ("?" expression ":" expression)? ;

coalescing-expression
    = logical-or-expression ("??" coalescing-expression)? ;

logical-or-expression
    = logical-and-expression ("||" logical-and-expression)* ;

logical-and-expression
    = bitwise-or-expression ("&&" bitwise-or-expression)* ;

bitwise-or-expression
    = bitwise-xor-expression ("|" bitwise-xor-expression)* ;

bitwise-xor-expression
    = bitwise-and-expression ("^" bitwise-and-expression)* ;

bitwise-and-expression
    = equality-expression ("&" equality-expression)* ;

equality-expression
    = relational-expression (equality-operator relational-expression)? ;

equality-operator
    = "==" | "!=" | "===" | "!==" ;

relational-expression
    = conversion-expression
      (relational-operator conversion-expression
      | "has" conversion-expression
      | "is" operator-type)? ;

relational-operator
    = "<" | "<=" | ">" | ">=" ;

conversion-expression
    = shift-expression ("as" operator-type)* ;

shift-expression
    = additive-expression (("<<" | ">>") additive-expression)* ;

additive-expression
    = multiplicative-expression (("+" | "-") multiplicative-expression)* ;

multiplicative-expression
    = unary-expression (("*" | "/" | "%") unary-expression)* ;

unary-expression
    = ("+" | "-" | "!" | "~") unary-expression
    | postfix-expression ;

postfix-expression
    = primary-expression
    | call-expression
    | property-access
    | element-access
    | optional-property-access
    | optional-element-access ;

call-expression
    = postfix-expression "(" argument-list? ")" ;

argument-list
    = expression ("," expression)* ;

property-access
    = postfix-expression "." identifier ;

element-access
    = postfix-expression "[" expression "]" ;

optional-property-access
    = postfix-expression "?." identifier ;

optional-element-access
    = postfix-expression "?.[" expression "]" ;

primary-expression
    = numeric-literal
    | string-literal
    | "true"
    | "false"
    | "null"
    | identifier
    | "(" expression ")"
    | array-literal
    | read-only-array-literal
    | closed-object-literal
    | open-object-literal ;

numeric-literal
    = ("+" | "-")? (integer-literal | float-literal | "infty" | "nan") ;

operator-type
    = type ;

array-literal
    = "[" (expression ("," expression)* ","?)? "]" ;

read-only-array-literal
    = "$[" (expression ("," expression)* ","?)? "]" ;

closed-object-literal
    = "{" property-initializer-list? "}" ;

open-object-literal
    = "@{" property-initializer-list? "}" ;

property-initializer-list
    = property-initializer ("," property-initializer)* ","? ;

property-initializer
    = (identifier | string-literal)
      binding-modifier? "?"?
      (":" type)?
      ("=" expression)? ;
```

A `+` or `-` token immediately followed by a numeric token or by `infty` or
`nan` is the sign of a `numeric-literal`, not a unary operator. Argument lists
never accept a trailing comma.

The operator type of `as` or `is` ends that operator's right operand, and
parsing then continues in the enclosing expression. A following binary operator
takes the complete conversion or type test as its left operand, even when it
has higher precedence than `as` or `is`: `value as int + 1` is parsed as
`(value as int) + 1`. Non-associative operators remain non-associative.

Within an `operator-type`, `?` is a nullable suffix only when it is followed by
`[` `]` or by a token that cannot start an expression; otherwise it begins a
conditional expression. Consequently, `value is int ? 1 : 2` is a conditional
expression whose condition is `value is int`.

The property modifier order is fixed. Required properties and every property
without an explicit type require an initializer. Profiles selecting
`ObjectLiteralSyntax.Legacy` instead use
`(identifier | string-literal) (":" | "?" ":") expression`; neither `%` nor
`$` is permitted in Legacy literal properties. `%` in expressions remains the
remainder operator.
