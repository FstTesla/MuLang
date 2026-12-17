using MuLang.Compiler.Binding;
using MuLang.Compiler.Diagnostics;
using MuLang.Compiler.Syntax;
using MuLang.Core;
using MuLang.Core.Diagnostics;
using MuLang.Core.Environment;
using MuLang.Core.Symbols;
using MuLang.Core.Text;
using MuLang.Core.Types;

namespace MuLang.Compiler.Tests.Binding;

public sealed class BinderTests
{
    [TestCase("var value = 1; value = 2;", true)]
    [TestCase("var value% = 1; value = 2;", false)]
    [TestCase("var value$: int; value = 1; value = 2;", true)]
    [TestCase("var value: int; value = 1; return value;", false)]
    [TestCase("for (var index = 0; index < 2; index = index + 1) {}", true)]
    [TestCase("for (var index% = 0; index < 2; index = index + 1) {}", false)]
    [TestCase("func run(value%: int): int { value = 2; return value; }", false)]
    [TestCase("func run(value$: int): int { value = 2; return value; }", true)]
    [TestCase("func run(value: int): int { value = 2; return value; }", true)]
    [TestCase("var item = { value = 1 }; item.value = 2;", false)]
    public void AppliesLocalDefaultWithoutChangingOtherBindings(string source, bool hasErrors)
    {
        BindingResult result = BindProgram(
            source,
            CreateEmptyEnvironment(LanguageVersion.Version1_3),
            source.Contains("return value;", StringComparison.Ordinal) && source.StartsWith("var", StringComparison.Ordinal)
                ? TypeSymbols.Int
                : TypeSymbols.Void,
            new LanguageProfileBuilder()
                .WithDefaultLocalsMutability(DefaultLocalsMutability.ReadOnly)
                .Build()
        );

        Assert.That(result.Diagnostics.HasErrors, Is.EqualTo(hasErrors), string.Join(", ", result.Diagnostics));
    }

    [TestCase(LanguageVersion.Version1)]
    [TestCase(LanguageVersion.Version1_1)]
    [TestCase(LanguageVersion.Version1_2)]
    public void LocalDefaultIsDormantBeforeVersionOneThree(LanguageVersion version)
    {
        BindingResult result = BindProgram(
            "var value = 1; value = 2;",
            CreateEmptyEnvironment(version),
            TypeSymbols.Void,
            new LanguageProfileBuilder()
                .WithLanguageVersion(version)
                .WithDefaultLocalsMutability(DefaultLocalsMutability.ReadOnly)
                .Build()
        );

        Assert.That(result.Diagnostics.HasErrors, Is.False);
    }

    [TestCase(true, false)]
    [TestCase(false, true)]
    public void GlobalAssignmentsHonorHostCapability(bool isMutable, bool hasErrors)
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("host.value", "value", TypeSymbols.Int, isMutable)
            .Build();
        BindingResult result = BindProgram(
            "value = 1; value = 2;",
            environment,
            TypeSymbols.Void,
            new LanguageProfileBuilder()
                .WithMutations(MutationFeatures.None)
                .WithDefaultLocalsMutability(DefaultLocalsMutability.ReadOnly)
                .Build()
        );

