# Language-server integration

This page is for users integrating MuLang with an LSP-compatible editor.
Visual Studio users do not need to configure or launch the server separately.

`MuLang.LanguageServer` targets .NET 10 and .NET 11 and communicates through
standard input and output. See
[release availability](index.md#release-availability) for the versions covered
by this documentation.

## Starting the server

Configure the client to launch the `MuLang.LanguageServer` executable from a
build or publish output and connect its standard-input and standard-output
streams using standard LSP message framing. The framework-dependent server
requires a runtime matching the selected build's target framework.

The executable accepts two optional arguments:

| Argument | Purpose |
| --- | --- |
| `--visual-studio` | Selects Visual Studio-specific presentation and capability activation. Other clients should omit it. |
| `--workspace-root=` | Supplies an absolute file URI as the fallback workspace root. Standard LSP workspace information takes precedence. |

Building and packaging the server is covered by the
[editor development guide](https://github.com/FstTesla/MuLang/blob/main/docs/editor-development.md).

## Supported features

The server provides diagnostics, semantic highlighting, hover, document
highlights, definitions, references, document symbols, and structural
folding. See [editor features](editor-features.md)
for their behavior and limitations.

Clients must use full document synchronization and UTF-16 positions.
Semantic tokens are available through `textDocument/semanticTokens/full`;
incremental token responses are not supported.

`textDocument/documentSymbol` and `textDocument/foldingRange` serve both MuLang
and MuIR. Advertise `hierarchicalDocumentSymbolSupport` for nested declarations
and `lineFoldingOnly` when the client cannot consume character-based folds.
MuLang retains recoverable syntax-based results after source errors; MuIR
requires successful complete reading.

In Visual Studio mode, clients advertising
`textDocument.documentSymbol.dynamicRegistration` receive the document-symbol
registration after the first MuLang or MuIR `textDocument/didOpen`, rather than
through the initial static capability. Registration happens once per server
session, after storing the open document, and does not wait for successful
semantic analysis. Opening a configuration file alone does not trigger it.
This defers navigation-bar activation until a source document is associated
with the client. Other clients and Visual Studio clients without dynamic
registration retain the initial static capability. Registration errors are
reported through `window/showMessage`.

Clients can also synchronize `mulang.config.json` documents to receive live
syntax errors and configuration warnings through `textDocument/publishDiagnostics`.
Configuration documents use the same full synchronization and UTF-16 positions,
but are never analyzed as MuLang source. Send `textDocument/didSave` after saving
and `textDocument/didClose` when closing a configuration document.

A client can pair semantic tokens with the shared
[TextMate grammar](https://github.com/FstTesla/MuLang/blob/main/src/MuLang.VisualStudio/Grammars/MuLang.tmLanguage.json)
and [language configuration](https://github.com/FstTesla/MuLang/blob/main/src/MuLang.VisualStudio/MuLang-language-configuration.json)
for immediate lexical fallback and editing behavior.

## MuIR documents

Use language ID `muir` for MuIR 1, 2, and 3 documents. `.muir` URI recognition is
also supported, including the existing Visual Studio integration. Use the same
server process, full synchronization, and UTF-16 positions.

MuIR reuses hover, `mulang/quickInfo`, definitions, references, highlights, and
full semantic tokens. It also supports `textDocument/documentSymbol` and
`textDocument/foldingRange`. Advertise `hierarchicalDocumentSymbolSupport` for nested symbols;
otherwise the server returns flat symbol information with container names.
Fold ranges include their closing delimiters. `lineFoldingOnly` omits character
positions and includes the closing line. The existing semantic-token indices
remain unchanged; the appended
`label` classification covers blocks and regions (`label name` in Visual Studio).
Classified Quick Info uses the same label classification for these identifiers.
Slot signatures use the source name when available, otherwise the MuIR `%`
identifier, followed by the colon and type. Modifiers describe deviations from
the slot category's default: read-only locals append `$`, mutable parameters
append `%`, and read-only parameters and catch slots need neither. Modifiers
are classified as operators and the same rule applies within function
signatures. MuIR consultation uses IR slot-category defaults; a source profile's
local-default setting cannot be recovered from its opaque fingerprint.
MuIR 3 `store-global` exposes opcode documentation and records its source slot
as a read without inventing a navigable declaration for the provider ID.
The format 3 item instructions and `length` record their destination as a
write and their target, key, and source slots as reads. The property, element,
and `identity` instructions of formats 1 and 2 keep their documentation, noting
that they are limited to those formats.
Function signatures prefer the simple
source name, then the qualified source name, then the quoted MuIR identifier.

Type Quick Info uses MuLang syntax without wire IDs for intrinsic and composite
types. Structured types with source aliases show all aliases in attribute
order, separated by `·` without spaces; their declarations show the names, `=`, and the
expanded body. Anonymous objects outside a cycle are expanded, including
containers of recursive types.
Anonymous objects belonging to a cycle use `«tX»` references, including cycles
through arrays and nullable types. Their declarations show `tX =` and expand
only that object's body; other recursive objects remain references. Type uses,
slot types, and function parameter and result types never expand these recursive
objects. These rules do not change semantic coloring or navigation identities.

Instruction and terminator opcodes also provide Quick Info, with a category,
command name, short description, and an **Arguments** list. Argument numbering
starts at `#1`; the two serialized source-span integers are grouped as one
`sourceSpan: span` argument, labeled `#1A #1B`. Tagged constants use
`#NA #NB?`, where N is the logical argument index and the optional second
component is the payload, omitted for null. Slot lists use `[slot]`,
property-value lists use `[string: slot]`, and item keys use
`string | slot`. Each entry includes its pseudo-name,
pseudo-type, and description. Pseudo-types describe wire operands rather than
the types of values in slots. Binary operators, unary operators, and conversion
kinds show their own category, name, and short description without an argument list.
Descriptions use normal text; command names, argument indices and signatures,
and embedded code tokens use a code font. These hovers apply to grammatical
command and operator tokens, not matching words in strings, comments, or
unknown attribute payloads.

The eight known MuIR attribute names provide the same documentation layout
with category `attribute`. Their argument lists describe only the payload
inside braces, starting at `#1`; the target selector is not included.
Declaration spans use the same `#1A #1B` label. Lists of source aliases use
`[string]`, and source line-start offsets use `integer...` with index label
`#3...`; these offsets are serialized without brackets. Attribute hovers are limited to supported targets
and never interpret nested content inside an unknown attribute payload.

The `mulang/quickInfo` response retains each item's `category`, signature
`content`, and classified signature `parts`. Documented items additionally
include classified `description` parts. Commands and attributes also include `arguments`,
whose entries contain a one-based logical `index`, display `indexLabel`, `name`,
pseudo-`type`, and classified `description` parts. In descriptions, `text`
parts are prose; other kinds are inline code. Standard hover exposes the same
documentation as Markdown or plain text according to client capabilities.

Pair this with the
[MuIR TextMate grammar](https://github.com/FstTesla/MuLang/blob/main/src/MuLang.VisualStudio/Grammars/MuIR.tmLanguage.json)
and [MuIR language configuration](https://github.com/FstTesla/MuLang/blob/main/src/MuLang.VisualStudio/MuIR-language-configuration.json).

No MuIR diagnostics are published, including on document close or configuration
refresh. Invalid documents expose no partial or stale semantic result. Navigation
and references are document-local, and consultation does not consult MuLang
host configuration or validate execution eligibility.

## Workspace configuration

Workspace-aware LSP clients can provide a `mulang` configuration independently
for each workspace folder. The server requests the section through
`workspace/configuration` when the client advertises that capability. Clients
without configuration-pull support can send the same section through
`workspace/didChangeConfiguration`.

The section contains the compilation configuration described under
[compilation configuration](configuration.md#compilation-configuration), not
the configuration-file wrapper containing `$schema`, `configuration`, and
`overrides`. File-based hierarchy, override evaluation, and validation are
documented on the [workspace configuration](configuration.md) page.
