# Editor integration development

This guide covers building and verifying the Visual Studio extension from the
repository. User-facing installation, editor behavior, workspace configuration,
and language-server integration are documented under
[Editor support](public/editor-support/index.md).

## Components

The integration consists of:

- `MuLang.LanguageServer`, a reusable .NET 10 and .NET 11 language server
  communicating through standard input and output;
- `MuLang.VisualStudio`, a Visual Studio 2022 and 2026 VSIX that starts the
  server;
- MuLang and MuIR TextMate grammars for immediate lexical highlighting;
- language configurations for brackets, automatic closing, surrounding, word
  boundaries, and indentation;
- editor-oriented APIs in `MuLang.Core`, `MuLang.Compiler`, and `MuLang.IR`.

The language server runs outside the Visual Studio process. Visual
Studio-specific dependencies do not enter the compiler or language-server
dependency graph.

The dedicated `MuIR` content type associates `.muir` with the same remote-code
base as MuLang. The existing language client and classified Quick Info provider
serve both languages; no additional server process or VS-specific outline
bridge is introduced. MuIR lexical assets cover versions 1 and 2 independently
of successful semantic analysis. The external LSP language ID is `muir`; Visual
Studio also activates support by extension.

`Grammars\MuIR.tmLanguage.json` and `MuIR-language-configuration.json` are
registered through `MuLang.pkgdef` and packaged by the VSIX project. The existing
MuLang file icon is reused. Keep lexical rules aligned with the
[MuIR wire format](public/ir/muir-format.md), especially `#` comments,
brace-delimited Unicode escapes, and reference-like text inside strings.

MuIR references pass through the existing middleware unchanged: they must not
enumerate MuLang solution sources or receive `_muLang_solutionDocumentUris`.
MuLang references retain solution membership filtering. Semantic edit
invalidation remains the responsibility of full-document LSP synchronization
and the shared language server.

MuLang outline and folding use the compiler's `SemanticDocumentResult.DocumentSymbols`
and `FoldingSpans`, produced from the same recovered syntax used for binding.
`SemanticDocumentSymbol` describes source declarations without exposing parser
nodes or LSP types. Spans use Unicode scalar offsets; the existing shared
handlers serialize UTF-16 positions. Do not derive MuLang folds from arbitrary
brace tokens: traverse the recovered type and expression syntax so that nested
type, object, and array bodies are included without treating string contents
as structural delimiters. Only constructs with both delimiters present produce
folds, and ranges include the closing delimiter.

Visual Studio navigation-bar startup uses deferred document-symbol registration
when the client advertises dynamic support. The server omits the initial static
provider in that case and sends one `client/registerCapability` request after
the first MuLang or MuIR document is stored. The registration uses the client's
default document selector, without timers, native-client reflection, or a
replacement navigation bar. Configuration-only opens do not trigger it;
registration replies are tracked independently from configuration requests.

## Build

After restoring the required dependencies, build the extension project on
Windows:

```powershell
dotnet build src\MuLang.VisualStudio\MuLang.VisualStudio.csproj --no-restore
```

The resulting package is written to:

```text
src\MuLang.VisualStudio\bin\Debug\net472\MuLang.VisualStudio.vsix
```

The build reads the language server's target frameworks and publishes each
build into a separate `LanguageServer\<target-framework>` folder in the VSIX.
Each folder contains the executable, runtime configuration, and compiler
assemblies. The package also embeds both grammars, language configurations, and
the registration file.

At activation, the launcher resolves a .NET host from architecture-specific
`DOTNET_ROOT` settings, `DOTNET_ROOT`, the standard installation directory, or
`PATH`, in that order. It queries that host's installed runtimes and launches the
newest matching bundled build through the same host, keeping runtime discovery
and execution in the same installation and architecture. Only stable
`Microsoft.NETCore.App` runtimes with the same major version qualify; the normal
minor/patch roll-forward policy is unchanged. Missing hosts or matching runtimes
produce an explicit activation error.

Run `eng\Verify-Vsix.ps1 -Path <vsix-path> -Version <manifest-version>` to check
the package identity, both target-framework payloads and their runtime
configurations, and required assets, including both MuIR JSON resources.
Inspect the packaged `MuLang.pkgdef` for `source.muir`, `MuIR`, and the `.muir`
icon registration. A successful package check does not verify editor UI behavior.

Release builds convert the MuLang semantic version to the numeric version
required by the VSIX manifest. Tagged workflows retain every VSIX as a GitHub
Actions artifact; beta, release-candidate, and stable workflows also attach it
to the GitHub Release.

## Manual verification

Run `eng\Reinstall-Vsix.ps1` for a non-incremental Release rebuild without
restore, followed by a quiet uninstall and reinstall. The script uses
`vswhere` to select the latest supported Visual Studio installation and locate
VSIXInstaller. Close all Visual Studio instances before running it: the script
checks for running IDE processes before each installer operation and stops with
an error rather than terminating them. It waits for each operation and checks
the installer's exit code.

