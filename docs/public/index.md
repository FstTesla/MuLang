# MuLang Documentation

MuLang is a small, embeddable, statically checked language for expressions and imperative programs. Providers define the available global variables, functions, and structured types. The compiler produces portable IR, which a runtime-specific exporter turns into executable code.

## Documentation

- [Get started with MuLang](examples.md).
- Review the [package architecture](packages.md).
- Read the [language specification](language/index.md).
- Explore the [standard library](standard-library/index.md).
- Set up [editor support](editor-support/index.md) and workspace configuration.
- Browse the [compiler API reference](xref:MuLang.Compiler).
- Read the [intermediate representation specifications](ir/index.md).
- Review the [language changelog](language/changelog.md) for version-specific features and incompatibilities.
- Read the [changelog for stable versions](https://github.com/FstTesla/MuLang/blob/main/CHANGELOG.md).
- If you dare to use an unstable version, consult the [detailed changelog](https://github.com/FstTesla/MuLang/blob/main/CHANGELOG.detailed.md).

MuLang currently targets .NET 10 and remains under active development. Public .NET APIs may change before package version 1.0. Language versions evolve independently, as described in the [language changelog](language/changelog.md).