        Assert.That(result.Diagnostics.HasErrors, Is.EqualTo(hasErrors));
    }

    [Test]
    public void BindsCatchParameterAndRethrowWithinHandler()
    {
        BindingResult result = BindProgram(
            """
            try {
                throw { code = "failure", message = "Failure." };
            } catch (failure) {
                var code = failure.code;
                throw;
            }
            """,
            CreateEmptyEnvironment(LanguageVersion.Version1_2),
            TypeSymbols.Void,
            LanguageProfiles.Version1_2
        );

        Assert.That(result.Diagnostics.HasErrors, Is.False);
    }

    [TestCase("throw;", DiagnosticCodes.RethrowOutsideCatch)]
    [TestCase(
        "try { } catch (failure) { } finally { throw; }",
        DiagnosticCodes.RethrowOutsideCatch
    )]
    [TestCase(
        "try { } finally { return; }",
        DiagnosticCodes.ReturnInsideFinally
    )]
    [TestCase(
        "while (true) { try { } finally { break; } }",
        DiagnosticCodes.LoopTransferOutsideFinally
    )]
    public void ReportsInvalidExceptionControlFlow(
        string source,
        string diagnosticCode
    )
    {
        BindingResult result = BindProgram(
            source,
            CreateEmptyEnvironment(LanguageVersion.Version1_2),
            TypeSymbols.Void,
            LanguageProfiles.Version1_2
        );

        AssertDiagnostic(result, diagnosticCode);
    }

    [Test]
    public void AllowsLoopTransfersTargetingLoopInsideFinally()
    {
        BindingResult result = BindProgram(
            "try { } finally { while (true) { break; } }",
            CreateEmptyEnvironment(LanguageVersion.Version1_2),
            TypeSymbols.Void,
            LanguageProfiles.Version1_2
        );

        Assert.That(result.Diagnostics.HasErrors, Is.False);
    }

    [Test]
    public void PreservesDefiniteAssignmentOnNormalTryContinuation()
    {
        BindingResult result = BindProgram(
            """
            var value: int;
            try {
                value = 1;
            } finally {
            }
            return value;
            """,
            CreateEmptyEnvironment(LanguageVersion.Version1_2),
            TypeSymbols.Int,
            LanguageProfiles.Version1_2
        );

        Assert.That(result.Diagnostics.HasErrors, Is.False);
    }

    [Test]
    public void PreservesOuterRethrowContextInsideNestedFinally()
    {
        BindingResult result = BindProgram(
            """
            try {
                throw { code = "failure", message = "Failure." };
            } catch {
                try {
                } finally {
                    throw;
                }
            }
            """,
            CreateEmptyEnvironment(LanguageVersion.Version1_2),
            TypeSymbols.Void,
            LanguageProfiles.Version1_2
        );

        Assert.That(result.Diagnostics.HasErrors, Is.False);
    }

    [Test]
    public void ValidatesRecursiveErrorPrototypeAndWarnsForInlineExtras()
    {
        BindingResult result = BindProgram(
            """
            throw {
                code = "outer",
                message = "Outer.",
                cause = {
                    code = "inner",
                    message = "Inner.",
                    ignored = 1
                },
                ignored = 2
            };
            """,
            CreateEmptyEnvironment(LanguageVersion.Version1_2),
            TypeSymbols.Void,
            LanguageProfiles.Version1_2
        );

        Assert.That(
            result.Diagnostics.Select(static diagnostic => diagnostic.Code),
            Is.EqualTo(
                [
                    DiagnosticCodes.UnrecognizedErrorProperty,
                    DiagnosticCodes.UnrecognizedErrorProperty,
                ]
            )
        );
    }

    [Test]
    public void ContextuallyBindsNullErrorPrototypeProperties()
    {
        BindingResult result = BindProgram(
            """
            throw {
                code = "failure",
                message = "Failure.",
                cause = null,
                data = null
            };
            """,
            CreateEmptyEnvironment(LanguageVersion.Version1_2),
            TypeSymbols.Void,
            LanguageProfiles.Version1_2
        );

        Assert.That(result.Diagnostics, Is.Empty);
    }

    [Test]
    public void ContextuallyBindsNullPropertiesInNestedCausePrototype()
    {
        BindingResult result = BindProgram(
            """
            throw {
                code = "outer",
                message = "Outer.",
                cause = {
                    code = "inner",
                    message = "Inner.",
                    cause = null,
                    data = null
                }
            };
            """,
            CreateEmptyEnvironment(LanguageVersion.Version1_2),
            TypeSymbols.Void,
            LanguageProfiles.Version1_2
        );

        Assert.That(result.Diagnostics, Is.Empty);
    }

    [Test]
    public void PrunesUnrecognizedInlinePrototypePropertiesExceptInsideData()
    {
        BindingResult result = BindProgram(
            """
            throw {
                code = "outer",
                message = "Outer.",
                ignored = 1,
                cause = {
                    code = "inner",
                    message = "Inner.",
                    ignored = 2
                },
                data = {
                    kept = 3
                }
            };
            """,
            CreateEmptyEnvironment(LanguageVersion.Version1_2),
            TypeSymbols.Void,
            LanguageProfiles.Version1_2
        );
        BoundRoot.Program root = (BoundRoot.Program)result.Root;
        BoundStatement.Throw statement = (BoundStatement.Throw)root.Statements.Single();
        BoundExpression.Object prototype = (BoundExpression.Object)statement.Error;
        BoundExpression.Object cause = (BoundExpression.Object)prototype.Properties
            .Single(static property => property.Name == "cause")
            .Value;
        BoundExpression.Conversion dataConversion =
            (BoundExpression.Conversion)prototype.Properties
                .Single(static property => property.Name == "data")
                .Value;
        BoundExpression.Object data = (BoundExpression.Object)dataConversion.Expression;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                prototype.Properties.Select(static property => property.Name),
                Is.EqualTo([ "code", "message", "cause", "data" ])
            );
            Assert.That(
                cause.Properties.Select(static property => property.Name),
                Is.EqualTo([ "code", "message" ])
            );
            Assert.That(
                data.Properties.Select(static property => property.Name),
                Is.EqualTo([ "kept" ])
            );
            Assert.That(result.Diagnostics.HasErrors, Is.False);
        }
    }

    [Test]
    public void RejectsInvalidErrorPrototype()
    {
        BindingResult result = BindProgram(
            "throw { code = 1, message = \"Failure.\" };",
            CreateEmptyEnvironment(LanguageVersion.Version1_2),
            TypeSymbols.Void,
            LanguageProfiles.Version1_2
        );

        AssertDiagnostic(result, DiagnosticCodes.InvalidThrowOperand);
    }

    [Test]
    public void ReportsDisabledExceptionHandling()
    {
        LanguageProfile profile = new LanguageProfileBuilder(
                LanguageProfiles.Version1_2
            )
            .WithExceptionHandling(ExceptionHandlingFeature.Disabled)
            .Build();
        BindingResult result = BindProgram(
            "try { } catch { }",
            CreateEmptyEnvironment(LanguageVersion.Version1_2),
            TypeSymbols.Void,
            profile
        );

        AssertDiagnostic(result, DiagnosticCodes.DisabledExceptionHandling);
    }

    [TestCase(
        "try { } catch (failure) { failure = failure; }",
        DiagnosticCodes.CannotReassignReadOnlyLocal
    )]
    [TestCase(
        "try { } catch (failure) { } finally { var copy = failure; }",
        DiagnosticCodes.UndefinedName
    )]
    [TestCase(
        "var failure = 1; try { } catch (failure) { }",
        DiagnosticCodes.ShadowedVariable
    )]
    public void EnforcesCatchParameterScope(
        string source,
        string diagnosticCode
    )
    {
        BindingResult result = BindProgram(
            source,
            CreateEmptyEnvironment(LanguageVersion.Version1_2),
            TypeSymbols.Void,
            LanguageProfiles.Version1_2
        );

        AssertDiagnostic(result, diagnosticCode);
    }

    [Test]
    public void BindsBuiltInErrorProperties()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.failure", "failure", TypeSymbols.ErrorValue)
            .Build(LanguageVersion.Version1_2);
        BindingResult result = BindExpression(
            "failure.code + failure.message",
            environment,
            null,
            LanguageProfiles.Version1_2
        );

        Assert.That(result.Diagnostics, Is.Empty);
    }

    [Test]
    public void ResolvesGlobalsAndNumericOperators()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.value", "value", TypeSymbols.Int)
            .Build();
        BindingResult result = BindExpression("value + 1.5", environment);
        BoundRoot.Expression root = (BoundRoot.Expression)result.Root;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(root.Value.Type, Is.SameAs(TypeSymbols.Float));
            Assert.That(result.Diagnostics, Is.Empty);
        }
    }

    [TestCase("infty", double.PositiveInfinity)]
    [TestCase("+infty", double.PositiveInfinity)]
    [TestCase("-infty", double.NegativeInfinity)]
    public void BindsInfinityLiterals(string source, double expected)
    {
        BindingResult result = BindExpression(
            source,
            CreateEmptyEnvironment(LanguageVersion.Version1_1),
            profile: LanguageProfiles.Version1_1
        );
        BoundRoot.Expression root = (BoundRoot.Expression)result.Root;
        BoundExpression.Literal literal = (BoundExpression.Literal)root.Value;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(literal.Type, Is.SameAs(TypeSymbols.Float));
            Assert.That(literal.Value, Is.EqualTo(expected));
            Assert.That(result.Diagnostics, Is.Empty);
        }
    }

    [TestCase("nan")]
    [TestCase("+nan")]
    [TestCase("-nan")]
    public void BindsNanLiterals(string source)
    {
        BindingResult result = BindExpression(
            source,
            CreateEmptyEnvironment(LanguageVersion.Version1_1),
            profile: LanguageProfiles.Version1_1
        );
        BoundRoot.Expression root = (BoundRoot.Expression)result.Root;
        BoundExpression.Literal literal = (BoundExpression.Literal)root.Value;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(literal.Type, Is.SameAs(TypeSymbols.Float));
            Assert.That(literal.Value, Is.TypeOf<double>());
            Assert.That(double.IsNaN((double)literal.Value!), Is.True);
            Assert.That(result.Diagnostics, Is.Empty);
        }
    }

    [Test]
    public void RejectsFiniteFloatLiteralThatOverflowsToInfinity()
    {
        BindingResult result = BindExpression(
            "1e999",
            CreateEmptyEnvironment(LanguageVersion.Version1_1),
            profile: LanguageProfiles.Version1_1
        );

        AssertDiagnostic(result, DiagnosticCodes.InvalidFloatLiteral);
    }

    [TestCase("0b101010", 42L)]
    [TestCase("+0B101010", 42L)]
    [TestCase("-0o52", -42L)]
    [TestCase("0O52", 42L)]
    [TestCase("0x2a", 42L)]
    [TestCase("0X2A", 42L)]
    [TestCase("0x7fffffffffffffff", long.MaxValue)]
    [TestCase("-0x8000000000000000", long.MinValue)]
    public void BindsPrefixedIntegerLiterals(string source, long expected)
    {
        BindingResult result = BindExpression(
            source,
            CreateEmptyEnvironment(LanguageVersion.Version1_1),
            profile: LanguageProfiles.Version1_1
        );
        BoundRoot.Expression root = (BoundRoot.Expression)result.Root;
        BoundExpression.Literal literal = (BoundExpression.Literal)root.Value;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(literal.Type, Is.SameAs(TypeSymbols.Int));
            Assert.That(literal.Value, Is.EqualTo(expected));
            Assert.That(result.Diagnostics, Is.Empty);
        }
    }

    [TestCase("0x8000000000000000")]
    [TestCase("+0x8000000000000000")]
    [TestCase("-0x8000000000000001")]
    [TestCase("0b1000000000000000000000000000000000000000000000000000000000000000")]
    public void RejectsPrefixedIntegerOverflow(string source)
    {
        BindingResult result = BindExpression(
            source,
            CreateEmptyEnvironment(LanguageVersion.Version1_1),
            profile: LanguageProfiles.Version1_1
        );

        AssertDiagnostic(result, DiagnosticCodes.InvalidIntegerLiteral);
    }

    [Test]
    public void ResolvesNonFiniteLiteralNamesAsVersionOneIdentifiers()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.infty", "infty", TypeSymbols.Float)
            .Build(LanguageVersion.Version1);
        BindingResult result = BindExpression(
            "infty",
            environment,
            profile: LanguageProfiles.Version1
        );
        BoundRoot.Expression root = (BoundRoot.Expression)result.Root;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(root.Value, Is.TypeOf<BoundExpression.Global>());
            Assert.That(
                result.Diagnostics.Select(static diagnostic => diagnostic.Code),
                Is.EqualTo([ DiagnosticCodes.FutureReservedKeyword ])
            );
            Assert.That(result.Diagnostics.HasErrors, Is.False);
        }
    }

    [Test]
    public void ReportsUndefinedVariables()
    {
        BindingResult result = BindExpression("missing", CreateEmptyEnvironment());

        AssertDiagnostic(result, DiagnosticCodes.UndefinedName);
    }

    [Test]
    public void ResolvesFunctionCallsAndValidatesArguments()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction(
                "function.format",
                "format",
                [ new ParameterSymbol("value", TypeSymbols.Int) ],
                TypeSymbols.String
            )
            .Build();
        BindingResult valid = BindExpression("format(1)", environment);
        BindingResult invalid = BindExpression("format(\"value\", 2)", environment);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(valid.Diagnostics, Is.Empty);
            AssertDiagnostic(invalid, DiagnosticCodes.TypeMismatch);
            AssertDiagnostic(invalid, DiagnosticCodes.ArgumentCountMismatch);
        }
    }

    [Test]
    public void InfersArrayLiteralElementType()
    {
        BindingResult result = BindExpression("[1, 2.5]", CreateEmptyEnvironment());
        BoundRoot.Expression root = (BoundRoot.Expression)result.Root;
        BoundExpression.Array array = (BoundExpression.Array)root.Value;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(array.ArrayType.ElementType, Is.SameAs(TypeSymbols.Float));
            Assert.That(array.Elements[0], Is.TypeOf<BoundExpression.Conversion>());
            Assert.That(result.Diagnostics, Is.Empty);
        }
    }

    [Test]
    public void UsesExpectedTypeForEmptyArrayLiteral()
    {
        BindingResult result = BindProgram(
            "var values: int[] = [];",
            CreateEmptyEnvironment(),
            TypeSymbols.Void
        );

        Assert.That(result.Diagnostics, Is.Empty);
    }

    [Test]
    public void InfersReadOnlyArrayLiteralType()
    {
        BindingResult result = BindExpression(
            "$[1, 2]",
            CreateEmptyEnvironment(LanguageVersion.Version1_1),
            profile: LanguageProfiles.Version1_1
        );
        BoundRoot.Expression root = (BoundRoot.Expression)result.Root;
        BoundExpression.Array array = (BoundExpression.Array)root.Value;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(array.ArrayType.IsReadOnly, Is.True);
            Assert.That(array.ArrayType.ElementType, Is.SameAs(TypeSymbols.Int));
            Assert.That(result.Diagnostics, Is.Empty);
        }
    }

    [Test]
    public void UsesReadOnlyExpectedTypeForEmptyReadOnlyLiteral()
    {
        BindingResult result = BindProgram(
            "var values: int[]$ = $[];",
            CreateEmptyEnvironment(LanguageVersion.Version1_1),
            TypeSymbols.Void,
            LanguageProfiles.Version1_1
        );

        Assert.That(result.Diagnostics, Is.Empty);
    }

    [Test]
    public void RejectsReadOnlyLiteralInMutableExpectedContext()
    {
        BindingResult result = BindProgram(
            "var values: int[] = $[1];",
            CreateEmptyEnvironment(LanguageVersion.Version1_1),
            TypeSymbols.Void,
            LanguageProfiles.Version1_1
        );

        AssertDiagnostic(result, DiagnosticCodes.TypeMismatch);
    }

    [Test]
    public void ConvertsMutableLiteralToReadOnlyExpectedType()
    {
        BindingResult result = BindProgram(
            "var values: number[]$ = [1, 2];",
            CreateEmptyEnvironment(LanguageVersion.Version1_1),
            TypeSymbols.Void,
            LanguageProfiles.Version1_1
        );
        BoundRoot.Program root = (BoundRoot.Program)result.Root;
        BoundStatement.VariableDeclaration declaration =
            (BoundStatement.VariableDeclaration)root.Statements[0];

        Assert.That(
            declaration.Initializer,
            Is.TypeOf<BoundExpression.Conversion>()
        );
    }

    [Test]
    public void FindsCovariantReadOnlyConditionalArrayType()
    {
        BindingResult result = BindExpression(
            "true ? [1] : $[2.0]",
            CreateEmptyEnvironment(LanguageVersion.Version1_1),
            profile: LanguageProfiles.Version1_1
        );
        BoundRoot.Expression root = (BoundRoot.Expression)result.Root;

        Assert.That(
            TypeRelations.AreEquivalent(
                root.Value.Type,
                TypeSymbols.ReadOnlyArray(TypeSymbols.Number)
            ),
            Is.True
        );
    }

    [Test]
    public void RejectsElementAssignmentThroughReadOnlyView()
    {
        BindingResult result = BindProgram(
            "var values: int[]$ = [1]; values[0] = 2;",
            CreateEmptyEnvironment(LanguageVersion.Version1_1),
            TypeSymbols.Void,
            LanguageProfiles.Version1_1
        );

        AssertDiagnostic(result, DiagnosticCodes.ReadOnlyTarget);
    }

    [Test]
    public void AdoptsExpectedMutableArrayTypeAndConvertsElements()
    {
        BindingResult result = BindProgram(
            "var values: number[] = [1, 2];",
            CreateEmptyEnvironment(),
            TypeSymbols.Void
        );
        BoundRoot.Program root = (BoundRoot.Program)result.Root;
        BoundStatement.VariableDeclaration declaration =
            (BoundStatement.VariableDeclaration)root.Statements[0];
        BoundExpression.Array array =
            RequireInitializer<BoundExpression.Array>(declaration);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(array.ArrayType.ElementType, Is.SameAs(TypeSymbols.Number));
            Assert.That(array.Elements, Has.All.TypeOf<BoundExpression.Conversion>());
            Assert.That(result.Diagnostics, Is.Empty);
        }
    }

    [TestCase("var values = [];")]
    [TestCase("var values = [null];")]
    public void LeavesArrayAndInferredLocalUnresolvedWhenElementTypeCannotBeInferred(
        string source
    )
    {
        BindingResult result = BindProgram(
            source,
            CreateEmptyEnvironment(),
            TypeSymbols.Void
        );
        BoundRoot.Program root = (BoundRoot.Program)result.Root;
        BoundStatement.VariableDeclaration declaration =
            (BoundStatement.VariableDeclaration)root.Statements[0];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(declaration.Local.Type, Is.SameAs(TypeSymbols.ErrorRecovery));
            Assert.That(declaration.Initializer?.Type, Is.SameAs(TypeSymbols.ErrorRecovery));
            Assert.That(
                result.Diagnostics.Count(
                    static diagnostic =>
                        diagnostic.Code == DiagnosticCodes.CannotInferType
                ),
                Is.EqualTo(1)
            );
        }
    }

    [Test]
    public void InfersNullableArrayFromMixedNullElements()
    {
        BindingResult result = BindExpression("[1, null]", CreateEmptyEnvironment());
        BoundRoot.Expression root = (BoundRoot.Expression)result.Root;
        BoundExpression.Array array = (BoundExpression.Array)root.Value;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                TypeRelations.AreEquivalent(
                    array.ArrayType.ElementType,
                    TypeSymbols.Nullable(TypeSymbols.Int)
                ),
                Is.True
            );
            Assert.That(array.Elements, Has.All.TypeOf<BoundExpression.Conversion>());
            Assert.That(result.Diagnostics, Is.Empty);
        }
    }

    [Test]
    public void ReportsVoidArrayElementWithoutThrowing()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction("function.log", "log", [ ], TypeSymbols.Void)
            .Build();
        BindingResult result = BindExpression("[log()]", environment);

        AssertDiagnostic(result, DiagnosticCodes.InvalidVoidExpression);
    }

    [Test]
    public void AcceptsNullElementsWithNullableExpectedType()
    {
        BindingResult result = BindProgram(
            "var values: int?[] = [null, 1];",
            CreateEmptyEnvironment(),
            TypeSymbols.Void
        );

        Assert.That(result.Diagnostics, Is.Empty);
    }

    [Test]
    public void ResolvesKnownAndDynamicProperties()
    {
        ObjectTypeSymbol itemType = new (
            "type.item",
            "Item",
            true,
            [ new ObjectPropertySymbol("id", TypeSymbols.Int) ]
        );
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddType(itemType)
            .AddGlobal("global.item", "item", itemType)
            .Build();
        BindingResult known = BindExpression("item.id", environment);
        BindingResult dynamic = BindExpression("item.extra", environment);
        BoundRoot.Expression knownRoot = (BoundRoot.Expression)known.Root;
        BoundRoot.Expression dynamicRoot = (BoundRoot.Expression)dynamic.Root;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(knownRoot.Value.Type, Is.SameAs(TypeSymbols.Int));
            Assert.That(
                TypeRelations.AreEquivalent(
                    dynamicRoot.Value.Type,
                    TypeSymbols.Nullable(TypeSymbols.Unknown)
                ),
                Is.True
            );
            Assert.That(known.Diagnostics, Is.Empty);
            Assert.That(dynamic.Diagnostics, Is.Empty);
        }
    }

    [Test]
    public void ReportsDuplicateObjectProperties()
    {
        BindingResult result = BindExpression(
            "{ value: 1, value: 2 }",
            CreateEmptyEnvironment()
        );

        AssertDiagnostic(result, DiagnosticCodes.DuplicateObjectProperty);
    }

    [Test]
    public void InfersOptionalObjectLiteralProperties()
    {
        BindingResult result = BindExpression(
            "{ value?: 1 }",
            CreateEmptyEnvironment()
        );
        BoundRoot.Expression root = (BoundRoot.Expression)result.Root;
        BoundExpression.Object objectExpression =
            (BoundExpression.Object)root.Value;
        ObjectPropertySymbol property = objectExpression.ObjectType.Properties.Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(property.IsOptional, Is.True);
            Assert.That(result.Diagnostics, Is.Empty);
        }
    }

    [Test]
    public void BindsAbsentReadOnlyOptionalProperty()
    {
        BindingResult result = BindExpression(
            "{ value$?: string }",
            CreateEmptyEnvironment(LanguageVersion.Version1_2),
            profile: LanguageProfiles.Version1_2
        );
        BoundExpression.Object value =
            (BoundExpression.Object)((BoundRoot.Expression)result.Root).Value;
        ObjectPropertySymbol property = value.ObjectType.Properties.Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(value.Properties, Is.Empty);
            Assert.That(property.Type, Is.SameAs(TypeSymbols.String));
            Assert.That(property.IsOptional, Is.True);
            Assert.That(property.IsReadOnly, Is.True);
            Assert.That(result.Diagnostics, Is.Empty);
        }
    }

    [Test]
    public void RejectsInvalidUninitializedObjectProperties()
    {
        BindingResult required = BindExpression(
            "{ value: string }",
            CreateEmptyEnvironment(LanguageVersion.Version1_2),
            profile: LanguageProfiles.Version1_2
        );
        BindingResult inferred = BindExpression(
            "{ value? }",
            CreateEmptyEnvironment(LanguageVersion.Version1_2),
            profile: LanguageProfiles.Version1_2
        );

        using (Assert.EnterMultipleScope())
        {
            AssertDiagnostic(
                required,
                DiagnosticCodes.MissingObjectPropertyInitializer
            );
            AssertDiagnostic(inferred, DiagnosticCodes.MissingObjectPropertyType);
        }
    }

    [Test]
    public void RejectsReadOnlyPropertyMutationAndRemoval()
    {
        BindingResult result = BindProgram(
            """
            var item = { value$ = 1, optional$?: int = 2 };
            item.value = 2;
            item.optional~;
            """,
            CreateEmptyEnvironment(LanguageVersion.Version1_2),
            TypeSymbols.Void,
            LanguageProfiles.Version1_2
        );

        Assert.That(
            result.Diagnostics.Count(
                static diagnostic => diagnostic.Code is
                    DiagnosticCodes.ReadOnlyTarget or DiagnosticCodes.PropertyNotRemovable
            ),
            Is.EqualTo(2)
        );
    }

    [Test]
    public void ExpectedObjectTypeDeterminesLiteralPropertyOptionality()
    {
        ObjectTypeSymbol itemType = new (
            "type.item",
            "Item",
            false,
            [ new ObjectPropertySymbol("value", TypeSymbols.Int) ]
        );
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddType(itemType)
            .Build(LanguageVersion.Version1_1);
        BindingResult result = BindProgram(
            "var item: Item = { value?: 1 };",
            environment,
            TypeSymbols.Void,
            LanguageProfiles.Version1_1
        );
        BoundRoot.Program root = (BoundRoot.Program)result.Root;
        BoundStatement.VariableDeclaration declaration =
            (BoundStatement.VariableDeclaration)root.Statements[0];
        BoundExpression.Object objectExpression =
            RequireInitializer<BoundExpression.Object>(declaration);
        ObjectPropertySymbol property = objectExpression.ObjectType.Properties.Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(property.IsOptional, Is.False);
            Assert.That(result.Diagnostics, Is.Empty);
        }
    }

    [Test]
    public void ValidatesUnaryAndBinaryOperators()
    {
        BindingResult valid = BindExpression("~1 & 3", CreateEmptyEnvironment());
        BindingResult invalid = BindExpression("\"a\" - \"b\"", CreateEmptyEnvironment());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(valid.Diagnostics, Is.Empty);
            AssertDiagnostic(invalid, DiagnosticCodes.OperatorNotDefined);
        }
    }

    [Test]
    public void BindsPrimitiveDeclarationsAndCommonTypes()
    {
        EnvironmentSchema environment = CreateEmptyEnvironment(
            LanguageVersion.Version1_2
        );
        BindingResult declaration = BindProgram(
            "var value: primitive = true; return value;",
            environment,
            TypeSymbols.Primitive,
            LanguageProfiles.Version1_2
        );
        BindingResult array = BindExpression(
            "[1, true, \"value\"]",
            environment,
            profile: LanguageProfiles.Version1_2
        );
        BoundExpression.Array arrayExpression = (BoundExpression.Array)
            ((BoundRoot.Expression)array.Root).Value;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(declaration.Diagnostics, Is.Empty);
            Assert.That(
                arrayExpression.ArrayType.ElementType,
                Is.SameAs(TypeSymbols.Primitive)
            );
            Assert.That(array.Diagnostics, Is.Empty);
        }
    }

    [Test]
    public void SupportsPrimitiveConcatenationAndRefinement()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.value", "value", TypeSymbols.Primitive)
            .Build(LanguageVersion.Version1_2);
        BindingResult concatenation = BindExpression(
            "\"value: \" + value",
            environment,
            profile: LanguageProfiles.Version1_2
        );
        BindingResult cast = BindExpression(
            "value as string",
            environment,
            profile: LanguageProfiles.Version1_2
        );
        BindingResult typeTest = BindExpression(
            "value is number",
            environment,
            profile: LanguageProfiles.Version1_2
        );
        BindingResult arithmetic = BindExpression(
            "value + 1",
            environment,
            profile: LanguageProfiles.Version1_2
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                ((BoundRoot.Expression)concatenation.Root).Value.Type,
                Is.SameAs(TypeSymbols.String)
            );
            Assert.That(concatenation.Diagnostics, Is.Empty);
            Assert.That(cast.Diagnostics, Is.Empty);
            Assert.That(typeTest.Diagnostics, Is.Empty);
            AssertDiagnostic(arithmetic, DiagnosticCodes.OperatorNotDefined);
        }
    }

    [Test]
    public void SupportsNullablePrimitiveConcatenation()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal(
                "global.value",
                "value",
                TypeSymbols.Nullable(TypeSymbols.Primitive)
            )
            .Build(LanguageVersion.Version1_2);
        BindingResult result = BindExpression(
            "\"value: \" + value",
            environment,
            profile: LanguageProfiles.Version1_2
        );

        Assert.That(result.Diagnostics, Is.Empty);
    }

    [Test]
    public void RequiresConcreteIntForBitwiseOperators()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.value", "value", TypeSymbols.Number)
            .Build();
        BindingResult result = BindExpression("value & 1", environment);

        AssertDiagnostic(result, DiagnosticCodes.OperatorNotDefined);
    }

    [Test]
    public void SupportsBooleanEagerOperators()
    {
        BindingResult andResult = BindExpression(
            "true & false",
            CreateEmptyEnvironment()
        );
        BindingResult orResult = BindExpression(
            "true | false",
            CreateEmptyEnvironment()
        );
        BindingResult xorResult = BindExpression(
            "true ^ false",
            CreateEmptyEnvironment()
        );
        BindingResult mixedResult = BindExpression(
            "true & 1",
            CreateEmptyEnvironment()
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                ((BoundRoot.Expression)andResult.Root).Value.Type,
                Is.SameAs(TypeSymbols.Bool)
            );
            Assert.That(orResult.Diagnostics, Is.Empty);
            Assert.That(xorResult.Diagnostics, Is.Empty);
            AssertDiagnostic(mixedResult, DiagnosticCodes.OperatorNotDefined);
        }
    }

    [Test]
    public void ValidatesCheckedConversions()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.value", "value", TypeSymbols.Number)
            .Build();
        BindingResult intCast = BindExpression("value as int", environment);
        BindingResult floatCast = BindExpression("value as float", environment);
        BindingResult invalidNumericCast = BindExpression(
            "1.0 as int",
            CreateEmptyEnvironment()
        );
        BindingResult invalidNumericPromotion = BindExpression(
            "1 as float",
            CreateEmptyEnvironment()
        );
        BindingResult invalidStringCast = BindExpression(
            "1 as string",
            CreateEmptyEnvironment()
        );
        BindingResult invalidObjectCast = BindExpression(
            "{} as string",
            CreateEmptyEnvironment()
        );
        BoundExpression.Conversion intConversion = (BoundExpression.Conversion)
            ((BoundRoot.Expression)intCast.Root).Value;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(intCast.Diagnostics, Is.Empty);
            Assert.That(floatCast.Diagnostics, Is.Empty);
            Assert.That(intConversion.IsCast, Is.True);
            AssertDiagnostic(invalidNumericCast, DiagnosticCodes.InvalidConversion);
            AssertDiagnostic(invalidNumericPromotion, DiagnosticCodes.InvalidConversion);
            AssertDiagnostic(invalidStringCast, DiagnosticCodes.InvalidConversion);
            AssertDiagnostic(invalidObjectCast, DiagnosticCodes.InvalidConversion);
        }
    }

    [Test]
    public void WarnsForStaticallyImpossibleTypeTests()
    {
        BindingResult result = BindExpression(
            "1 is float",
            CreateEmptyEnvironment()
        );
        Diagnostic diagnostic = result.Diagnostics.Single(
            static diagnostic =>
                diagnostic.Code == DiagnosticCodes.ImpossibleTypeTest
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(diagnostic.Severity, Is.EqualTo(DiagnosticSeverity.Warning));
            Assert.That(result.Diagnostics.HasErrors, Is.False);
            Assert.That(
                ((BoundRoot.Expression)result.Root).Value.Type,
                Is.SameAs(TypeSymbols.Bool)
            );
        }
    }

    [Test]
    public void MaterializesImplicitConversions()
    {
        BindingResult result = BindExpression(
            "1",
            CreateEmptyEnvironment(),
            TypeSymbols.Number
        );
        BoundRoot.Expression root = (BoundRoot.Expression)result.Root;
        BoundExpression.Conversion conversion =
            (BoundExpression.Conversion)root.Value;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(conversion.ConversionKind, Is.EqualTo(ConversionKind.Implicit));
            Assert.That(conversion.IsCast, Is.False);
            Assert.That(conversion.Type, Is.SameAs(TypeSymbols.Number));
            Assert.That(result.Diagnostics, Is.Empty);
        }
    }

    [Test]
    public void ReportsUseBeforeDefiniteAssignment()
    {
        BindingResult result = BindProgram(
            "var value: int; return value;",
            CreateEmptyEnvironment(),
            TypeSymbols.Int
        );

        AssertDiagnostic(result, DiagnosticCodes.UnassignedLocal);
    }

    [Test]
    public void IntersectsDefiniteAssignmentAcrossBranches()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.condition", "condition", TypeSymbols.Bool)
            .Build();
        BindingResult partial = BindProgram(
            "var value: int; if (condition) value = 1; return value;",
            environment,
            TypeSymbols.Int
        );
        BindingResult complete = BindProgram(
            "var value: int; if (condition) value = 1; else value = 2; return value;",
            environment,
            TypeSymbols.Int
        );

        using (Assert.EnterMultipleScope())
        {
            AssertDiagnostic(partial, DiagnosticCodes.UnassignedLocal);
            Assert.That(complete.Diagnostics, Is.Empty);
        }
    }

    [Test]
    public void AllowsReadOnlyLocalAssignmentOnExclusiveBranches()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.condition", "condition", TypeSymbols.Bool)
            .Build(LanguageVersion.Version1_1);
        BindingResult result = BindProgram(
            "var value$: int; if (condition) value = 1; else value = 2; return value;",
            environment,
            TypeSymbols.Int,
            LanguageProfiles.Version1_1
        );

        Assert.That(result.Diagnostics, Is.Empty);
    }

    [Test]
    public void RejectsReadOnlyLocalAssignmentAfterPossiblyAssignedBranch()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.condition", "condition", TypeSymbols.Bool)
            .Build(LanguageVersion.Version1_1);
        BindingResult result = BindProgram(
            "var value$: int; if (condition) value = 1; value = 2;",
            environment,
            TypeSymbols.Void,
            LanguageProfiles.Version1_1
        );

        AssertDiagnostic(result, DiagnosticCodes.CannotReassignReadOnlyLocal);
    }

    [Test]
    public void AllowsReadOnlyLocalAssignmentAfterAssignedBranchReturns()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.condition", "condition", TypeSymbols.Bool)
            .Build(LanguageVersion.Version1_1);
        BindingResult result = BindProgram(
            """
            var value$: int;
            if (condition) {
                value = 1;
                return value;
            }
            value = 2;
            return value;
            """,
            environment,
            TypeSymbols.Int,
            LanguageProfiles.Version1_1
        );

        Assert.That(result.Diagnostics, Is.Empty);
    }

    [Test]
    public void RejectsReadOnlyLocalDeclaredOutsideLoopAssignment()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.condition", "condition", TypeSymbols.Bool)
            .Build(LanguageVersion.Version1_1);
        BindingResult result = BindProgram(
            "var value$: int; while (condition) value = 1;",
            environment,
            TypeSymbols.Void,
            LanguageProfiles.Version1_1
        );

        AssertDiagnostic(result, DiagnosticCodes.CannotReassignReadOnlyLocal);
    }

    [Test]
    public void AllowsReadOnlyLocalAssignmentBeforeMandatoryLoopExit()
    {
        BindingResult result = BindProgram(
            """
            var value$: int;
            while (true) {
                value = 1;
                break;
            }
            return value;
            """,
            CreateEmptyEnvironment(LanguageVersion.Version1_1),
            TypeSymbols.Int,
            LanguageProfiles.Version1_1
        );

        Assert.That(result.Diagnostics.HasErrors, Is.False);
    }

    [Test]
    public void AllowsReadOnlyLocalAssignmentOnBranchThatExitsLoop()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.loop", "loop", TypeSymbols.Bool)
            .AddGlobal("global.assign", "assign", TypeSymbols.Bool)
            .Build(LanguageVersion.Version1_1);
        BindingResult result = BindProgram(
            """
            var value$: int;
            while (loop) {
                if (assign) {
                    value = 1;
                    break;
                }
            }
            """,
            environment,
            TypeSymbols.Void,
            LanguageProfiles.Version1_1
        );

        Assert.That(result.Diagnostics, Is.Empty);
    }

    [Test]
    public void PropagatesPossibleReadOnlyAssignmentAfterLoopExit()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.condition", "condition", TypeSymbols.Bool)
            .Build(LanguageVersion.Version1_1);
        BindingResult result = BindProgram(
            """
            var value$: int;
            while (condition) {
                value = 1;
                break;
            }
            value = 2;
            """,
            environment,
            TypeSymbols.Void,
            LanguageProfiles.Version1_1
        );

        AssertDiagnostic(result, DiagnosticCodes.CannotReassignReadOnlyLocal);
    }

    [Test]
    public void RejectsReadOnlyAssignmentThatReachesOuterLoopBackEdge()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.condition", "condition", TypeSymbols.Bool)
            .Build(LanguageVersion.Version1_1);
        BindingResult result = BindProgram(
            """
            var value$: int;
            while (condition) {
                while (condition) {
                    value = 1;
                    break;
                }
            }
            """,
            environment,
            TypeSymbols.Void,
            LanguageProfiles.Version1_1
        );

        AssertDiagnostic(result, DiagnosticCodes.CannotReassignReadOnlyLocal);
    }

    [Test]
    public void AllowsReadOnlyAssignmentThatExitsNestedLoops()
    {
        BindingResult result = BindProgram(
            """
            var value$: int;
            while (true) {
                while (true) {
                    value = 1;
                    break 2;
                }
            }
            return value;
            """,
            CreateEmptyEnvironment(LanguageVersion.Version1_1),
            TypeSymbols.Int,
            LanguageProfiles.Version1_1
        );

        Assert.That(result.Diagnostics.HasErrors, Is.False);
    }

    [Test]
    public void AllowsReadOnlyAssignmentBeforeForLoopExit()
    {
        BindingResult result = BindProgram(
            """
            var value$: int;
            for (;;) {
                value = 1;
                break;
            }
            return value;
            """,
            CreateEmptyEnvironment(LanguageVersion.Version1_1),
            TypeSymbols.Int,
            LanguageProfiles.Version1_1
        );

        Assert.That(result.Diagnostics.HasErrors, Is.False);
    }

    [Test]
    public void RejectsReadOnlyAssignmentInForIterator()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.condition", "condition", TypeSymbols.Bool)
            .Build(LanguageVersion.Version1_1);
        BindingResult result = BindProgram(
            "var value$: int; for (; condition; value = 1) { }",
            environment,
            TypeSymbols.Void,
            LanguageProfiles.Version1_1
        );

        AssertDiagnostic(result, DiagnosticCodes.CannotReassignReadOnlyLocal);
    }

    [Test]
    public void IgnoresReadOnlyAssignmentInConstantFalseLoop()
    {
        BindingResult result = BindProgram(
            "var value$: int; while (false) value = 1; value = 2;",
            CreateEmptyEnvironment(LanguageVersion.Version1_1),
            TypeSymbols.Void,
            LanguageProfiles.Version1_1
        );

        Assert.That(result.Diagnostics.HasErrors, Is.False);
    }

    [Test]
    public void AllowsReadOnlyLocalDeclaredInsideLoopAssignment()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.condition", "condition", TypeSymbols.Bool)
            .Build(LanguageVersion.Version1_1);
        BindingResult result = BindProgram(
            "while (condition) { var value$: int; value = 1; }",
            environment,
            TypeSymbols.Void,
            LanguageProfiles.Version1_1
        );

        Assert.That(result.Diagnostics, Is.Empty);
    }

    [Test]
    public void RejectsLocalShadowing()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.value", "value", TypeSymbols.Int)
            .Build();
        BindingResult result = BindProgram(
            "var value = 1;",
            environment,
            TypeSymbols.Void
        );

        AssertDiagnostic(result, DiagnosticCodes.ShadowedVariable);
    }

    [Test]
    public void RequiresBlocksAroundEmbeddedDeclarations()
    {
        BindingResult result = BindProgram(
            "if (true) var value = 1;",
            CreateEmptyEnvironment(),
            TypeSymbols.Void
        );

        AssertDiagnostic(result, DiagnosticCodes.InvalidEmbeddedDeclaration);
    }

    [Test]
    public void ValidatesProgramReturnPaths()
    {
        const string incompleteSource = "if (condition) return 1;";
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.condition", "condition", TypeSymbols.Bool)
            .Build();
        BindingResult complete = BindProgram(
            "if (condition) return 1; else return 2;",
            environment,
            TypeSymbols.Int
        );
        BindingResult incomplete = BindProgram(
            incompleteSource,
            environment,
            TypeSymbols.Int
        );
        Diagnostic diagnostic = incomplete.Diagnostics.Single(
            static diagnostic => diagnostic.Code == DiagnosticCodes.NotAllPathsReturn
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(complete.Diagnostics, Is.Empty);
            Assert.That(
                diagnostic.Span,
                Is.EqualTo(new TextSpan(incompleteSource.Length, 0))
            );
        }
    }

    [Test]
    public void RecognizesNonCompletingConstantLoops()
    {
        BindingResult returningLoop = BindProgram(
            "while (true) return 1;",
            CreateEmptyEnvironment(),
            TypeSymbols.Int
        );
        BindingResult unreachableAfterLoop = BindProgram(
            "while (true) { } return 1;",
            CreateEmptyEnvironment(),
            TypeSymbols.Int
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                returningLoop.Diagnostics.Select(static diagnostic => diagnostic.Code),
                Does.Not.Contain(DiagnosticCodes.NotAllPathsReturn)
            );
            AssertDiagnostic(unreachableAfterLoop, DiagnosticCodes.UnreachableStatement);
        }
    }

    [Test]
    public void IgnoresUnreachableBreaksWhenAnalyzingInfiniteLoops()
    {
        BindingResult result = BindProgram(
            "while (true) { return 1; break; }",
            CreateEmptyEnvironment(),
            TypeSymbols.Int
        );

        Assert.That(
            result.Diagnostics.Select(static diagnostic => diagnostic.Code),
            Does.Not.Contain(DiagnosticCodes.NotAllPathsReturn)
        );
    }

    [Test]
    public void MergesContinuePathsBeforeForIterator()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.condition", "condition", TypeSymbols.Bool)
            .AddGlobal("global.count", "count", TypeSymbols.Int)
            .Build();
        BindingResult result = BindProgram(
            """
            var value: int;
            for (var index = 0; index < count; index = value) {
                if (condition)
                    continue;
                value = 1;
            }
            """,
            environment,
            TypeSymbols.Void
        );

        AssertDiagnostic(result, DiagnosticCodes.UnassignedLocal);
    }

    [Test]
    public void DoesNotAnalyzeUnreachableForIteratorAsReachable()
    {
        BindingResult result = BindProgram(
            "var value: int; for (;; value = value) break;",
            CreateEmptyEnvironment(),
            TypeSymbols.Void
        );

        Assert.That(
            result.Diagnostics.Select(static diagnostic => diagnostic.Code),
            Does.Not.Contain(DiagnosticCodes.UnassignedLocal)
        );
    }

    [Test]
    public void ValidatesLoopControlStatements()
    {
        BindingResult invalidBreak = BindProgram(
            "break;",
            CreateEmptyEnvironment(),
            TypeSymbols.Void
        );
        BindingResult validBreak = BindProgram(
            "while (true) break;",
            CreateEmptyEnvironment(),
            TypeSymbols.Void
        );

        using (Assert.EnterMultipleScope())
        {
            AssertDiagnostic(invalidBreak, DiagnosticCodes.BreakOutsideLoop);
            Assert.That(validBreak.Diagnostics.HasErrors, Is.False);
        }
    }

    [TestCase("while (true) break 0;")]
    [TestCase("while (true) break -1;")]
    [TestCase("while (true) break 2;")]
    [TestCase("while (true) continue 0;")]
    [TestCase("while (true) continue 2;")]
    public void ValidatesLoopControlLevels(string source)
    {
        BindingResult result = BindProgram(
            source,
            CreateEmptyEnvironment(),
            TypeSymbols.Void
        );

        AssertDiagnostic(result, DiagnosticCodes.InvalidLoopLevel);
    }

    [TestCase("2")]
    [TestCase("0b10")]
    [TestCase("0o2")]
    [TestCase("0x2")]
    public void AllowsLoopControlLevelWithinNestingDepth(string level)
    {
        BindingResult result = BindProgram(
            $"while (true) while (true) break {level};",
            CreateEmptyEnvironment(LanguageVersion.Version1_1),
            TypeSymbols.Void,
            LanguageProfiles.Version1_1
        );

        Assert.That(result.Diagnostics.HasErrors, Is.False);
    }

    [Test]
    public void AllowsRemovalOnlyForOptionalOrDynamicProperties()
    {
        ObjectTypeSymbol itemType = new (
            "type.item",
            "Item",
            false,
            [
                new ObjectPropertySymbol("required", TypeSymbols.Int),
                new ObjectPropertySymbol("optional", TypeSymbols.Int, true),
            ]
        );
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddType(itemType)
            .AddGlobal("global.item", "item", itemType)
            .Build();
        BindingResult result = BindProgram(
            "item.optional~; item.required~;",
            environment,
            TypeSymbols.Void
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                result.Diagnostics.Count(
                    static diagnostic =>
                        diagnostic.Code == DiagnosticCodes.PropertyNotRemovable
                ),
                Is.EqualTo(1)
            );
        }
    }

    [Test]
    public void RejectsAssignmentToArrayLength()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal(
                "global.values",
                "values",
                TypeSymbols.Array(TypeSymbols.Int)
            )
            .Build();
        BindingResult result = BindProgram(
            "values.length = 0;",
            environment,
            TypeSymbols.Void
        );

        AssertDiagnostic(result, DiagnosticCodes.ReadOnlyTarget);
    }

    [TestCase(LanguageVersion.Version1_2, false)]
    [TestCase(LanguageVersion.Version1_3, true)]
    public void BindsStringLengthFromMuLangOnePointThree(LanguageVersion languageVersion, bool isAvailable)
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.text", "text", TypeSymbols.String)
            .Build(languageVersion);
        BindingResult result = BindProgram(
            "var count: int = text.length;",
            environment,
            TypeSymbols.Void,
            languageVersion == LanguageVersion.Version1_3
                ? LanguageProfiles.Version1_3
                : LanguageProfiles.Version1_2
        );

        if (isAvailable)
        {
            Assert.That(result.Diagnostics.HasErrors, Is.False);
        }
        else
        {
            AssertDiagnostic(result, DiagnosticCodes.PropertyNotFound);
        }
    }

    [Test]
    public void RejectsAssignmentToStringLength()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .Build(LanguageVersion.Version1_3);
        BindingResult result = BindProgram(
            "var text = \"ab\"; text.length = 0;",
            environment,
            TypeSymbols.Void,
            LanguageProfiles.Version1_3
        );

        AssertDiagnostic(result, DiagnosticCodes.ReadOnlyTarget);
    }

    [Test]
    public void UsesExpectedStructuredObjectType()
    {
        ObjectTypeSymbol pointType = new (
            "type.point",
            "Point",
            false,
            [
                new ObjectPropertySymbol("x", TypeSymbols.Number),
                new ObjectPropertySymbol("label", TypeSymbols.String, true),
            ]
        );
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddType(pointType)
            .Build();
        BindingResult result = BindProgram(
            "var point: Point = { x: 1 };",
            environment,
            TypeSymbols.Void
        );
        BoundRoot.Program root = (BoundRoot.Program)result.Root;
        BoundStatement.VariableDeclaration declaration =
            (BoundStatement.VariableDeclaration)root.Statements[0];
        BoundExpression.Object objectExpression =
            RequireInitializer<BoundExpression.Object>(declaration);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(objectExpression.ObjectType, Is.SameAs(pointType));
            Assert.That(
                objectExpression.Properties[0].Value,
                Is.TypeOf<BoundExpression.Conversion>()
            );
            Assert.That(result.Diagnostics, Is.Empty);
        }
    }

    [Test]
    public void FullSyntaxRetainsConcreteContextualObjectType()
    {
        ObjectTypeSymbol itemType = new (
            "type.item",
            "Item",
            false,
            [
                new ObjectPropertySymbol(
                    "value",
                    TypeSymbols.Number,
                    true,
                    true
                ),
            ]
        );
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddType(itemType)
            .Build(LanguageVersion.Version1_2);
        BindingResult result = BindProgram(
            "var item: Item = { value$ = 1 };",
            environment,
            TypeSymbols.Void,
            LanguageProfiles.Version1_2
        );
        BoundRoot.Program root = (BoundRoot.Program)result.Root;
        BoundStatement.VariableDeclaration declaration =
            (BoundStatement.VariableDeclaration)root.Statements[0];
        BoundExpression.Conversion conversion =
            declaration.Initializer as BoundExpression.Conversion ??
            throw new AssertionException("Expected an implicit conversion.");
        BoundExpression.Object objectExpression =
            conversion.Expression as BoundExpression.Object ??
            throw new AssertionException("Expected an object literal.");
        ObjectPropertySymbol property = objectExpression.ObjectType.Properties.Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(conversion.Type, Is.SameAs(itemType));
            Assert.That(objectExpression.ObjectType, Is.Not.SameAs(itemType));
            Assert.That(property.Type, Is.SameAs(TypeSymbols.Number));
            Assert.That(property.IsOptional, Is.False);
            Assert.That(property.IsReadOnly, Is.True);
            Assert.That(result.Diagnostics, Is.Empty);
        }
    }

    [Test]
    public void RejectsRequiredFullPropertyForOptionalMutableContext()
    {
        ObjectTypeSymbol itemType = new (
            "type.item",
            "Item",
            false,
            [ new ObjectPropertySymbol("value", TypeSymbols.Int, true) ]
        );
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddType(itemType)
            .Build(LanguageVersion.Version1_2);
        BindingResult result = BindProgram(
            "var item: Item = { value = 1 };",
            environment,
            TypeSymbols.Void,
            LanguageProfiles.Version1_2
        );

        AssertDiagnostic(result, DiagnosticCodes.TypeMismatch);
    }

    [Test]
    public void RejectsOptionalFullPropertyForRequiredContext()
    {
        ObjectTypeSymbol itemType = new (
            "type.item",
            "Item",
            false,
            [
                new ObjectPropertySymbol(
                    "value",
                    TypeSymbols.Int,
                    false,
                    true
                ),
            ]
        );
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddType(itemType)
            .Build(LanguageVersion.Version1_2);
        BindingResult result = BindProgram(
            "var item: Item = { value$? = 1 };",
            environment,
            TypeSymbols.Void,
            LanguageProfiles.Version1_2
        );

        AssertDiagnostic(result, DiagnosticCodes.TypeMismatch);
    }

    [Test]
    public void AllowsReadCompatibleExplicitTypeForReadOnlyContextualProperty()
    {
        ObjectTypeSymbol itemType = new (
            "type.item",
            "Item",
            false,
            [
                new ObjectPropertySymbol(
                    "value",
                    TypeSymbols.Number,
                    false,
                    true
                ),
            ]
        );
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddType(itemType)
            .Build(LanguageVersion.Version1_2);
        BindingResult result = BindProgram(
            "var item: Item = { value$: int = 1 };",
            environment,
            TypeSymbols.Void,
            LanguageProfiles.Version1_2
        );

        Assert.That(result.Diagnostics, Is.Empty);
    }

    [Test]
    public void RequiresEquivalentExplicitTypeForMutableContextualProperty()
    {
        ObjectTypeSymbol itemType = new (
            "type.item",
            "Item",
            false,
            [ new ObjectPropertySymbol("value", TypeSymbols.Number) ]
        );
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddType(itemType)
            .Build(LanguageVersion.Version1_2);
        BindingResult result = BindProgram(
            "var item: Item = { value: int = 1 };",
            environment,
            TypeSymbols.Void,
            LanguageProfiles.Version1_2
        );

        AssertDiagnostic(result, DiagnosticCodes.TypeMismatch);
    }

    [Test]
    public void RejectsRepresentationChangingExplicitReadOnlyPropertyType()
    {
        ObjectTypeSymbol itemType = new (
            "type.item",
            "Item",
            false,
            [
                new ObjectPropertySymbol(
                    "value",
                    TypeSymbols.Float,
                    false,
                    true
                ),
            ]
        );
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddType(itemType)
            .Build(LanguageVersion.Version1_2);
        BindingResult result = BindProgram(
            "var item: Item = { value$: int = 1 };",
            environment,
            TypeSymbols.Void,
            LanguageProfiles.Version1_2
        );

        AssertDiagnostic(result, DiagnosticCodes.TypeMismatch);
    }

    [Test]
    public void AllowsNullableOpenObjectAdditionalProperties()
    {
        ObjectTypeSymbol openType = new (
            "type.open",
            "Open",
            true,
            [ ]
        );
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddType(openType)
            .AddGlobal(
                "global.value",
                "value",
                TypeSymbols.Nullable(TypeSymbols.Int)
            )
            .Build();
        BindingResult result = BindProgram(
            "var item: Open = @{ extra: value };",
            environment,
            TypeSymbols.Void
        );

        Assert.That(result.Diagnostics, Is.Empty);
    }

    [Test]
    public void ReportsUnrelatedConditionalBranchTypes()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.condition", "condition", TypeSymbols.Bool)
            .Build();
        BindingResult result = BindExpression(
            "condition ? 1 : \"value\"",
            environment
        );

        AssertDiagnostic(result, DiagnosticCodes.TypeMismatch);
    }

    [Test]
    public void DoesNotInferCompositePrimitiveTypesBeforeVersionOneTwo()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.condition", "condition", TypeSymbols.Bool)
            .Build(LanguageVersion.Version1_1);
        BindingResult result = BindExpression(
            "condition ? [true] : [\"value\"]",
            environment,
            profile: LanguageProfiles.Version1_1
        );

        AssertDiagnostic(result, DiagnosticCodes.TypeMismatch);
    }

    [Test]
    public void ConvertsConditionalBranchesToTheirCommonType()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.condition", "condition", TypeSymbols.Bool)
            .Build();
        BindingResult result = BindExpression(
            "condition ? 1 : 2.5",
            environment
        );
        BoundRoot.Expression root = (BoundRoot.Expression)result.Root;
        BoundExpression.Conditional conditional =
            (BoundExpression.Conditional)root.Value;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(conditional.Type, Is.SameAs(TypeSymbols.Float));
            Assert.That(conditional.WhenTrue, Is.TypeOf<BoundExpression.Conversion>());
            Assert.That(result.Diagnostics, Is.Empty);
        }
    }

    [Test]
    public void InfersNullCoalescingCommonTypeFromNonNullLeftValue()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal(
                "global.value",
                "value",
                TypeSymbols.Nullable(TypeSymbols.Int)
            )
            .Build();
        BindingResult result = BindExpression("value ?? 2.5", environment);
        BoundRoot.Expression root = (BoundRoot.Expression)result.Root;
        BoundExpression.Coalescing coalescing =
            (BoundExpression.Coalescing)root.Value;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(coalescing.Type, Is.SameAs(TypeSymbols.Float));
            Assert.That(result.Diagnostics, Is.Empty);
        }
    }

    [Test]
    public void PreservesNullabilityWhenNullCoalescingRightOperandIsNullable()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal(
                "global.value",
                "value",
                TypeSymbols.Nullable(TypeSymbols.Int)
            )
            .Build();
        BindingResult result = BindExpression("value ?? null", environment);
        BoundRoot.Expression root = (BoundRoot.Expression)result.Root;
        BoundExpression.Coalescing coalescing =
            (BoundExpression.Coalescing)root.Value;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                TypeRelations.AreEquivalent(
                    coalescing.Type,
                    TypeSymbols.Nullable(TypeSymbols.Int)
                ),
                Is.True
            );
            Assert.That(result.Diagnostics, Is.Empty);
        }
    }

    [Test]
    public void ReportsNonNullableNullCoalescingLeftOperand()
    {
        BindingResult result = BindExpression(
            "1 ?? 2",
            new EnvironmentBuilder().Build()
        );

        AssertDiagnostic(result, DiagnosticCodes.OperatorNotDefined);
    }

    [Test]
    public void ReportsNonLiteralNullCoalescingLeftOperand()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.condition", "condition", TypeSymbols.Bool)
            .Build();
        BindingResult result = BindExpression(
            "(condition ? null : null) ?? 2",
            environment
        );

        AssertDiagnostic(result, DiagnosticCodes.OperatorNotDefined);
    }

    [Test]
    public void ReportsContextualNullCoalescingTypeMismatch()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal(
                "global.value",
                "value",
                TypeSymbols.Nullable(TypeSymbols.Int)
            )
            .Build();
        BindingResult result = BindExpression(
            "value ?? 1",
            environment,
            TypeSymbols.String
        );

        AssertDiagnostic(result, DiagnosticCodes.TypeMismatch);
        Assert.That(
            result.Diagnostics.Select(static diagnostic => diagnostic.Message),
            Has.None.Contains("have no common result type")
        );
    }

    [Test]
    public void NormalizesNullableOperatorOperandsWithCheckedConversions()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal(
                "global.value",
                "value",
                TypeSymbols.Nullable(TypeSymbols.Int)
            )
            .Build();
        BindingResult result = BindExpression("value + 1", environment);
        BoundRoot.Expression root = (BoundRoot.Expression)result.Root;
        BoundExpression.Binary binary = (BoundExpression.Binary)root.Value;
        BoundExpression.Conversion conversion =
            (BoundExpression.Conversion)binary.Left;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(conversion.ConversionKind, Is.EqualTo(ConversionKind.Checked));
            Assert.That(conversion.Type, Is.SameAs(TypeSymbols.Int));
            Assert.That(result.Diagnostics, Is.Empty);
        }
    }

    [Test]
    public void ReportsMissingRequiredObjectProperties()
    {
        ObjectTypeSymbol pointType = new (
            "type.point",
            "Point",
            false,
            [ new ObjectPropertySymbol("x", TypeSymbols.Int) ]
        );
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddType(pointType)
            .Build();
        BindingResult result = BindProgram(
            "var point: Point = {};",
            environment,
            TypeSymbols.Void
        );

        AssertDiagnostic(result, DiagnosticCodes.MissingObjectProperty);
    }

    [Test]
    public void DoesNotThrowForMalformedSources()
    {
        const string alphabet = "abc012+-*/%{}[]()?:;,.~@\"=<>!&|_ \n";
        string[] keywords =
        [
            "as",
            "bool",
            "break",
            "continue",
            "else",
            "false",
            "for",
            "has",
            "if",
            "int",
            "is",
            "null",
            "number",
            "object",
            "return",
            "string",
            "true",
            "unknown",
            "var",
            "while",
        ];
        Random random = new (481516);
        EnvironmentSchema environment = CreateEmptyEnvironment();

        for (int sourceIndex = 0; sourceIndex < 500; sourceIndex++)
        {
            string source;

            if (sourceIndex % 2 == 0)
            {
                int length = random.Next(0, 40);
                char[] characters = new char[length];

                for (int characterIndex = 0; characterIndex < length; characterIndex++)
                {
                    characters[characterIndex] = alphabet[random.Next(alphabet.Length)];
                }

                source = new string(characters);
            }
            else
            {
                int tokenCount = random.Next(0, 15);
                string[] tokens = new string[tokenCount];

                for (int tokenIndex = 0; tokenIndex < tokenCount; tokenIndex++)
                {
                    tokens[tokenIndex] = keywords[random.Next(keywords.Length)];
                }

                source = string.Join(' ', tokens);
            }

            SyntaxTree expressionTree = Parser.Parse(
                SourceText.From(source),
                CompilationMode.Expression
            );
            SyntaxTree programTree = Parser.Parse(
                SourceText.From(source),
                CompilationMode.Program
            );

            Assert.DoesNotThrow(() => Binder.Bind(expressionTree, environment));
            Assert.DoesNotThrow(() => Binder.Bind(programTree, environment));
            Assert.DoesNotThrow(
                () => Binder.Bind(programTree, environment, TypeSymbols.Int)
            );
        }
    }

    private static BindingResult BindExpression(
        string source,
        EnvironmentSchema environment,
        TypeSymbol? expectedType = null,
        LanguageProfile? profile = null
    )
    {
        SyntaxTree syntaxTree = Parser.Parse(
            SourceText.From(source),
            CompilationMode.Expression,
            profile ?? LanguageProfiles.Version1
        );

        return Binder.Bind(syntaxTree, environment, expectedType);
    }

    private static BindingResult BindProgram(
        string source,
        EnvironmentSchema environment,
        TypeSymbol resultType,
        LanguageProfile? profile = null
    )
    {
        SyntaxTree syntaxTree = Parser.Parse(
            SourceText.From(source),
            CompilationMode.Program,
            profile ?? LanguageProfiles.Version1
        );

        return Binder.Bind(syntaxTree, environment, resultType);
    }

    private static EnvironmentSchema CreateEmptyEnvironment(
        LanguageVersion languageVersion = LanguageVersion.Version1
    )
    {
        return new EnvironmentBuilder().Build(languageVersion);
    }

    private static void AssertDiagnostic(BindingResult result, string code)
    {
        Assert.That(
            result.Diagnostics.Select(static diagnostic => diagnostic.Code),
            Does.Contain(code)
        );
    }

    private static TExpression RequireInitializer<TExpression>(
        BoundStatement.VariableDeclaration declaration
    )
        where TExpression : BoundExpression
    {
        return declaration.Initializer as TExpression ??
            throw new AssertionException(
                $"Expected initializer of type '{typeof(TExpression).Name}'."
            );
    }
}