Save work and close Visual Studio instances yourself, open
`src\MuLang.VisualStudio\bin\Debug\net472\MuLang.VisualStudio.vsix`, select the
intended Visual Studio 2022 or 2026 installation, and complete the installer.
Restart that instance and confirm MuLang is installed in **Extensions > Manage
Extensions**. Do not automate installer dialogs or terminate Visual Studio
processes. Verify installation and behavior against the public
[requirements and installation instructions](public/editor-support/index.md#visual-studio-installation).

Open the files under [samples/valid](samples/valid) to exercise language syntax
and compiler-backed semantic classifications without requiring a host
environment. The [warning samples](samples/warnings) and
[error samples](samples/errors) contain intentional diagnostics.

Verify native property classifications and document-highlight rendering under
light and dark themes, classified multiline Quick Info, definition navigation,
and Find All References. Exercise Folder View and Solution View, including
linked MuLang files and configuration-file changes. Compare the results with
the public [editor features](public/editor-support/editor-features.md) and
[configuration rules](public/editor-support/configuration.md).

Verify live syntax errors and configuration warnings in `mulang.config.json`,
diagnostic removal after correction or deletion, and restoration of disk
diagnostics after discarding unsaved changes. Confirm that JSON coloring and
schema-aware editing still work and that unrelated JSON files are unaffected.

### MuLang outline and folding checks

In a fresh VS session, open a `.muir` as the first MuLang-family document and
confirm that both navigation dropdowns appear without opening a second file.
Repeat with `.mu`, in Folder View and Solution View, including first opening
`mulang.config.json`. Check close/reopen and verify that the first file behaves
like later files. If registration fails, record the reported client error;
passing protocol tests alone does not establish that the startup race is gone.

In `.mu` and `.mulang` files, verify the client navigation/outline presentation
of types, properties, functions, parameters, and locals. Confirm identifier-only
selection ranges, full declaration ranges, nested properties, and source order.
Record the actual VS surface used; a successful LSP response does not establish
which outline UI a particular client version provides.

Check gutter outlining or **Edit > Outlining > Toggle Outlining Expansion** for
multiline function bodies, standalone blocks, branches, loops, and all
`try`/`catch`/`finally` bodies, as well as named/inline types, object literals,
and arrays. Check nested constructs in function signatures, initializers,
arguments, and return values. Single-line or incomplete constructs must not
gain server folds. Confirm that closing braces and brackets disappear into the
collapsed region, including two-line constructs and clients using line-only
folding.

Make unsaved valid-to-invalid-to-valid edits: recoverable declarations and
complete instruction blocks remain available, missing names do not appear,
and incomplete blocks lose their folds without retaining old ranges. Repeat
with CRLF and non-BMP characters, and switch between program and expression
configuration to confirm that expression mode folds nested types, objects, and
arrays without adding declaration symbols.
Check mixed MuLang/MuIR files without changing MuIR's all-or-nothing behavior.
Install and interact manually as described above; do not automate VSIX dialogs.

### MuIR checks

Use the existing files under
`tests\MuLang.IR.Tests\Serialization\Fixtures`, organized into `v1`, `v2`, and
`v3` subfolders. Start with `v1\complete.muir`, `v2\diagnostic-attributes.muir`,
`v2\object-properties.muir`, `v2\recursive-types.muir`, and
`v2\exception-regions.muir`, then repeat with their newer-version counterparts.
Edit copies when checking invalid input; do not overwrite the fixtures.

1. Open a `.muir` directly with **File > Open > File**, then through **File >
   Open > Folder**. Repeat in Solution View with a project-included file and
   an existing file added as a link. Confirm activation, the reused file icon
   where the shell displays it, and that no host configuration is required.
2. Check immediate lexical coloring before server readiness and semantic
   coloring afterward, in light and dark themes. Check comments, escaped
   strings, opcodes, type/slot/block/region IDs, and numbers. Reference-like
   text inside comments or string payloads must not gain navigation or hover.
3. Hover IDs for classified types/signatures and available original names.
   Use **Go To Definition** and **Find All References** on declared type,
   slot, block, and explicit region IDs. Results must stay in the same MuIR
   document and, for local IDs, the same function, even for linked files or
   another open MuIR file with identical IDs. Check read/write occurrence
   rendering without altering normal MuLang solution-wide references.
4. Verify actual document-symbol presentation in each target VS version.
   Inspect the editor navigation controls and, where available, **View >
   Other Windows > Document Outline**. Record the concrete surface used,
   whether hierarchical children appear, and navigation to types/functions,
   slots, blocks, and explicit version-2 regions. Version-1 implicit regions
   must not appear as declarations. A protocol response alone does not prove
   an outline is visible; unavailable UI is an unverified feature, not a pass.
5. Use gutter outlining controls or **Edit > Outlining > Toggle Outlining
   Expansion** on multiline functions, blocks, object-property lists, and
   attribute bodies. Confirm collapse/expand and the range boundaries
   actually presented by VS. Record whether folds come from the language
   server or lexical fallback; generic brace folding alone does not prove
   that LSP structural folds are rendered.
6. Make an unsaved edit that keeps a document readable and confirm updated
   hover, references, symbols, and folds. Then break a required delimiter or
   use an unsupported format version: lexical coloring must remain, while
   semantic hover, navigation, references, symbols, and structural folds
   disappear without MuIR diagnostics. Lexical folds may remain. Correct
   the edit and confirm recovery; repeat after close/reopen.
7. Open `.mu`, `.mulang`, `.muir`, and `mulang.config.json` together. Confirm
   MuLang diagnostics/configuration updates and solution-wide references
   still work and do not compile or publish diagnostics for MuIR.

Record VS edition/version, opening mode, fixture, and observed symbol/folding
presentation with the verification results. Actual VS outline and folding
remain manual checks until performed; neither a build nor static asset checks
establishes them. Do not add a VS-specific bridge unless a reproducible client
limitation is verified and the resulting scope expansion is reviewed first.
