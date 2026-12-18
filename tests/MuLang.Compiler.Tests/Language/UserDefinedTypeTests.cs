using MuLang.Compiler.Binding;
using MuLang.Compiler.Diagnostics;
using MuLang.Compiler.Syntax;
using MuLang.Core;
using MuLang.Core.Diagnostics;
using MuLang.Core.Environment;
using MuLang.Core.Text;
using MuLang.Core.Types;
using MuLang.IR;
using MuLang.IR.Serialization;

namespace MuLang.Compiler.Tests.Language;

public sealed class UserDefinedTypeTests
{
    [TestCase(LanguageVersion.Version1_2, 0)]
    [TestCase(LanguageVersion.Version1_3, 1)]
    public void TreatsTrailingSemicolonAsOrdinaryStatementOnlyInVersionOneThree(
        LanguageVersion version,
        int diagnosticCount
    )
    {
        const string source = "type Item {};";
        CompilationResult result = MuLangCompiler.Compile(
            source,
            new EnvironmentBuilder().Build(version),
            CompilationMode.Program,
            new MuLangCompilationOptions
            {
                Profile = new LanguageProfileBuilder(LanguageProfiles.Version1_2)
                    .WithLanguageVersion(version)
                    .Build(),
            }
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsSuccessful, Is.True);
            Assert.That(result.Program, Is.Not.Null);
            Assert.That(result.Diagnostics, Has.Count.EqualTo(diagnosticCount));

            if (diagnosticCount > 0)
            {
                Assert.That(result.Diagnostics[0].Code, Is.EqualTo(DiagnosticCodes.RedundantEmptyStatement));
                Assert.That(result.Diagnostics[0].Severity, Is.EqualTo(DiagnosticSeverity.Warning));
                Assert.That(result.Diagnostics[0].Span, Is.EqualTo(new TextSpan(source.IndexOf(';'), 1)));
            }
        }
    }

    [Test]
    public void BindsInterleavedDeclarationsAndForwardTypesInVersionOneThree()
    {
        BindingResult result = BindProgram(
            """
            func create(): Box { return { item = { value = 42 } }; }
            type Box { item: Item }
            func unwrap(box: Box): Item { return box.item; }
            type Item { value: int }
            var value = unwrap(create()).value;
            """,
            profile: LanguageProfiles.Version1_3
        );

        Assert.That(result.Diagnostics, Is.Empty);
    }

    [Test]
    public void BindsForwardAndMutuallyRecursiveDeclarations()
    {
        BindingResult result = BindProgram(
            """
            type Left { right?: Right };
            type Right { left?: Left };
            var left: Left = { right?: Right };
            var right: Right = { left?: Left };
            """
        );

        Assert.That(result.Diagnostics, Is.Empty);
    }

    [Test]
    public void BindsNestedInlineTypesAndSuffixes()
    {
        BindingResult result = BindProgram(
            """
            var values: { item: @{ name$: string }? }[]$ = $[
                { item: @{ name$: string }? = null }
            ];
            """
        );

        Assert.That(result.Diagnostics, Is.Empty);
    }

    [Test]
    public void UsesStructuralCompatibilityAcrossNamesAndInlineTypes()
    {
        BindingResult result = BindProgram(
            """
            type First { value: int };
            type Second { value: int };
            var first: First = { value: int = 1 };
            var second: Second = first;
            var inline: { value: int } = second;
            """
        );

        Assert.That(result.Diagnostics, Is.Empty);
    }

    [Test]
    public void KeepsTypeAndValueNamespacesSeparate()
    {
        BindingResult result = BindProgram(
            """
            type Value { value: int };
            var Value: Value = { value: int = 1 };
            """
        );

        Assert.That(result.Diagnostics, Is.Empty);
    }

    [Test]
    public void ReportsDeclarationConflictsAndDuplicateProperties()
    {
        ObjectTypeSymbol host = new (
            "type.host",
            "Host",
            false,
            [ new ObjectPropertySymbol("value", TypeSymbols.Int) ]
        );
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddType(host)
            .Build(LanguageVersion.Version1_2);
        BindingResult result = BindProgram(
            """
            type Host { value: int };
            type Duplicate { value: int };
            type Duplicate { value: int };
            type Properties { value: int, value: string };
            """,
            environment
        );

        Assert.That(
            result.Diagnostics.Select(static diagnostic => diagnostic.Code),
            Does.Contain(DiagnosticCodes.TypeConflict)
                .And.Contain(DiagnosticCodes.DuplicateType)
                .And.Contain(DiagnosticCodes.DuplicateObjectProperty)
        );
    }

    [Test]
    public void ReportsDisabledNamedAndInlineTypesWithoutSyntaxCascades()
    {
        LanguageProfile profile = new LanguageProfileBuilder(
                LanguageProfiles.Version1_2
            )
            .WithUserDefinedTypes(UserDefinedTypesFeature.Disabled)
            .Build();
        BindingResult result = BindProgram(
            """
            type Item { value: int };
            var item: { value: int } = { value: int = 1 };
            """,
            new EnvironmentBuilder().Build(LanguageVersion.Version1_2),
            profile
        );

        Assert.That(
            result.Diagnostics.Select(static diagnostic => diagnostic.Code),
            Is.EqualTo(
                [
                    DiagnosticCodes.DisabledTypeDeclarations,
                    DiagnosticCodes.DisabledInlineObjectTypes,
                ]
            )
        );
    }

    [Test]
    public void RejectsTypeDeclarationsInExpressionMode()
    {
        AnalysisResult result = MuLangCompiler.Analyze(
            "type Item { value: int };",
            new EnvironmentBuilder().Build(LanguageVersion.Version1_2),
            CompilationMode.Expression,
            new MuLangCompilationOptions
            {
                Profile = LanguageProfiles.Version1_2,
            }
        );

        Assert.That(
            result.Diagnostics.Select(static diagnostic => diagnostic.Code),
            Does.Contain(DiagnosticCodes.TypeDeclarationNotAllowed)
        );
    }

    [Test]
    public void LowersSourceTypesStructurallyWithoutSourceNames()
    {
        CompilationResult result = MuLangCompiler.Compile(
            """
            type Point { x: int, y: int };
            var point: Point = { x: int = 1, y: int = 2 };
            """,
            new EnvironmentBuilder().Build(LanguageVersion.Version1_2),
            CompilationMode.Program,
            new MuLangCompilationOptions
            {
                Profile = LanguageProfiles.Version1_2,
            }
        );
        IrSlot point = GetNamedSlot(result.Program, "point");
        ObjectTypeSymbol type = (ObjectTypeSymbol)point.Type;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Diagnostics, Is.Empty);
            Assert.That(type.Id, Is.Null);
            Assert.That(type.Name, Is.EqualTo("<anonymous>"));
            Assert.That(
                type.Properties.Select(static property => property.Name),
                Is.EquivalentTo([ "x", "y" ])
            );
        }
    }

    [Test]
    public void ProjectsRecursiveSourceDeclarations()
    {
        CompilationResult result = CompileProgram(
            """
            type Node { next?: Node };
            var node: Node = { next?: Node };
            """
        );
        ObjectTypeSymbol node = (ObjectTypeSymbol)GetNamedSlot(result.Program, "node").Type;

        Assert.That(
            node.Properties.Single().Type,
            Is.SameAs(node)
        );
    }

    [Test]
    public void KeepsTypeNamesDiagnosticAndUnusedDeclarationsAbsent()
    {
        IrProgram firstReachable = CompileProgram(
            """
            type First { value: int };
            var item: First = { value: int = 1 };
            """
        ).Program ?? throw new AssertionException("Expected an IR program.");
        IrProgram otherReachable = CompileProgram(
            """
            type Other { value: int };
            var item: Other = { value: int = 1 };
            """
        ).Program ?? throw new AssertionException("Expected an IR program.");
        IrProgram firstUnused = CompileProgram(
            """
            type Unused { first: int };
            var value = 1;
            """
        ).Program ?? throw new AssertionException("Expected an IR program.");
        IrProgram otherUnused = CompileProgram(
            """
            type Unused { other: int };
            var value = 1;
            """
        ).Program ?? throw new AssertionException("Expected an IR program.");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                MuIrWriter.WriteToString(
                    firstReachable with
                    {
                        Attributes = IrAttributeCollection.Empty,
                    }
                ),
                Is.EqualTo(
                    MuIrWriter.WriteToString(
                        otherReachable with
                        {
                            Attributes = IrAttributeCollection.Empty,
                        }
                    )
                )
            );
            Assert.That(
                MuIrWriter.WriteToString(firstUnused),
                Is.EqualTo(MuIrWriter.WriteToString(otherUnused))
            );
            Assert.That(
                firstReachable.Attributes.Types.Values
                    .SelectMany(static attributes => attributes.SourceNames),
                Does.Contain("First")
            );
        }
    }

    private static BindingResult BindProgram(
        string source,
        EnvironmentSchema? environment = null,
        LanguageProfile? profile = null
    )
    {
        LanguageProfile effectiveProfile = profile ?? LanguageProfiles.Version1_2;
        EnvironmentSchema effectiveEnvironment = environment ?? new EnvironmentBuilder().Build(effectiveProfile.LanguageVersion);
        SyntaxTree tree = Parser.Parse(
            SourceText.From(source),
            CompilationMode.Program,
            effectiveProfile
        );

        return Binder.Bind(tree, effectiveEnvironment, TypeSymbols.Void);
    }

    private static CompilationResult CompileProgram(string source)
    {
        return MuLangCompiler.Compile(
            source,
            new EnvironmentBuilder().Build(LanguageVersion.Version1_2),
            CompilationMode.Program,
            new MuLangCompilationOptions
            {
                Profile = LanguageProfiles.Version1_2,
            }
        );
    }

    private static IrSlot GetNamedSlot(IrProgram? program, string name)
    {
        if (program is null)
        {
            throw new AssertionException("Expected an IR program.");
        }

        return program.Slots.Single(
            slot =>
                program.Attributes.TryGetSlot(
                    program.EntryFunction.Id,
                    slot.Id,
                    out IrSlotAttributes? attributes
                ) &&
                attributes.SourceName == name
        );
    }
}
