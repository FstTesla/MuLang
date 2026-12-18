using MuLang.Core;
using MuLang.Core.Environment;
using MuLang.Core.Symbols;
using MuLang.Core.Types;

namespace MuLang.StandardLibrary.Tests;

public sealed class ComposerTests
{
    [Test]
    public void PreservesMutableHostGlobalCapability()
    {
        EnvironmentSchema host = new EnvironmentBuilder()
            .AddGlobal("host.value", "hostValue", TypeSymbols.Int, isMutable: true)
            .Build();
        EnvironmentSchema composed = StandardLibraryComposer.Compose(
            host,
            StandardLibrarySelection.Create([ StandardLibraryCatalog.Functions.Abs ])
        );

        Assert.That(composed.Globals.Single().IsMutable, Is.True);
    }

    [Test]
    public void ComposesSingleSymbolsAndModulesWithoutImplicitImports()
    {
        StandardLibrarySelection selection = StandardLibrarySelection.Create(
            [ StandardLibraryCatalog.Functions.Abs ],
            [ StandardLibraryCatalog.Modules.Clock ]
        );
        EnvironmentSchema schema = StandardLibraryComposer.Compose(selection);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(schema.LanguageVersion, Is.EqualTo(LanguageVersion.Version1_3));
            Assert.That(
                schema.Functions.Select(static function => function.Name),
                Is.EquivalentTo([ "abs", "unixTimeSeconds", "unixTimeMilliseconds" ])
            );
            Assert.That(schema.Globals, Is.Empty);
            Assert.That(schema.TryGetFunction("sign", out _), Is.False);
        }
    }

    [Test]
    public void ProducesOrderIndependentFingerprint()
    {
        EnvironmentSchema first = StandardLibraryComposer.Compose(
            StandardLibrarySelection.Create(
                [
                    StandardLibraryCatalog.Functions.Abs,
                    StandardLibraryCatalog.Functions.IndexOf,
                ]
            )
        );
        EnvironmentSchema second = StandardLibraryComposer.Compose(
            StandardLibrarySelection.Create(
                [
                    StandardLibraryCatalog.Functions.IndexOf,
                    StandardLibraryCatalog.Functions.Abs,
                ]
            )
        );

        Assert.That(second.Fingerprint, Is.EqualTo(first.Fingerprint));
    }

    [Test]
    public void ComposesCompleteCatalog()
    {
        EnvironmentSchema schema = StandardLibraryComposer.Compose(
            StandardLibrarySelection.CreateFromModules(StandardLibraryCatalog.Modules.All)
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(schema.Globals, Has.Count.EqualTo(5));
            Assert.That(schema.Functions, Has.Count.EqualTo(65));
        }
    }

    [TestCase(LanguageVersion.Version1, true)]
    [TestCase(LanguageVersion.Version1_2, true)]
    [TestCase(LanguageVersion.Version1_3, false)]
    public void OmitsStringLengthAfterMuLangOnePointTwo(LanguageVersion languageVersion, bool isAvailable)
    {
        EnvironmentSchema schema = StandardLibraryComposer.Compose(
            StandardLibrarySelection.CreateFromModules([ StandardLibraryCatalog.Modules.StringInspection ], languageVersion)
        );

        Assert.That(
            schema.Functions.Any(static function => function.Name == "stringLength"),
            Is.EqualTo(isAvailable)
        );
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RejectsExplicitRetiredSymbolEvenWhenIncludedByModule(bool includeModule)
    {
        StandardLibraryFunction function = StandardLibraryCatalog.Functions.StringLength;

        Assert.That(
            () => StandardLibrarySelection.Create(
                [ function ],
                includeModule ? [ StandardLibraryCatalog.Modules.StringInspection ] : [ ],
                LanguageVersion.Version1_3
            ),
            Throws.InvalidOperationException.With.Message.Contains(function.Id)
        );
    }

    [Test]
    public void ReportsDependencyOnRetiredSymbol()
    {
        StandardLibraryFunction dependent = new (
            new FunctionSymbol("test.dependent", "dependent", [ ], TypeSymbols.Int),
            dependencies: [ StandardLibraryCatalog.Functions.StringLength ]
        );

        Assert.That(
            () => StandardLibrarySelection.Create([ dependent ], LanguageVersion.Version1_3),
            Throws.InvalidOperationException.With.Message.Contains(dependent.Id)
        );
    }

    [Test]
    public void RejectsMaximumLanguageVersionBeforeMinimum()
    {
        FunctionSymbol declaration = new ("test.function", "function", [ ], TypeSymbols.Int);

        Assert.That(
            () => new StandardLibraryFunction(declaration, LanguageVersion.Version1_2, LanguageVersion.Version1_1),
            Throws.TypeOf<ArgumentOutOfRangeException>()
        );
    }

    [Test]
    public void ReportsIncompatibleSymbolAndIdentifier()
    {
        StandardLibraryFunction symbol = StandardLibraryCatalog.Functions.ArrayContains;

        Assert.That(
            () => StandardLibrarySelection.Create([ symbol ], LanguageVersion.Version1),
            Throws.InvalidOperationException
                .With.Message.Contains(symbol.Name)
                .And.Message.Contains(symbol.Id)
                .And.Message.Contains(nameof(LanguageVersion.Version1_1))
                .And.Message.Contains(nameof(LanguageVersion.Version1))
        );
    }

    [Test]
    public void RejectsHostAndSelectionTargetingDifferentVersions()
    {
        EnvironmentSchema host = new EnvironmentBuilder().Build(LanguageVersion.Version1_2);
        StandardLibrarySelection selection = StandardLibrarySelection.CreateFromModules(
            [ StandardLibraryCatalog.Modules.StringInspection ]
        );

        Assert.That(() => StandardLibraryComposer.Compose(host, selection), Throws.InvalidOperationException);
    }

    [Test]
    public void PreservesHostDeclarationsAndLanguageVersion()
    {
        EnvironmentSchema host = new EnvironmentBuilder()
            .AddGlobal("host.value", "hostValue", TypeSymbols.String)
            .Build(LanguageVersion.Version1);

        EnvironmentSchema composed = StandardLibraryComposer.Compose(
            host,
            StandardLibrarySelection.Create([ StandardLibraryCatalog.Functions.ParseInt ], host.LanguageVersion)
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(composed.LanguageVersion, Is.EqualTo(LanguageVersion.Version1));
            Assert.That(composed.TryGetGlobal("hostValue", out _), Is.True);
            Assert.That(composed.TryGetFunction("parseInt", out _), Is.True);
        }
    }

    [Test]
    public void RejectsHostAndSelectionCollisions()
    {
        StandardLibraryFunction abs = StandardLibraryCatalog.Functions.Abs;
        EnvironmentSchema nameHost = new EnvironmentBuilder()
            .AddFunction("host.abs", abs.Name, [ ], TypeSymbols.Int)
            .Build();
        EnvironmentSchema idHost = new EnvironmentBuilder()
            .AddGlobal(abs.Id, "hostValue", TypeSymbols.Int)
            .Build();
        StandardLibrarySelection selection = StandardLibrarySelection.Create([ abs ]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                () => StandardLibraryComposer.Compose(nameHost, selection),
                Throws.InvalidOperationException
                    .With.Message.Contains("function name")
                    .And.Message.Contains("host function")
                    .And.Message.Contains(abs.Id)
            );
            Assert.That(
                () => StandardLibraryComposer.Compose(idHost, selection),
                Throws.InvalidOperationException
                    .With.Message.Contains("provider identifier")
                    .And.Message.Contains("host global")
                    .And.Message.Contains(abs.Id)
            );
        }
    }

    [TestCase("type")]
    [TestCase("global")]
    [TestCase("function")]
    public void RejectsSelectionNameCollisions(string kind)
    {
        StandardLibrarySelection selection = kind switch
        {
            "type" => StandardLibrarySelection.Create(
                [
                    CreateType("mulang.std.first.type.shared", "Shared"),
                    CreateType("mulang.std.second.type.shared", "Shared"),
                ]
            ),
            "global" => StandardLibrarySelection.Create(
                [
                    CreateGlobal("mulang.std.first.global.shared", "shared"),
                    CreateGlobal("mulang.std.second.global.shared", "shared"),
                ]
            ),
            "function" => StandardLibrarySelection.Create(
                [
                    CreateFunction("mulang.std.first.function.shared", "shared"),
                    CreateFunction("mulang.std.second.function.shared", "shared"),
                ]
            ),
            _ => throw new InvalidOperationException(),
        };

        Assert.That(
            () => StandardLibraryComposer.Compose(selection),
            Throws.InvalidOperationException
                .With.Message.Contains($"{kind} name")
                .And.Message.Contains("shared").IgnoreCase
        );
    }

    private static StandardLibraryType CreateType(string id, string name)
    {
        return new StandardLibraryType(new ObjectTypeSymbol(id, name, false, [ ]));
    }

    private static StandardLibraryGlobal CreateGlobal(string id, string name)
    {
        return new StandardLibraryGlobal(new GlobalSymbol(id, name, TypeSymbols.Int));
    }

    private static StandardLibraryFunction CreateFunction(string id, string name)
    {
        return new StandardLibraryFunction(
            new FunctionSymbol(id, name, [ ], TypeSymbols.Int)
        );
    }
}
