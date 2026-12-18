using MuLang.Compiler;
using MuLang.Core;
using MuLang.Core.Diagnostics;
using MuLang.Core.Environment;
using MuLang.Core.Runtime;
using MuLang.Core.Symbols;
using MuLang.Core.Types;
using MuLang.IR;
using MuLang.IR.Serialization;

namespace MuLang.Exporters.DotNet.Tests.Exporting;

public sealed class DotNetExporterTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void SharesMutableGlobalsAndRebindsOnlyTheCalleeParameter(bool protectedRegion)
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.value", "value", TypeSymbols.Int, isMutable: true)
            .Build();
        const string declarations = """
                                    func update(input%: int): int {
                                        input = input + 1;
                                        value = input;
                                        return input;
                                    }
                                    """;
        string body = protectedRegion
            ? "var input = 40; try { update(input); } finally { value = value + 1; } return input + value;"
            : "var input = 40; update(input); value = value + 1; return input + value;";
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            declarations + body,
            environment,
            TypeSymbols.Int
        );
        IDictionary<string, object?> initial = new Dictionary<string, object?>
        {
            ["global.value"] = 0L,
        };
        DotNetRuntimeContext context = CreateContext(environment, initial);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(compiled(context), Is.EqualTo(82L));
            Assert.That(initial["global.value"], Is.EqualTo(0L));
        }
    }

    [TestCase(LanguageVersion.Version1, false)]
    [TestCase(LanguageVersion.Version1, true)]
    [TestCase(LanguageVersion.Version1_1, false)]
    [TestCase(LanguageVersion.Version1_1, true)]
    [TestCase(LanguageVersion.Version1_2, false)]
    [TestCase(LanguageVersion.Version1_2, true)]
    [TestCase(LanguageVersion.Version1_3, false)]
    [TestCase(LanguageVersion.Version1_3, true)]
    public void ValidatesUnusedInitialGlobalsBeforeCallingProviders(
        LanguageVersion version,
        bool missing
    )
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.unused", "unused", TypeSymbols.Int)
            .AddFunction("function.touch", "touch", [ ], TypeSymbols.Int)
            .Build(version);
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression("touch()", environment);
        bool called = false;
        DotNetRuntimeContext context = CreateContext(
            environment,
            missing ? [ ] : [ new KeyValuePair<string, object?>("global.unused", "wrong") ],
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.touch",
                    (_, _) =>
                    {
                        called = true;
                        return 42L;
                    }
                ),
            ]
        );
        MuLangRuntimeException exception = RequireRuntimeException(() => compiled(context));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                exception.Code,
                Is.EqualTo(missing ? DotNetRuntimeErrorCodes.MissingGlobal : DotNetRuntimeErrorCodes.InvalidRuntimeValue)
            );
            Assert.That(called, Is.False);
            Assert.That(
                RequireRuntimeException(() => compiled(context)).Code,
                Is.EqualTo(DotNetRuntimeErrorCodes.InvalidExecutionContext)
            );
        }
    }

    [TestCase("42")]
    [TestCase("1 / value")]
    public void RejectsContextReuseAfterSuccessfulOrFailedExecution(string source)
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.value", "value", TypeSymbols.Int)
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(source, environment);
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", 0L) ]
        );

        if (source == "42")
        {
            Assert.That(compiled(context), Is.EqualTo(42L));
        }
        else
        {
            Assert.That(
                RequireRuntimeException(() => compiled(context)).Code,
                Is.EqualTo(DotNetRuntimeErrorCodes.DivisionByZero)
            );
        }

        Assert.That(
            RequireRuntimeException(() => compiled(context)).Code,
            Is.EqualTo(DotNetRuntimeErrorCodes.InvalidExecutionContext)
        );
    }

    [Test]
    public void ProviderReentrySharesGlobalStateWithoutReinitialization()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.value", "value", TypeSymbols.Int, isMutable: true)
            .AddFunction("function.reenter", "reenter", [ ], TypeSymbols.Int)
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            "value = value + 1; return value < 2 ? reenter() : value;",
            environment,
            TypeSymbols.Int
        );
        DotNetRuntimeContext? context = null;
        context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", 0L) ],
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.reenter",
                    // ReSharper disable once AccessToModifiedClosure
                    (_, _) => compiled(context ?? throw new AssertionException("Expected a context."))
                ),
            ]
        );

        Assert.That(compiled(context), Is.EqualTo(2L));
    }

    [Test]
    public void RejectsCrossThreadEntryWhileProviderIsActive()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction("function.reenter", "reenter", [ ], TypeSymbols.Int)
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression("reenter()", environment);
        DotNetRuntimeContext? context = null;
        context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.reenter",
                    (_, _) => Task.Run(
                        // ReSharper disable once AccessToModifiedClosure
                        () => compiled(context ?? throw new AssertionException("Expected a context."))
                    ).GetAwaiter().GetResult()
                ),
            ]
        );
        MuLangRuntimeException exception = RequireRuntimeException(() => compiled(context));

        Assert.That(exception.Code, Is.EqualTo(DotNetRuntimeErrorCodes.InvalidExecutionContext));
    }

    [Test]
    public void CreateSupportsCanonicalAndLegacyParameterOrders()
    {
        EnvironmentSchema environment = new EnvironmentBuilder().Build();
        using CancellationTokenSource cancellation = new ();
        DotNetRuntimeContext canonical = DotNetRuntimeContext.Create(
            environment, [ ], [ ], 12, 34, 56, cancellation.Token
        );
#pragma warning disable CS0618
        DotNetRuntimeContext legacy = DotNetRuntimeContext.Create(
            environment, [ ], [ ], 12, 34, cancellation.Token, 56
        );
#pragma warning restore CS0618
        DotNetRuntimeContext named = DotNetRuntimeContext.Create(
            environment, [ ], [ ], cancellationToken: cancellation.Token, maximumUserFunctionCallDepth: 56
        );
        DotNetRuntimeContext abbreviated = DotNetRuntimeContext.Create(environment, [ ], [ ]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(canonical.CancellationToken, Is.EqualTo(cancellation.Token));
            Assert.That(legacy.CancellationToken, Is.EqualTo(cancellation.Token));
            Assert.That(named.CancellationToken, Is.EqualTo(cancellation.Token));
            Assert.That(canonical.MaximumTraversalDepth, Is.EqualTo(34));
            Assert.That(legacy.MaximumTraversalDepth, Is.EqualTo(34));
            Assert.That(canonical.MaximumUserFunctionCallDepth, Is.EqualTo(56));
            Assert.That(legacy.MaximumUserFunctionCallDepth, Is.EqualTo(56));
            Assert.That(named.MaximumUserFunctionCallDepth, Is.EqualTo(56));
            Assert.That(abbreviated.CancellationToken, Is.EqualTo(CancellationToken.None));
        }
    }

    [Test]
    public void ExecutesInterleavedVersionOneThreeDeclarations()
    {
        EnvironmentSchema environment = new EnvironmentBuilder().Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            """
            func create(): Box { return { item = { value = 42 } }; }
            type Box { item: Item }
            func unwrap(box: Box): Item { return box.item; }
            type Item { value: int }
            return unwrap(create()).value;
            """,
            environment,
            TypeSymbols.Int
        );

        Assert.That(compiled(CreateContext(environment)), Is.EqualTo(42L));
    }

    [Test]
    public void ExecutesContextuallyTypedSourceDeclaredObjects()
    {
        EnvironmentSchema environment = CreateEmptyEnvironment(
            LanguageVersion.Version1_2
        );
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            """
            type Counter { value: int };
            var counter: Counter = { value: int = 42 };
            return counter.value;
            """,
            environment,
            TypeSymbols.Int
        );

        Assert.That(compiled(CreateContext(environment)), Is.EqualTo(42L));
    }

    [Test]
    public void ExecutesSourceCatchAndFinally()
    {
        const string source = """
                              var result = 0;
                              try {
                                  throw { code = "failure", message = "Failure." };
                              } catch (failure) {
                                  result = failure.code == "failure" ? 1 : 0;
                              } finally {
                                  result = result + 1;
                              }
                              return result;
                              """;
        EnvironmentSchema environment = CreateEmptyEnvironment(
            LanguageVersion.Version1_2
        );
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.Int
        );

        Assert.That(compiled(CreateContext(environment)), Is.EqualTo(2L));
    }

    [Test]
    public void NormalizesNullErrorPrototypeProperties()
    {
        const string source = """
                              try {
                                  throw {
                                      code = "failure",
                                      message = "Failure.",
                                      cause = null,
                                      data = null
                                  };
                              } finally {
                              }
                              """;
        EnvironmentSchema environment = CreateEmptyEnvironment(
            LanguageVersion.Version1_2
        );
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.Void
        );
        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(CreateContext(environment))
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception.Error.Cause, Is.Null);
            Assert.That(exception.Error.ErrorData.IsPresent, Is.True);
            Assert.That(exception.Error.ErrorData.Value, Is.Null);
        }
    }

    [Test]
    public void DoesNotEvaluateUnrecognizedErrorPrototypeProperty()
    {
        const string source = """
                              try {
                                  throw {
                                      code = "failure",
                                      message = "Failure.",
                                      ignored = touch()
                                  };
                              } catch (failure) {
                                  return failure.code;
                              }
                              """;
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction("function.touch", "touch", [ ], TypeSymbols.Int)
            .Build(LanguageVersion.Version1_2);
        int calls = 0;
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.String
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.touch",
                    (_, _) =>
                    {
                        calls++;
                        return 1L;
                    }
                ),
            ]
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(compiled(context), Is.EqualTo("failure"));
            Assert.That(calls, Is.Zero);
        }
    }

    [Test]
    public void ExecutesSourceRethrowIntoOuterCatch()
    {
        const string source = """
                              try {
                                  try {
                                      throw { code = "failure", message = "Failure." };
                                  } catch {
                                      throw;
                                  }
                              } catch (failure) {
                                  return failure.message;
                              }
                              """;
        EnvironmentSchema environment = CreateEmptyEnvironment(
            LanguageVersion.Version1_2
        );
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.String
        );

        Assert.That(
            compiled(CreateContext(environment)),
            Is.EqualTo("Failure.")
        );
    }

    [Test]
    public void ExecutesFinallyForReturnAndOutwardLoopTransfer()
    {
        const string source = """
                              var count = 0;
                              while (true) {
                                  try {
                                      break;
                                  } finally {
                                      count = count + 1;
                                  }
                              }
                              try {
                                  return count;
                              } finally {
                                  record();
                              }
                              """;
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction("function.record", "record", [ ], TypeSymbols.Void)
            .Build(LanguageVersion.Version1_2);
        int calls = 0;
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.Int
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.record",
                    (_, _) =>
                    {
                        calls++;
                        return null;
                    }
                ),
            ]
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(compiled(context), Is.EqualTo(1L));
            Assert.That(calls, Is.EqualTo(1));
        }
    }

    [Test]
    public void UncatchableProviderErrorBypassesSourceFinally()
    {
        const string source = """
                              try {
                                  fail();
                              } finally {
                                  record();
                              }
                              """;
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction("function.fail", "fail", [ ], TypeSymbols.Void)
            .AddFunction("function.record", "record", [ ], TypeSymbols.Void)
            .Build(LanguageVersion.Version1_2);
        int calls = 0;
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.Void
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.fail",
                    static (_, _) => throw new InvalidOperationException()
                ),
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.record",
                    (_, _) =>
                    {
                        calls++;
                        return null;
                    }
                ),
            ]
        );

        Assert.That(
            () => compiled(context),
            Throws.TypeOf<MuLangRuntimeException>()
        );
        Assert.That(calls, Is.Zero);
    }

    [Test]
    public void CatchableProviderErrorRunsSourceCatchAndFinally()
    {
        const string source = """
                              var result = "";
                              try {
                                  fail();
                              } catch (failure) {
                                  result = failure.code;
                              } finally {
                                  record();
                              }
                              return result;
                              """;
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction("function.fail", "fail", [ ], TypeSymbols.Void)
            .AddFunction("function.record", "record", [ ], TypeSymbols.Void)
            .Build(LanguageVersion.Version1_2);
        int calls = 0;
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.String
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.fail",
                    static (invocation, _) =>
                    {
                        invocation.ThrowApplicationError(
                            "provider-failure",
                            "Failure."
                        );
                        throw new AssertionException(
                            "Application error did not terminate provider execution."
                        );
                    }
                ),
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.record",
                    (_, _) =>
                    {
                        calls++;
                        return null;
                    }
                ),
            ]
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(compiled(context), Is.EqualTo("provider-failure"));
            Assert.That(calls, Is.EqualTo(1));
        }
    }

    [Test]
    public void SourceFinallyErrorReplacesPendingReturn()
    {
        const string source = """
                              try {
                                  return 1;
                              } finally {
                                  throw {
                                      code = "cleanup-failure",
                                      message = "Cleanup failed."
                                  };
                              }
                              """;
        EnvironmentSchema environment = CreateEmptyEnvironment(
            LanguageVersion.Version1_2
        );
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.Int
        );
        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(CreateContext(environment))
        );

        Assert.That(exception.Error.Code, Is.EqualTo("cleanup-failure"));
    }

    [Test]
    public void ThrowsExistingErrorValueWithoutRenormalizingIt()
    {
        const string source = """
                              try {
                                  throw failure();
                              } catch (caught) {
                                  return caught.code;
                              }
                              """;
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction(
                "function.failure",
                "failure",
                [ ],
                TypeSymbols.ErrorValue
            )
            .Build(LanguageVersion.Version1_2);
        RuntimeError error = new (
            "existing",
            "Existing.",
            RuntimeErrorCategory.Application,
            true,
            default,
            [ ],
            null,
            RuntimeErrorData.Absent
        );
        ProviderErrorValue value = new (error);
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.String
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.failure",
                    (_, _) => value
                ),
            ]
        );

        Assert.That(compiled(context), Is.EqualTo("existing"));
    }

    [Test]
    public void RuntimeErrorFactoryDefaultsToAbsentPayload()
    {
        MuLangRuntimeException exception = DotNetRuntimeErrorFactory.Create(
            "failure",
            "Failure.",
            RuntimeErrorCategory.Application,
            true,
            default
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception.InnerException, Is.Null);
            Assert.That(exception.Error.Cause, Is.Null);
            Assert.That(exception.Error.ErrorData, Is.EqualTo(RuntimeErrorData.Absent));
        }
    }

    [Test]
    public void RuntimeErrorFactoryPreservesPresentNullPayload()
    {
        Exception innerException = new InvalidOperationException("Host failure.");
        MuLangRuntimeException exception = DotNetRuntimeErrorFactory.Create(
            "failure",
            "Failure.",
            RuntimeErrorCategory.Application,
            true,
            default,
            innerException,
            errorData: RuntimeErrorData.Present(null)
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception.Error.ErrorData.IsPresent, Is.True);
            Assert.That(exception.Error.ErrorData.Value, Is.Null);
            Assert.That(exception.InnerException, Is.SameAs(innerException));
        }
    }

    [Test]
    public void ExecutesArithmeticExpression()
    {
        EnvironmentSchema environment = CreateEmptyEnvironment();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "1 + 2 * 3",
            environment
        );
        DotNetRuntimeContext context = CreateContext(environment);

        Assert.That(compiled(context), Is.EqualTo(7L));
    }

    [TestCase(true)]
    [TestCase(42L)]
    [TestCase(2.5)]
    [TestCase("value")]
    public void PreservesPrimitiveRuntimeRepresentations(object value)
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.value", "value", TypeSymbols.Primitive)
            .Build(LanguageVersion.Version1_2);
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "value",
            environment,
            TypeSymbols.Primitive
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", value) ]
        );

        Assert.That(compiled(context), Is.EqualTo(value));
    }

    [Test]
    public void ExecutesPrimitiveConcatenationAndRefinement()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.value", "value", TypeSymbols.Primitive)
            .Build(LanguageVersion.Version1_2);
        Func<DotNetRuntimeContext, object?> concatenate = CompileExpression(
            "\"value: \" + value",
            environment
        );
        Func<DotNetRuntimeContext, object?> refine = CompileExpression(
            "value as string",
            environment
        );
        DotNetRuntimeContext stringContext = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", "text") ]
        );
        DotNetRuntimeContext integerContext = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", 42L) ]
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(concatenate(integerContext), Is.EqualTo("value: 42"));
            Assert.That(refine(stringContext), Is.EqualTo("text"));
            Assert.That(
                RequireRuntimeException(
                    () => refine(
                        CreateContext(
                            environment,
                            [ new KeyValuePair<string, object?>("global.value", 42L) ]
                        )
                    )
                ).Code,
                Is.EqualTo(DotNetRuntimeErrorCodes.InvalidConversion)
            );
        }
    }

    [TestCase(null, "value: null")]
    [TestCase(42L, "value: 42")]
    public void ExecutesNullablePrimitiveConcatenation(
        object? value,
        string expected
    )
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal(
                "global.value",
                "value",
                TypeSymbols.Nullable(TypeSymbols.Primitive)
            )
            .Build(LanguageVersion.Version1_2);
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "\"value: \" + value",
            environment
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", value) ]
        );

        Assert.That(compiled(context), Is.EqualTo(expected));
    }

    [Test]
    public void ResolvesGlobalsAndProviderFunctionsById()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.value", "value", TypeSymbols.Int)
            .AddFunction(
                "function.increment",
                "increment",
                [ new ParameterSymbol("value", TypeSymbols.Int) ],
                TypeSymbols.Int
            )
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "increment(value)",
            environment
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", 41L) ],
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.increment",
                    static (_, arguments) =>
                        (long)(arguments[0] ??
                            throw new AssertionException("Expected an argument.")) + 1
                ),
            ]
        );

        Assert.That(compiled(context), Is.EqualTo(42L));
    }

    [Test]
    public void PreservesShortCircuitEvaluation()
    {
        int invocationCount = 0;
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction("function.touch", "touch", [ ], TypeSymbols.Bool)
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "false && touch()",
            environment
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.touch",
                    (_, _) =>
                    {
                        invocationCount++;
                        return true;
                    }
                ),
            ]
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(compiled(context), Is.False);
            Assert.That(invocationCount, Is.Zero);
        }
    }

    [Test]
    public void NullCoalescingEvaluatesFallbackOnlyForNull()
    {
        int invocationCount = 0;
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal(
                "global.value",
                "value",
                TypeSymbols.Nullable(TypeSymbols.Int)
            )
            .AddFunction("function.fallback", "fallback", [ ], TypeSymbols.Int)
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "value ?? fallback()",
            environment
        );
        IEnumerable<KeyValuePair<string, DotNetProviderFunction>> functions =
        [
            new (
                "function.fallback",
                (_, _) =>
                {
                    invocationCount++;
                    return 42L;
                }
            ),
        ];
        DotNetRuntimeContext nonNullContext = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", 7L) ],
            functions
        );
        DotNetRuntimeContext nullContext = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", null) ],
            functions
        );

        object? nonNullResult = compiled(nonNullContext);
        object? nullResult = compiled(nullContext);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(nonNullResult, Is.EqualTo(7L));
            Assert.That(nullResult, Is.EqualTo(42L));
            Assert.That(invocationCount, Is.EqualTo(1));
        }
    }

    [Test]
    public void NullCoalescingEvaluatesRightOperandForNullLiteral()
    {
        EnvironmentSchema environment = CreateEmptyEnvironment();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "null ?? 42",
            environment
        );

        Assert.That(compiled(CreateContext(environment)), Is.EqualTo(42L));
    }

    [TestCase(1L, 1.0)]
    [TestCase(null, 2.5)]
    public void NullCoalescingConvertsToTheCommonNumericType(
        object? value,
        double expected
    )
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal(
                "global.value",
                "value",
                TypeSymbols.Nullable(TypeSymbols.Int)
            )
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "value ?? 2.5",
            environment
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", value) ]
        );

        Assert.That(compiled(context), Is.EqualTo(expected));
    }

    [TestCase("false & touch()", false)]
    [TestCase("true | touch()", true)]
    [TestCase("true ^ touch()", false)]
    public void BooleanEagerOperatorsEvaluateBothOperands(
        string source,
        bool expected
    )
    {
        int invocationCount = 0;
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction("function.touch", "touch", [ ], TypeSymbols.Bool)
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            source,
            environment
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.touch",
                    (_, _) =>
                    {
                        invocationCount++;
                        return true;
                    }
                ),
            ]
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(compiled(context), Is.EqualTo(expected));
            Assert.That(invocationCount, Is.EqualTo(1));
        }
    }

    [Test]
    public void ExecutesForLoopAndLocalAssignments()
    {
        const string source = """
                              var sum = 0;
                              for (var index = 0; index < 5; index = index + 1)
                                  sum = sum + index;
                              return sum;
                              """;
        EnvironmentSchema environment = CreateEmptyEnvironment();
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.Int
        );

        Assert.That(compiled(CreateContext(environment)), Is.EqualTo(10L));
    }

    [Test]
    public void BreakCanExitMultipleNestedLoops()
    {
        const string source = """
                              var count = 0;
                              for (var outer = 0; outer < 3; outer = outer + 1) {
                                  for (var inner = 0; inner < 3; inner = inner + 1) {
                                      count = count + 1;
                                      break 2;
                                  }
                              }
                              return count;
                              """;
        EnvironmentSchema environment = CreateEmptyEnvironment();
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.Int
        );

        Assert.That(compiled(CreateContext(environment)), Is.EqualTo(1L));
    }

    [Test]
    public void ContinueCanAdvanceAnOuterLoop()
    {
        const string source = """
                              var count = 0;
                              for (var outer = 0; outer < 3; outer = outer + 1) {
                                  for (var inner = 0; inner < 3; inner = inner + 1) {
                                      count = count + 1;
                                      continue 2;
                                  }
                              }
                              return count;
                              """;
        EnvironmentSchema environment = CreateEmptyEnvironment();
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.Int
        );

        Assert.That(compiled(CreateContext(environment)), Is.EqualTo(3L));
    }

    [Test]
    public void ExecutesArrayCreationMutationIndexingAndLength()
    {
        const string source = """
                              var values: int[] = [1, 2];
                              values[0] = 3;
                              return values.length + values[0];
                              """;
        EnvironmentSchema environment = CreateEmptyEnvironment();
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.Int
        );

        Assert.That(compiled(CreateContext(environment)), Is.EqualTo(5L));
    }

    [Test]
    public void ExecutesReadOnlyArrayLiteralReadsAndLength()
    {
        EnvironmentSchema environment = CreateEmptyEnvironment(LanguageVersion.Version1_1);
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "$[1, 2].length + $[3][0]",
            environment,
            TypeSymbols.Int
        );

        Assert.That(compiled(CreateContext(environment)), Is.EqualTo(5L));
    }

    [Test]
    public void ExecutesNestedReadOnlyArraysAndReadOnlyReturns()
    {
        const string source = """
                              func values(): int[]$ {
                                  return $[1];
                              }
                              return $[values()][0][0];
                              """;
        EnvironmentSchema environment = CreateEmptyEnvironment(LanguageVersion.Version1_1);
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.Int
        );

        Assert.That(compiled(CreateContext(environment)), Is.EqualTo(1L));
    }

    [Test]
    public void PreservesIdentityAcrossReadOnlyViews()
    {
        EnvironmentSchema environment = CreateEmptyEnvironment(LanguageVersion.Version1_1);
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "[1] === ([1] as int[]$)",
            environment,
            TypeSymbols.Bool
        );
        MutableArrayValue value = new ([ 1L ]);
        EnvironmentSchema globalEnvironment = new EnvironmentBuilder()
            .AddGlobal("global.values", "values", TypeSymbols.Array(TypeSymbols.Int))
            .Build(LanguageVersion.Version1_1);
        Func<DotNetRuntimeContext, object?> globalCompiled = CompileExpression(
            "values === (values as int[]$)",
            globalEnvironment,
            TypeSymbols.Bool
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(compiled(CreateContext(environment)), Is.False);
            Assert.That(
                globalCompiled(
                    CreateContext(
                        globalEnvironment,
                        [ new KeyValuePair<string, object?>("global.values", value) ]
                    )
                ),
                Is.True
            );
        }
    }

    [Test]
    public void MutableAliasUpdatesReadOnlyView()
    {
        const string source = """
                              var mutable = [1];
                              var view: int[]$ = mutable;
                              mutable[0] = 2;
                              return view[0];
                              """;
        EnvironmentSchema environment = CreateEmptyEnvironment(LanguageVersion.Version1_1);
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.Int
        );

        Assert.That(compiled(CreateContext(environment)), Is.EqualTo(2L));
    }

    [Test]
    public void CheckedMutableCapabilityAcquisitionUsesRuntimeCapability()
    {
        EnvironmentSchema environment = CreateEmptyEnvironment(LanguageVersion.Version1_1);
        Func<DotNetRuntimeContext, object?> mutableCast = CompileExpression(
            "[1] as int[]$ as int[]",
            environment,
            TypeSymbols.Array(TypeSymbols.Int)
        );
        Func<DotNetRuntimeContext, object?> readOnlyLiteralCast = CompileExpression(
            "$[1] as int[]",
            environment,
            TypeSymbols.Array(TypeSymbols.Int)
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                mutableCast(CreateContext(environment)),
                Is.InstanceOf<IDotNetArrayValue>()
            );
            MuLangRuntimeException exception = RequireRuntimeException(
                () => readOnlyLiteralCast(CreateContext(environment))
            );
            Assert.That(exception.Code, Is.EqualTo(DotNetRuntimeErrorCodes.InvalidConversion));
        }
    }

    [Test]
    public void AcceptsGenuinelyReadOnlyProviderArrays()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal(
                "global.values",
                "values",
                TypeSymbols.ReadOnlyArray(TypeSymbols.Int)
            )
            .Build(LanguageVersion.Version1_1);
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "values[0]",
            environment,
            TypeSymbols.Int
        );
        ReadOnlyArrayValue values = new ([ 7L ]);

        Assert.That(
            compiled(
                CreateContext(
                    environment,
                    [ new KeyValuePair<string, object?>("global.values", values) ]
                )
            ),
            Is.EqualTo(7L)
        );
    }

    [Test]
    public void ArrayTypeTestsInspectRuntimeCapabilityAndShape()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal(
                "global.values",
                "values",
                TypeSymbols.ReadOnlyArray(TypeSymbols.Unknown)
            )
            .Build(LanguageVersion.Version1_1);
        Func<DotNetRuntimeContext, object?> mutableTest = CompileExpression(
            "values is int[]",
            environment,
            TypeSymbols.Bool
        );
        Func<DotNetRuntimeContext, object?> readOnlyTest = CompileExpression(
            "values is int[]$",
            environment,
            TypeSymbols.Bool
        );
        ReadOnlyArrayValue values = new ([ 1L ]);
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.values", values) ]
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(mutableTest(context), Is.False);
            Assert.That(
                readOnlyTest(
                    CreateContext(
                        environment,
                        [ new KeyValuePair<string, object?>("global.values", values) ]
                    )
                ),
                Is.True
            );
        }
    }

    [Test]
    public void PassesOriginalMutableArrayToTrustedReadOnlyProvider()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.values", "values", TypeSymbols.Array(TypeSymbols.Int))
            .AddFunction(
                "function.inspect",
                "inspect",
                [
                    new ParameterSymbol(
                        "first",
                        TypeSymbols.ReadOnlyArray(TypeSymbols.Number)
                    ),
                    new ParameterSymbol(
                        "second",
                        TypeSymbols.ReadOnlyArray(TypeSymbols.Number)
                    ),
                ],
                TypeSymbols.Bool
            )
            .Build(LanguageVersion.Version1_1);
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "inspect(values, values)",
            environment,
            TypeSymbols.Bool
        );
        MutableArrayValue values = new ([ 1L ]);
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.values", values) ],
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.inspect",
                    (_, arguments) =>
                        arguments[0] is IDotNetArrayValue first &&
                        ReferenceEquals(arguments[0], values) &&
                        ReferenceEquals(arguments[0], arguments[1]) &&
                        first.TrySetElement(0, 2L)
                ),
            ]
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(compiled(context), Is.True);
            Assert.That(values.TryGetElement(0, out object? value), Is.True);
            Assert.That(value, Is.EqualTo(2L));
        }
    }

    [Test]
    public void ExecutionDelegateReturnsStructuredSuccessAndFailure()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.denominator", "denominator", TypeSymbols.Int)
            .Build();
        DotNetExportResult export = ExportResult(
            LowerExpression(
                "1 / denominator",
                environment,
                TypeSymbols.Int
            ),
            environment
        );
        Func<DotNetRuntimeContext, ExecutionResult> execute =
            export.ExecutionDelegate ??
            throw new AssertionException("Expected a result-returning delegate.");

        ExecutionResult success = execute(
            CreateContext(
                environment,
                [ new KeyValuePair<string, object?>("global.denominator", 1L) ]
            )
        );
        ExecutionResult failure = execute(
            CreateContext(
                environment,
                [ new KeyValuePair<string, object?>("global.denominator", 0L) ]
            )
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(success.IsSuccess, Is.True);
            Assert.That(success.Value, Is.EqualTo(1L));
            Assert.That(success.Error, Is.Null);
            Assert.That(success.HostException, Is.Null);
            Assert.That(failure.IsSuccess, Is.False);
            Assert.That(failure.Value, Is.Null);
            Assert.That(failure.Error, Is.Not.Null);
            Assert.That(failure.HostException, Is.Null);
            Assert.That(
                failure.Error!.Category,
                Is.EqualTo(RuntimeErrorCategory.Operation)
            );
            Assert.That(failure.Error.IsCatchable, Is.True);
            Assert.That(
                failure.Error.Frames.Select(static frame => frame.FunctionId),
                Is.EqualTo([ "$entry" ])
            );
        }
    }

    [Test]
    public void DelegateTracksRecordExecutionDelegateChanges()
    {
        EnvironmentSchema environment = CreateEmptyEnvironment();
        DotNetExportResult exported = ExportResult(
            LowerExpression("42", environment, TypeSymbols.Int),
            environment
        );
        DotNetExportResult original = new (
            null,
            DiagnosticCollection.Empty
        );
        DotNetExportResult clone = original with
        {
            ExecutionDelegate = exported.ExecutionDelegate,
        };

        object result =
            clone.Delegate?.Invoke(CreateContext(environment)) ??
            throw new AssertionException("Expected an exception-based delegate.");

        Assert.That(result, Is.EqualTo(42L));
    }

    [Test]
    public void DerivedDelegatePreservesRuntimeErrorPropagationThroughProviders()
    {
        EnvironmentSchema innerEnvironment = new EnvironmentBuilder()
            .AddGlobal("global.denominator", "denominator", TypeSymbols.Int)
            .Build();
        DotNetExportResult innerExport = ExportResult(
            LowerExpression(
                "1 / denominator",
                innerEnvironment,
                TypeSymbols.Int
            ),
            innerEnvironment
        );
        Func<DotNetRuntimeContext, object?> inner =
            innerExport.Delegate ??
            throw new AssertionException("Expected an exception-based delegate.");
        DotNetRuntimeContext innerContext = CreateContext(
            innerEnvironment,
            [ new KeyValuePair<string, object?>("global.denominator", 0L) ]
        );
        EnvironmentSchema outerEnvironment = new EnvironmentBuilder()
            .AddFunction("function.inner", "inner", [ ], TypeSymbols.Int)
            .Build();
        DotNetExportResult outerExport = ExportResult(
            LowerExpression("inner()", outerEnvironment, TypeSymbols.Int),
            outerEnvironment
        );
        DotNetRuntimeContext outerContext = CreateContext(
            outerEnvironment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.inner",
                    (_, _) => inner(innerContext)
                ),
            ]
        );

        ExecutionResult result =
            outerExport.ExecutionDelegate?.Invoke(outerContext) ??
            throw new AssertionException("Expected a result-returning delegate.");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error!.Code, Is.EqualTo(DotNetRuntimeErrorCodes.DivisionByZero));
            Assert.That(result.Error.Category, Is.EqualTo(RuntimeErrorCategory.Operation));
            Assert.That(result.Error.IsCatchable, Is.True);
        }
    }

    [Test]
    public void RuntimeErrorContainsUserFunctionStack()
    {
        const string source = """
                              func inner(value: int): int {
                                  return 1 / value;
                              }
                              func outer(value: int): int {
                                  return inner(value);
                              }
                              return outer(denominator);
                              """;
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.denominator", "denominator", TypeSymbols.Int)
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.Int
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.denominator", 0L) ]
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                exception.Error.Frames.Select(static frame => frame.FunctionId),
                Is.EqualTo([ "user:0", "user:1", "$entry" ])
            );
            Assert.That(
                exception.Error.Frames.Select(static frame => frame.DisplayName),
                Is.EqualTo([ "inner", "outer", "$entry" ])
            );
        }
    }

    [Test]
    public void MuIrRoundTripPreservesStackFrameDisplayNames()
    {
        const string source = """
                              func divide(value: int): int {
                                  return 1 / value;
                              }
                              return divide(denominator);
                              """;
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.denominator", "denominator", TypeSymbols.Int)
            .Build();
        IrProgram compiled = LowerProgram(
            source,
            environment,
            TypeSymbols.Int,
            new Uri("file:///sample.mu")
        );
        MuIrReadResult read = MuIrReader.Read(
            MuIrWriter.WriteToString(compiled)
        );
        IrProgram program = read.Program ??
            throw new AssertionException("Expected a round-tripped program.");
        Func<DotNetRuntimeContext, object?> execute = Export(
            program,
            environment
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.denominator", 0L) ]
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => execute(context)
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(read.Diagnostics, Is.Empty);
            Assert.That(
                exception.Error.Frames.Select(static frame => frame.FunctionId),
                Is.EqualTo([ "user:0", "$entry" ])
            );
            Assert.That(
                exception.Error.Frames.Select(static frame => frame.DisplayName),
                Is.EqualTo([ "divide", "$entry" ])
            );
            Assert.That(
                exception.Location?.SourceDocument,
                Is.EqualTo(new Uri("file:///sample.mu"))
            );
            Assert.That(exception.Location?.Start.Line, Is.EqualTo(2));
            Assert.That(
                exception.Error.Frames
                    .Select(static frame => frame.CallLocation?.Start.Line),
                Is.EqualTo([ 4, 4 ])
            );
        }
    }

    [Test]
    public void ProviderContextReportsApplicationFailure()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction("function.fail", "fail", [ ], TypeSymbols.Int)
            .Build();
        object data = new ();
        RuntimeError cause = new (
            "dependency-failure",
            "A dependency failed.",
            RuntimeErrorCategory.Application,
            true,
            default,
            [ ],
            null,
            RuntimeErrorData.Absent
        );
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "fail()",
            environment,
            TypeSymbols.Int
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.fail",
                    (invocation, _) =>
                    {
                        invocation.ThrowApplicationError(
                            "invalid-request",
                            "The request is invalid.",
                            cause,
                            RuntimeErrorData.Present(data)
                        );
                        return null;
                    }
                ),
            ]
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception.Error.Code, Is.EqualTo("invalid-request"));
            Assert.That(
                exception.Error.Category,
                Is.EqualTo(RuntimeErrorCategory.Application)
            );
            Assert.That(exception.Error.IsCatchable, Is.True);
            Assert.That(exception.Error.Cause, Is.SameAs(cause));
            Assert.That(exception.Error.ErrorData.Value, Is.SameAs(data));
            Assert.That(exception.InnerException, Is.TypeOf<MuLangProviderException>());
        }
    }

    [Test]
    public void ProviderContextPreservesPresentNullApplicationErrorData()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction("function.fail", "fail", [ ], TypeSymbols.Int)
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "fail()",
            environment,
            TypeSymbols.Int
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.fail",
                    static (invocation, _) =>
                    {
                        invocation.ThrowApplicationError(
                            "invalid-request",
                            "The request is invalid.",
                            null,
                            RuntimeErrorData.Present(null)
                        );
                        return null;
                    }
                ),
            ]
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception.Error.ErrorData.IsPresent, Is.True);
            Assert.That(exception.Error.ErrorData.Value, Is.Null);
            Assert.That(
                exception.InnerException,
                Is.TypeOf<MuLangProviderException>()
            );
        }
    }

    [Test]
    public void ReadsProviderErrorValueProperties()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.failure", "failure", TypeSymbols.ErrorValue)
            .Build(LanguageVersion.Version1_2);
        RuntimeError error = new (
            "invalid-request",
            "The request is invalid.",
            RuntimeErrorCategory.Application,
            true,
            default,
            [ ],
            null,
            RuntimeErrorData.Absent
        );
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "failure.code + \": \" + failure.message",
            environment,
            TypeSymbols.String
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [
                new KeyValuePair<string, object?>(
                    "global.failure",
                    new ProviderErrorValue(error)
                ),
            ]
        );

        Assert.That(
            compiled(context),
            Is.EqualTo("invalid-request: The request is invalid.")
        );
    }

    [Test]
    public void ExceptionRegionHandlesCatchableProviderError()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction("function.fail", "fail", [ ], TypeSymbols.Void)
            .Build();
        IrFunction entry = new (
            "$entry",
            TypeSymbols.Int,
            0,
            [
                new IrSlot(
                    0,
                    IrSlotKind.Temporary,
                    TypeSymbols.Int,
                    IrSlotMutability.Mutable,
                    0
                ),
                new IrSlot(
                    1,
                    IrSlotKind.Local,
                    TypeSymbols.ErrorValue,
                    IrSlotMutability.ReadOnly,
                    1
                ),
            ],
            [
                new IrBasicBlock(
                    0,
                    [
                        new IrInstruction.Constant(
                            default,
                            0,
                            TypeSymbols.Int,
                            0L
                        ),
                        new IrInstruction.ProviderCall(
                            default,
                            null,
                            "function.fail",
                            TypeSymbols.Void,
                            [ ]
                        ),
                    ],
                    new IrTerminator.Return(default, 0),
                    0
                ),
                new IrBasicBlock(
                    1,
                    [
                        new IrInstruction.Constant(
                            default,
                            0,
                            TypeSymbols.Int,
                            42L
                        ),
                    ],
                    new IrTerminator.Return(default, 0),
                    1
                ),
            ],
            [
                new IrLifetimeRegion(0, null, 0),
                new IrLifetimeRegion(1, 0, 1),
            ],
            [
                new IrExceptionRegion(
                    0,
                    null,
                    null,
                    new IrExceptionProtectedRegion(0, [ 0 ]),
                    new IrExceptionHandler(1, [ 1 ], 1),
                    null
                ),
            ]
        );
        IrProgram program = new (
            environment.Fingerprint,
            CompilationMode.Expression,
            LanguageProfiles.Version1_2.Fingerprint,
            entry,
            [ ]
        );
        DotNetExportResult export = DotNetExporter.Export(program, environment);
        DotNetRuntimeContext context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.fail",
                    static (invocation, _) =>
                    {
                        invocation.ThrowApplicationError(
                            "expected",
                            "Expected failure."
                        );
                        return null;
                    }
                ),
            ]
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                export.Diagnostics.Select(
                    static diagnostic => diagnostic.Message
                ),
                Is.Empty
            );
            Assert.That(export.Delegate!(context), Is.EqualTo(42L));
        }
    }

    [Test]
    public void ExceptionRegionRunsCleanupForReturn()
    {
        int cleanupCount = 0;
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction("function.cleanup", "cleanup", [ ], TypeSymbols.Void)
            .Build();
        IrFunction entry = new (
            "$entry",
            TypeSymbols.Int,
            0,
            [
                new IrSlot(
                    0,
                    IrSlotKind.Temporary,
                    TypeSymbols.Int,
                    IrSlotMutability.Mutable,
                    0
                ),
            ],
            [
                new IrBasicBlock(
                    0,
                    [
                        new IrInstruction.Constant(
                            default,
                            0,
                            TypeSymbols.Int,
                            7L
                        ),
                    ],
                    new IrTerminator.Return(default, 0),
                    0
                ),
                new IrBasicBlock(
                    1,
                    [
                        new IrInstruction.ProviderCall(
                            default,
                            null,
                            "function.cleanup",
                            TypeSymbols.Void,
                            [ ]
                        ),
                    ],
                    new IrTerminator.Resume(default),
                    0
                ),
            ],
            [ new IrLifetimeRegion(0, null, 0) ],
            [
                new IrExceptionRegion(
                    0,
                    null,
                    null,
                    new IrExceptionProtectedRegion(0, [ 0 ]),
                    null,
                    new IrExceptionCleanup(1, [ 1 ])
                ),
            ]
        );
        IrProgram program = new (
            environment.Fingerprint,
            CompilationMode.Expression,
            LanguageProfiles.Version1_2.Fingerprint,
            entry,
            [ ]
        );
        DotNetExportResult export = DotNetExporter.Export(program, environment);
        DotNetRuntimeContext context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.cleanup",
                    (_, _) =>
                    {
                        cleanupCount++;
                        return null;
                    }
                ),
            ]
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(export.Delegate!(context), Is.EqualTo(7L));
            Assert.That(cleanupCount, Is.EqualTo(1));
        }
    }

    [Test]
    public void ExceptionRegionBypassesCleanupForUncatchableError()
    {
        int cleanupCount = 0;
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction("function.fail", "fail", [ ], TypeSymbols.Void)
            .AddFunction("function.cleanup", "cleanup", [ ], TypeSymbols.Void)
            .Build();
        IrFunction entry = new (
            "$entry",
            TypeSymbols.Void,
            0,
            [ ],
            [
                new IrBasicBlock(
                    0,
                    [
                        new IrInstruction.ProviderCall(
                            default,
                            null,
                            "function.fail",
                            TypeSymbols.Void,
                            [ ]
                        ),
                    ],
                    new IrTerminator.Return(default, null),
                    0
                ),
                new IrBasicBlock(
                    1,
                    [
                        new IrInstruction.ProviderCall(
                            default,
                            null,
                            "function.cleanup",
                            TypeSymbols.Void,
                            [ ]
                        ),
                    ],
                    new IrTerminator.Resume(default),
                    0
                ),
            ],
            [ new IrLifetimeRegion(0, null, 0) ],
            [
                new IrExceptionRegion(
                    0,
                    null,
                    null,
                    new IrExceptionProtectedRegion(0, [ 0 ]),
                    null,
                    new IrExceptionCleanup(1, [ 1 ])
                ),
            ]
        );
        IrProgram program = new (
            environment.Fingerprint,
            CompilationMode.Program,
            LanguageProfiles.Version1_2.Fingerprint,
            entry,
            [ ]
        );
        DotNetExportResult export = DotNetExporter.Export(program, environment);
        DotNetRuntimeContext context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.fail",
                    static (_, _) => throw new InvalidOperationException("Failure.")
                ),
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.cleanup",
                    (_, _) =>
                    {
                        cleanupCount++;
                        return null;
                    }
                ),
            ]
        );

        ExecutionResult result = export.ExecutionDelegate!(context);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error!.IsCatchable, Is.False);
            Assert.That(cleanupCount, Is.Zero);
        }
    }

    [Test]
    public void ProviderContextExposesCanonicalRuntimeServices()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.item", "item", TypeSymbols.Object)
            .AddGlobal(
                "global.values",
                "values",
                TypeSymbols.ReadOnlyArray(TypeSymbols.Int)
            )
            .AddFunction(
                "function.inspect",
                "inspect",
                [
                    new ParameterSymbol("item", TypeSymbols.Object),
                    new ParameterSymbol(
                        "values",
                        TypeSymbols.ReadOnlyArray(TypeSymbols.Int)
                    ),
                ],
                TypeSymbols.Bool
            )
            .Build(LanguageVersion.Version1_1);
        MutableObjectValue item = new (
            [ new KeyValuePair<string, object?>("value", 7L) ]
        );
        ReadOnlyArrayValue values = new ([ 7L ]);
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "inspect(item, values)",
            environment,
            TypeSymbols.Bool
        );
        DotNetProviderInvocationContext? capturedContext = null;
        DotNetRuntimeContext context = CreateContext(
            environment,
            [
                new KeyValuePair<string, object?>("global.item", item),
                new KeyValuePair<string, object?>("global.values", values),
            ],
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.inspect",
                    (invocation, arguments) =>
                    {
                        capturedContext = invocation;
                        IEnumerable<string> names =
                            invocation.GetObjectPropertyNames(arguments[0]!);
                        bool hasProperty = invocation.TryGetObjectProperty(
                            arguments[0]!,
                            "value",
                            out object? propertyValue
                        );
                        int count = invocation.GetReadOnlyArrayCount(arguments[1]!);
                        bool hasElement = invocation.TryGetReadOnlyArrayElement(
                            arguments[1]!,
                            0,
                            out object? element
                        );

                        return
                            names.SequenceEqual([ "value" ]) &&
                            hasProperty &&
                            count == 1 &&
                            hasElement &&
                            invocation.StructuralEquals(propertyValue, element);
                    }
                ),
            ]
        );

        Assert.That(compiled(context), Is.True);
        Assert.That(capturedContext, Is.Not.Null);
        Assert.Throws<InvalidOperationException>(
            () => capturedContext!.StructuralEquals(1L, 1L)
        );
    }

    [Test]
    public void ProviderContextCreatesAndMutatesTypedArrays()
    {
        ArrayTypeSymbol arrayType = TypeSymbols.Array(TypeSymbols.Int);
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction(
                "function.create",
                "create",
                [ ],
                arrayType
            )
            .Build(LanguageVersion.Version1_2);
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            """
            var values: int[] = create();
            values[0] = 9;
            return values[1];
            """,
            environment,
            TypeSymbols.Int
        );
        bool providerChecks = false;
        DotNetRuntimeContext context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.create",
                    (invocation, _) =>
                    {
                        object array = invocation.CreateArray(
                            arrayType,
                            [ 1L, 2L ]
                        );
                        object otherArray = invocation.CreateArray(
                            arrayType,
                            [ 1L, 2L ]
                        );
                        object readOnlyArray = invocation.CreateArray(
                            TypeSymbols.ReadOnlyArray(TypeSymbols.Int),
                            [ 1L ]
                        );
                        providerChecks =
                            invocation.IsArrayValue(array) &&
                            !invocation.IsObjectValue(array) &&
                            invocation.GetReadOnlyArrayCount(array) == 2 &&
                            invocation.TrySetArrayElement(array, 1, 3L) &&
                            !invocation.TrySetArrayElement(readOnlyArray, 0, 2L) &&
                            invocation.IdentityEquals(array, array) &&
                            !invocation.IdentityEquals(array, otherArray);
                        return array;
                    }
                ),
            ]
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(compiled(context), Is.EqualTo(3L));
            Assert.That(providerChecks, Is.True);
        }
    }

    [Test]
    public void ProviderContextCreatesAndMutatesStructuredObjects()
    {
        ObjectTypeSymbol objectType = ObjectTypeSymbol.CreateAnonymous(
            true,
            [
                new ObjectPropertySymbol("value", TypeSymbols.Int),
                new ObjectPropertySymbol(
                    "optional",
                    TypeSymbols.Int,
                    isOptional: true
                ),
            ]
        );
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction(
                "function.create",
                "create",
                [ ],
                TypeSymbols.Bool
            )
            .Build(LanguageVersion.Version1_2);
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "create()",
            environment,
            TypeSymbols.Bool
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.create",
                    (invocation, _) =>
                    {
                        object value = invocation.CreateObject(
                            objectType,
                            [
                                KeyValuePair.Create<string, object?>("value", 1L),
                                KeyValuePair.Create<string, object?>("optional", 2L),
                            ]
                        );

                        return
                            invocation.IsObjectValue(value) &&
                            !invocation.IsArrayValue(value) &&
                            invocation.TryGetObjectPropertyReadOnly(
                                value,
                                "value",
                                out bool isReadOnly
                            ) &&
                            !isReadOnly &&
                            invocation.TrySetObjectProperty(value, "value", 7L) &&
                            invocation.TryRemoveObjectProperty(value, "optional") &&
                            !invocation.TryRemoveObjectProperty(value, "value") &&
                            invocation.TryGetObjectProperty(
                                value,
                                "value",
                                out object? propertyValue
                            ) &&
                            Equals(propertyValue, 7L) &&
                            invocation.GetObjectPropertyNames(value)
                                .SequenceEqual([ "value" ]);
                    }
                ),
            ]
        );

        Assert.That(compiled(context), Is.True);
    }

    [Test]
    public void ProviderContextCreatesErrorValues()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction(
                "function.create",
                "create",
                [ ],
                TypeSymbols.ErrorValue
            )
            .Build(LanguageVersion.Version1_2);
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "create().code == \"custom\"",
            environment,
            TypeSymbols.Bool
        );
        RuntimeError error = new (
            "custom",
            "Failure.",
            RuntimeErrorCategory.Application,
            true,
            default,
            [ ],
            null,
            RuntimeErrorData.Absent
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.create",
                    (invocation, _) => invocation.CreateErrorValue(error)
                ),
            ]
        );

        Assert.That(compiled(context), Is.True);
    }

    [Test]
    public void ProviderObjectEnumerationObservesExecutionControls()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.item", "item", TypeSymbols.Object)
            .AddFunction(
                "function.inspect",
                "inspect",
                [ new ParameterSymbol("item", TypeSymbols.Object) ],
                TypeSymbols.Int
            )
            .Build();
        MutableObjectValue item = new (
            [ new KeyValuePair<string, object?>("value", 7L) ]
        );
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "inspect(item)",
            environment,
            TypeSymbols.Int
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.item", item) ],
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.inspect",
                    static (invocation, arguments) =>
                        invocation.GetObjectPropertyNames(arguments[0]!).Count()
                ),
            ],
            executionBudget: 2
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        Assert.That(
            exception.Error.Category,
            Is.EqualTo(RuntimeErrorCategory.Resource)
        );
    }

    [Test]
    public void ProviderObjectPropertyEnumeratorCannotOutliveInvocation()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.item", "item", TypeSymbols.Object)
            .AddFunction(
                "function.inspect",
                "inspect",
                [ new ParameterSymbol("item", TypeSymbols.Object) ],
                TypeSymbols.Int
            )
            .Build();
        MutableObjectValue item = new (
            [ new KeyValuePair<string, object?>("value", 7L) ]
        );
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "inspect(item)",
            environment,
            TypeSymbols.Int
        );
        IEnumerable<string>? names = null;
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.item", item) ],
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.inspect",
                    (invocation, arguments) =>
                    {
                        names = invocation.GetObjectPropertyNames(arguments[0]!);
                        return 1L;
                    }
                ),
            ]
        );

        Assert.That(compiled(context), Is.EqualTo(1L));
        Assert.That(names, Is.Not.Null);
        Assert.Throws<InvalidOperationException>(() => _ = names!.ToArray());
    }

    [Test]
    public void ProviderContextObservesExecutionCancellation()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction("function.wait", "wait", [ ], TypeSymbols.Int)
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "wait()",
            environment,
            TypeSymbols.Int
        );
        using CancellationTokenSource cancellation = new ();
        cancellation.Cancel();
        DotNetRuntimeContext context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.wait",
                    static (invocation, _) =>
                    {
                        invocation.ThrowIfCancellationRequested();
                        return 1L;
                    }
                ),
            ],
            cancellationToken: cancellation.Token
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                exception.Error.Category,
                Is.EqualTo(RuntimeErrorCategory.Cancellation)
            );
            Assert.That(exception.Error.IsCatchable, Is.False);
        }
    }

    [Test]
    public void UnexpectedProviderFailureIsNotCatchable()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction("function.fail", "fail", [ ], TypeSymbols.Int)
            .Build();
        DotNetRuntimeContext context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.fail",
                    static (_, _) => throw new InvalidOperationException("Failure.")
                ),
            ]
        );

        DotNetExportResult export = ExportResult(
            LowerExpression("fail()", environment, TypeSymbols.Int),
            environment
        );
        ExecutionResult result =
            export.ExecutionDelegate?.Invoke(context) ??
            throw new AssertionException("Expected a result-returning delegate.");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                result.Error!.Category,
                Is.EqualTo(RuntimeErrorCategory.Provider)
            );
            Assert.That(result.Error.IsCatchable, Is.False);
            Assert.That(result.HostException, Is.TypeOf<InvalidOperationException>());
        }
    }

    [Test]
    public void ProviderCannotBypassProviderFailureClassification()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction("function.fail", "fail", [ ], TypeSymbols.Int)
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "fail()",
            environment,
            TypeSymbols.Int
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.fail",
                    static (_, _) => throw new MuLangRuntimeException(
                        new RuntimeError(
                            "custom",
                            "Failure.",
                            RuntimeErrorCategory.Application,
                            true,
                            default,
                            [ ],
                            null,
                            RuntimeErrorData.Absent
                        )
                    )
                ),
            ]
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                exception.Error.Category,
                Is.EqualTo(RuntimeErrorCategory.Provider)
            );
            Assert.That(exception.Error.IsCatchable, Is.False);
            Assert.That(exception.InnerException, Is.TypeOf<MuLangRuntimeException>());
        }
    }

    [Test]
    public void ElementReadsDetectShapeChangesThroughMutableAliases()
    {
        const string source = """
                              var view = values as int[]$;
                              mutate();
                              return view[0];
                              """;
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal(
                "global.values",
                "values",
                TypeSymbols.Array(TypeSymbols.Unknown)
            )
            .AddFunction("function.mutate", "mutate", [ ], TypeSymbols.Void)
            .Build(LanguageVersion.Version1_1);
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.Int
        );
        MutableArrayValue values = new ([ 1L ]);
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.values", values) ],
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.mutate",
                    (_, _) =>
                    {
                        Assert.That(values.TrySetElement(0, "invalid"), Is.True);
                        return null;
                    }
                ),
            ]
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        Assert.That(exception.Code, Is.EqualTo(DotNetRuntimeErrorCodes.InvalidRuntimeValue));
    }

    [Test]
    public void ExecutesDynamicObjectMutationRemovalAndHas()
    {
        const string source = """
                              var item = @{ value = 1 };
                              item.extra = 2;
                              item.extra~;
                              return item has "extra";
                              """;
        EnvironmentSchema environment = CreateEmptyEnvironment(
            LanguageVersion.Version1_2
        );
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.Bool
        );

        Assert.That(compiled(CreateContext(environment)), Is.False);
    }

    [Test]
    public void DynamicPropertyCanBePresentWithNullValue()
    {
        const string source = """
                              var item = @{ };
                              item.value = null;
                              return item has "value";
                              """;
        EnvironmentSchema environment = CreateEmptyEnvironment();
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.Bool
        );

        Assert.That(compiled(CreateContext(environment)), Is.True);
    }

    [Test]
    public void ExecutesDynamicPropertyTestWithPropertyExistenceOnly()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.item", "item", TypeSymbols.Object)
            .AddGlobal("global.key", "key", TypeSymbols.String)
            .Build();
        LanguageProfile profile = new LanguageProfileBuilder()
            .WithOpenObjects(OpenObjectsFeature.PropertyExistenceOnly)
            .Build();
        CompilationResult result = MuLangCompiler.Compile(
            "item has key",
            environment,
            CompilationMode.Expression,
            new MuLangCompilationOptions
            {
                ExpectedResultType = TypeSymbols.Bool,
                Profile = profile,
            }
        );
        DotNetExportResult export = DotNetExporter.Export(
            result.Program ?? throw new AssertionException("Expected compilation to produce an IR program."),
            environment,
            CompilationMode.Expression,
            profile.Fingerprint
        );
        Func<DotNetRuntimeContext, object?> compiled = export.Delegate ??
            throw new AssertionException("Expected a compiled delegate.");
        DotNetRuntimeContext context = CreateContext(
            environment,
            [
                new KeyValuePair<string, object?>(
                    "global.item",
                    new MutableObjectValue(
                        [ new KeyValuePair<string, object?>("value", 1L) ]
                    )
                ),
                new KeyValuePair<string, object?>("global.key", "value"),
            ]
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Diagnostics, Is.Empty);
            Assert.That(export.Diagnostics, Is.Empty);
            Assert.That(compiled(context), Is.True);
        }
    }

    [Test]
    public void ExecutesRemovalOfInferredOptionalProperty()
    {
        const string source = """
                              var item = { value? = 1 };
                              item.value~;
                              return item has "value";
                              """;
        EnvironmentSchema environment = CreateEmptyEnvironment(
            LanguageVersion.Version1_2
        );
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.Bool
        );

        Assert.That(compiled(CreateContext(environment)), Is.False);
    }

    [Test]
    public void ExecutesReadCompatibleExplicitReadOnlyPropertyType()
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
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            """
            var item: Item = { value$: int = 1 };
            return item.value;
            """,
            environment,
            TypeSymbols.Number
        );

        Assert.That(compiled(CreateContext(environment)), Is.EqualTo(1L));
    }

    [TestCase(
        """
        var item = { value$ = 1 };
        var alias: object = item;
        alias.value = 2;
        return 0;
        """
    )]
    [TestCase(
        """
        var item = { value$?: int };
        var alias: object = item;
        alias.value = 2;
        return 0;
        """
    )]
    [TestCase(
        """
        var item = { value$?: int = 1 };
        var alias: object = item;
        alias.value~;
        return 0;
        """
    )]
    public void EnforcesReadOnlyLiteralPropertiesThroughObjectAliases(
        string source
    )
    {
        EnvironmentSchema environment = CreateEmptyEnvironment(
            LanguageVersion.Version1_2
        );
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.Int
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(CreateContext(environment))
        );

        Assert.That(
            exception.Code,
            Is.AnyOf(
                DotNetRuntimeErrorCodes.MutationRejected,
                DotNetRuntimeErrorCodes.RemovalRejected
            )
        );
    }

    [Test]
    public void DistinguishesStructuralEqualityAndIdentity()
    {
        EnvironmentSchema environment = CreateEmptyEnvironment(
            LanguageVersion.Version1_2
        );
        Func<DotNetRuntimeContext, object?> structural = CompileExpression(
            "{ value = 1 } == { value = 1 }",
            environment
        );
        Func<DotNetRuntimeContext, object?> identity = CompileExpression(
            "{ value = 1 } === { value = 1 }",
            environment
        );
        DotNetRuntimeContext structuralContext = CreateContext(environment);
        DotNetRuntimeContext identityContext = CreateContext(environment);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(structural(structuralContext), Is.True);
            Assert.That(identity(identityContext), Is.False);
        }
    }

    [Test]
    public void ExecutesOptionalAccessOnNull()
    {
        ObjectTypeSymbol itemType = new (
            "type.item",
            "Item",
            false,
            [ new ObjectPropertySymbol("value", TypeSymbols.Int) ]
        );
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddType(itemType)
            .AddGlobal(
                "global.item",
                "item",
                TypeSymbols.Nullable(itemType)
            )
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "item?.value",
            environment,
            TypeSymbols.Nullable(TypeSymbols.Int)
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.item", null) ]
        );

        Assert.That(compiled(context), Is.Null);
    }

    [Test]
    public void OptionalElementAccessSkipsIndexEvaluationForNullTarget()
    {
        int invocationCount = 0;
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal(
                "global.values",
                "values",
                TypeSymbols.Nullable(TypeSymbols.Array(TypeSymbols.Int))
            )
            .AddFunction("function.index", "index", [ ], TypeSymbols.Int)
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "values?.[index()]",
            environment,
            TypeSymbols.Nullable(TypeSymbols.Int)
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.values", null) ],
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.index",
                    (_, _) =>
                    {
                        invocationCount++;
                        return 0L;
                    }
                ),
            ]
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(compiled(context), Is.Null);
            Assert.That(invocationCount, Is.Zero);
        }
    }

    [TestCase("read() == null", null, true)]
    [TestCase("null != read()", "value", true)]
    [TestCase("null === read()", "value", false)]
    [TestCase("read() !== null", null, false)]
    public void NullComparisonEvaluatesProviderOnce(string source, string? value, bool expected)
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction("function.read", "read", [ ], TypeSymbols.Nullable(TypeSymbols.String))
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(source, environment, TypeSymbols.Bool);
        int calls = 0;
        DotNetRuntimeContext context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.read",
                    (_, _) =>
                    {
                        calls++;
                        return value;
                    }
                ),
            ]
        );

        Assert.That(compiled(context), Is.EqualTo(expected));
        Assert.That(calls, Is.EqualTo(1));
    }

    [Test]
    public void OptionalAccessReturnsNullForMissingPropertiesAndKeys()
    {
        const string source = """
                              type Item { value: int, label?: string }
                              var item: Item = { value = 1, label?: string };
                              var bag = @{ name? = "x" };
                              var key = "missing";
                              var label = item?.label;
                              var missing = bag?.[key];
                              var name = bag?.["name"];
                              return label == null && missing == null && name != null;
                              """;
        EnvironmentSchema environment = CreateEmptyEnvironment(LanguageVersion.Version1_3);
        IrProgram program = LowerProgram(source, environment, TypeSymbols.Bool);
        Func<DotNetRuntimeContext, object?> compiled = Export(program, environment);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(compiled(CreateContext(environment)), Is.True);
            Assert.That(
                program.Blocks.SelectMany(static block => block.Instructions).OfType<IrInstruction.HasItem>(),
                Has.Exactly(3).Items
            );
        }
    }

    [Test]
    public void ChainedOptionalAccessExpandsEachStep()
    {
        const string source = """
                              type Node { next?: Node, label?: string }
                              var leaf: Node = { next?: Node, label? = "leaf" };
                              var root: Node = { next? = leaf, label?: string };
                              var single: Node = { next?: Node, label?: string };
                              return root?.next?.label is string && !(single?.next?.label is string);
                              """;
        EnvironmentSchema environment = CreateEmptyEnvironment(LanguageVersion.Version1_3);
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(source, environment, TypeSymbols.Bool);

        Assert.That(compiled(CreateContext(environment)), Is.True);
    }

    [Test]
    public void ExecutesStringLengthAsUnicodeScalarCount()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.text", "text", TypeSymbols.Nullable(TypeSymbols.String))
            .Build(LanguageVersion.Version1_3);
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "\"A😀e\u0301\".length * 10 + (text?.length ?? 0)",
            environment,
            TypeSymbols.Int
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                compiled(CreateContext(environment, [ new KeyValuePair<string, object?>("global.text", null) ])),
                Is.EqualTo(40L)
            );
            Assert.That(
                compiled(CreateContext(environment, [ new KeyValuePair<string, object?>("global.text", "ab") ])),
                Is.EqualTo(42L)
            );
        }
    }

    [Test]
    public void StringLengthConsumesExecutionBudgetProportionally()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.text", "text", TypeSymbols.String)
            .Build(LanguageVersion.Version1_3);
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "text.length",
            environment,
            TypeSymbols.Int
        );
        IEnumerable<KeyValuePair<string, object?>> globals =
        [
            new ("global.text", new string('a', 100_000)),
        ];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                compiled(CreateContext(environment, globals, executionBudget: 1_000)),
                Is.EqualTo(100_000L)
            );
            Assert.That(
                () => compiled(CreateContext(environment, globals, executionBudget: 50)),
                Throws.TypeOf<MuLangRuntimeException>()
                    .With.Property(nameof(MuLangRuntimeException.Error))
                    .With.Property(nameof(RuntimeError.Code))
                    .EqualTo(DotNetRuntimeErrorCodes.BudgetExceeded)
            );
        }
    }

    [Test]
    public void UnaryPlusLowersWithoutInstruction()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.value", "value", TypeSymbols.Int)
            .Build();
        IrProgram program = LowerExpression("+value", environment, TypeSymbols.Int);

        Assert.That(
            program.Blocks.SelectMany(static block => block.Instructions).OfType<IrInstruction.Unary>(),
            Is.Empty
        );
    }

    [Test]
    public void WrapsMinimumIntegerRemainderOverflow()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.left", "left", TypeSymbols.Int)
            .AddGlobal("global.right", "right", TypeSymbols.Int)
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "left % right",
            environment
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [
                new KeyValuePair<string, object?>("global.left", long.MinValue),
                new KeyValuePair<string, object?>("global.right", -1L),
            ]
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        Assert.That(exception.Code, Is.EqualTo("MUL6003"));
    }

    [Test]
    public void StructuralEqualityPromotesIntToFloat()
    {
        EnvironmentSchema environment = CreateEmptyEnvironment();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "9007199254740993 == 9007199254740992.0",
            environment
        );

        Assert.That(compiled(CreateContext(environment)), Is.True);
    }

    [Test]
    public void IdentityEqualityDistinguishesIntAndFloat()
    {
        EnvironmentSchema environment = CreateEmptyEnvironment();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "1 === 1.0",
            environment
        );

        Assert.That(compiled(CreateContext(environment)), Is.False);
    }

    [Test]
    public void GenericNumberArithmeticPreservesRuntimeKinds()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.left", "left", TypeSymbols.Number)
            .AddGlobal("global.right", "right", TypeSymbols.Number)
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "left + right",
            environment,
            TypeSymbols.Number
        );
        DotNetRuntimeContext integerContext = CreateContext(
            environment,
            [
                new KeyValuePair<string, object?>("global.left", 1L),
                new KeyValuePair<string, object?>("global.right", 2L),
            ]
        );
        DotNetRuntimeContext mixedContext = CreateContext(
            environment,
            [
                new KeyValuePair<string, object?>("global.left", 1L),
                new KeyValuePair<string, object?>("global.right", 2.5),
            ]
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(compiled(integerContext), Is.EqualTo(3L));
            Assert.That(compiled(mixedContext), Is.EqualTo(3.5));
        }
    }

    [Test]
    public void CheckedNumberCastsRequireTheRuntimeNumericKind()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.value", "value", TypeSymbols.Number)
            .Build();
        Func<DotNetRuntimeContext, object?> toInt = CompileExpression(
            "value as int",
            environment,
            TypeSymbols.Int
        );
        Func<DotNetRuntimeContext, object?> toFloat = CompileExpression(
            "value as float",
            environment,
            TypeSymbols.Float
        );
        DotNetRuntimeContext integerContext = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", 2L) ]
        );
        DotNetRuntimeContext floatContext = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", 2.0) ]
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(toInt(integerContext), Is.EqualTo(2L));
            Assert.That(toFloat(floatContext), Is.EqualTo(2.0));
            Assert.That(
                RequireRuntimeException(
                    () => toFloat(
                        CreateContext(
                            environment,
                            [ new KeyValuePair<string, object?>("global.value", 2L) ]
                        )
                    )
                ).Code,
                Is.EqualTo(DotNetRuntimeErrorCodes.InvalidConversion)
            );
            Assert.That(
                RequireRuntimeException(
                    () => toInt(
                        CreateContext(
                            environment,
                            [ new KeyValuePair<string, object?>("global.value", 2.0) ]
                        )
                    )
                ).Code,
                Is.EqualTo(DotNetRuntimeErrorCodes.InvalidConversion)
            );
        }
    }

    [Test]
    public void TypeTestsUseRuntimeNumericRepresentation()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.value", "value", TypeSymbols.Number)
            .Build();
        Func<DotNetRuntimeContext, object?> intIsFloat = CompileExpression(
            "value is float",
            environment
        );
        Func<DotNetRuntimeContext, object?> floatIsInt = CompileExpression(
            "value is int",
            environment
        );
        Func<DotNetRuntimeContext, object?> intIsNumber = CompileExpression(
            "value is number",
            environment
        );
        DotNetRuntimeContext integerContext = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", 1L) ]
        );
        DotNetRuntimeContext floatContext = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", 1.0) ]
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(intIsFloat(integerContext), Is.False);
            Assert.That(floatIsInt(floatContext), Is.False);
            Assert.That(
                intIsNumber(
                    CreateContext(
                        environment,
                        [ new KeyValuePair<string, object?>("global.value", 1L) ]
                    )
                ),
                Is.True
            );
        }
    }

    [Test]
    public void CheckedCastsSucceedExactlyWhenTypeTestsDo()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.value", "value", TypeSymbols.Unknown)
            .Build();
        Func<DotNetRuntimeContext, object?> isInt = CompileExpression(
            "value is int",
            environment,
            TypeSymbols.Bool
        );
        Func<DotNetRuntimeContext, object?> asInt = CompileExpression(
            "value as int",
            environment,
            TypeSymbols.Int
        );
        Func<DotNetRuntimeContext, object?> isFloat = CompileExpression(
            "value is float",
            environment,
            TypeSymbols.Bool
        );
        Func<DotNetRuntimeContext, object?> asFloat = CompileExpression(
            "value as float",
            environment,
            TypeSymbols.Float
        );
        Func<DotNetRuntimeContext, object?> isString = CompileExpression(
            "value is string",
            environment,
            TypeSymbols.Bool
        );
        Func<DotNetRuntimeContext, object?> asString = CompileExpression(
            "value as string",
            environment,
            TypeSymbols.String
        );
        Func<DotNetRuntimeContext, object?> isObject = CompileExpression(
            "value is object",
            environment,
            TypeSymbols.Bool
        );
        Func<DotNetRuntimeContext, object?> asObject = CompileExpression(
            "value as object",
            environment,
            TypeSymbols.Object
        );

        DotNetRuntimeContext IntegerContext() => CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", 2L) ]
        );

        DotNetRuntimeContext FloatContext() => CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", 2.0) ]
        );

        DotNetRuntimeContext StringContext() => CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", "value") ]
        );

        MutableObjectValue objectValue = new (
            [ new KeyValuePair<string, object?>("value", 2L) ]
        );
        using (Assert.EnterMultipleScope())
        {
            Assert.That(isInt(IntegerContext()), Is.True);
            Assert.That(asInt(IntegerContext()), Is.EqualTo(2L));
            Assert.That(isFloat(IntegerContext()), Is.False);
            Assert.That(
                RequireRuntimeException(() => asFloat(IntegerContext())).Code,
                Is.EqualTo(DotNetRuntimeErrorCodes.InvalidConversion)
            );
            Assert.That(isFloat(FloatContext()), Is.True);
            Assert.That(asFloat(FloatContext()), Is.EqualTo(2.0));
            Assert.That(isInt(FloatContext()), Is.False);
            Assert.That(
                RequireRuntimeException(() => asInt(FloatContext())).Code,
                Is.EqualTo(DotNetRuntimeErrorCodes.InvalidConversion)
            );
            Assert.That(isString(StringContext()), Is.True);
            Assert.That(asString(StringContext()), Is.EqualTo("value"));
            Assert.That(isString(IntegerContext()), Is.False);
            Assert.That(
                RequireRuntimeException(() => asString(IntegerContext())).Code,
                Is.EqualTo(DotNetRuntimeErrorCodes.InvalidConversion)
            );
            Assert.That(
                isObject(
                    CreateContext(
                        environment,
                        [ new KeyValuePair<string, object?>("global.value", new MutableObjectValue([ ])) ]
                    )
                ),
                Is.True
            );
            Assert.That(
                asObject(
                    CreateContext(
                        environment,
                        [ new KeyValuePair<string, object?>("global.value", objectValue) ]
                    )
                ),
                Is.SameAs(objectValue)
            );
            Assert.That(isObject(StringContext()), Is.False);
            Assert.That(
                RequireRuntimeException(() => asObject(StringContext())).Code,
                Is.EqualTo(DotNetRuntimeErrorCodes.InvalidConversion)
            );
        }
    }

    [Test]
    public void RuntimeBoundariesDistinguishFloatFromNumber()
    {
        EnvironmentSchema floatEnvironment = new EnvironmentBuilder()
            .AddGlobal("global.value", "value", TypeSymbols.Float)
            .Build();
        EnvironmentSchema numberEnvironment = new EnvironmentBuilder()
            .AddGlobal("global.value", "value", TypeSymbols.Number)
            .Build();
        Func<DotNetRuntimeContext, object?> readFloat = CompileExpression(
            "value",
            floatEnvironment
        );
        Func<DotNetRuntimeContext, object?> readNumber = CompileExpression(
            "value",
            numberEnvironment
        );
        DotNetRuntimeContext invalidFloatContext = CreateContext(
            floatEnvironment,
            [ new KeyValuePair<string, object?>("global.value", 1L) ]
        );
        DotNetRuntimeContext integerNumberContext = CreateContext(
            numberEnvironment,
            [ new KeyValuePair<string, object?>("global.value", 1L) ]
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                RequireRuntimeException(() => readFloat(invalidFloatContext)).Code,
                Is.EqualTo("MUL6015")
            );
            Assert.That(readNumber(integerNumberContext), Is.EqualTo(1L));
        }
    }

    [Test]
    public void UnknownCastsUseRuntimeConformance()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.value", "value", TypeSymbols.Unknown)
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "value as int",
            environment,
            TypeSymbols.Int
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", 2.0) ]
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        Assert.That(exception.Code, Is.EqualTo(DotNetRuntimeErrorCodes.InvalidConversion));
    }

    [TestCase("==")]
    [TestCase("===")]
    public void NanIsNotEqualToItself(string equalityOperator)
    {
        string source = $"""
                         var value = 0.0 / 0.0;
                         return value {equalityOperator} value;
                         """;
        EnvironmentSchema environment = CreateEmptyEnvironment();
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            source,
            environment,
            TypeSymbols.Bool
        );

        Assert.That(compiled(CreateContext(environment)), Is.False);
    }

    [Test]
    public void FormatsNumberConcatenationAsNumberLiteral()
    {
        EnvironmentSchema environment = CreateEmptyEnvironment();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "\"\" + 1.0",
            environment
        );

        Assert.That(compiled(CreateContext(environment)), Is.EqualTo("1.0"));
    }

    [TestCase(double.PositiveInfinity, "infty")]
    [TestCase(double.NegativeInfinity, "-infty")]
    [TestCase(double.NaN, "nan")]
    public void FormatsNonFiniteNumberConcatenation(
        double value,
        string expected
    )
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.value", "value", TypeSymbols.Float)
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "\"\" + value",
            environment
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", value) ]
        );

        Assert.That(compiled(context), Is.EqualTo(expected));
    }

    [TestCase("infty", double.PositiveInfinity)]
    [TestCase("-infty", double.NegativeInfinity)]
    public void ExecutesInfinityLiterals(string source, double expected)
    {
        EnvironmentSchema environment = CreateEmptyEnvironment(
            LanguageVersion.Version1_1
        );
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            source,
            environment
        );

        Assert.That(compiled(CreateContext(environment)), Is.EqualTo(expected));
    }

    [Test]
    public void ExecutesNanLiteral()
    {
        EnvironmentSchema environment = CreateEmptyEnvironment(
            LanguageVersion.Version1_1
        );
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "nan",
            environment
        );
        object? result = compiled(CreateContext(environment));

        Assert.That(result, Is.TypeOf<double>());
        Assert.That(double.IsNaN((double)result!), Is.True);
    }

    [Test]
    public void RejectsClrArraysWithoutAnAdapter()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal(
                "global.values",
                "values",
                TypeSymbols.Array(TypeSymbols.Int)
            )
            .Build();
        long[] values = [ 42L ];
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "values[0]",
            environment
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.values", values) ]
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        Assert.That(exception.Code, Is.EqualTo("MUL6015"));
    }

    [Test]
    public void AcceptsArrayAdapters()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal(
                "global.values",
                "values",
                TypeSymbols.Array(TypeSymbols.Int)
            )
            .Build();
        MutableArrayValue values = new ([ 42L ]);
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            "values[0] = 7; return values[0];",
            environment,
            TypeSymbols.Int
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.values", values) ]
        );

        Assert.That(compiled(context), Is.EqualTo(7L));
    }

    [Test]
    public void RejectsClrDictionariesWithoutAnAdapter()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.item", "item", TypeSymbols.Object)
            .Build();
        object item = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["value"] = 1L,
        };
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "item",
            environment
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.item", item) ]
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        Assert.That(exception.Code, Is.EqualTo("MUL6015"));
    }

    [Test]
    public void EnforcesExecutionBudget()
    {
        EnvironmentSchema environment = CreateEmptyEnvironment();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "1",
            environment
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            executionBudget: 0
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        Assert.That(exception.Code, Is.EqualTo("MUL6011"));
    }

    [Test]
    public void StaticallyGuaranteedCastDoesNotConsumeAdditionalBudget()
    {
        EnvironmentSchema environment = CreateEmptyEnvironment();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "1 as int",
            environment,
            TypeSymbols.Int
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            executionBudget: 2
        );

        Assert.That(compiled(context), Is.EqualTo(1L));
    }

    [Test]
    public void EnforcesCancellation()
    {
        EnvironmentSchema environment = CreateEmptyEnvironment();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "1",
            environment
        );
        using CancellationTokenSource cts = new ();
        cts.Cancel();
        DotNetRuntimeContext context = CreateContext(
            environment,
            cancellationToken: cts.Token
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        Assert.That(exception.Code, Is.EqualTo("MUL6016"));
    }

    [Test]
    public void RejectsIncompatibleRuntimeEnvironment()
    {
        EnvironmentSchema compiledEnvironment = CreateEmptyEnvironment();
        EnvironmentSchema runtimeEnvironment = new EnvironmentBuilder()
            .AddGlobal("global.value", "value", TypeSymbols.Int)
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "1",
            compiledEnvironment
        );
        DotNetRuntimeContext context = CreateContext(runtimeEnvironment);

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        Assert.That(exception.Code, Is.EqualTo("MUL6010"));
    }

    [Test]
    public void RejectsInvalidGlobalRuntimeValues()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.value", "value", TypeSymbols.Int)
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "value",
            environment
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", 1) ]
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        Assert.That(exception.Code, Is.EqualTo("MUL6015"));
    }

    [Test]
    public void RejectsInvalidProviderReturnValues()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction("function.value", "value", [ ], TypeSymbols.Int)
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "value()",
            environment
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.value",
                    static (_, _) => "invalid"
                ),
            ]
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        Assert.That(exception.Code, Is.EqualTo("MUL6015"));
    }

    [Test]
    public void DeeplyValidatesGlobalValuesAtTheBoundary()
    {
        ObjectTypeSymbol containerType = new (
            "type.container",
            "Container",
            false,
            [
                new ObjectPropertySymbol(
                    "values",
                    TypeSymbols.Array(TypeSymbols.Int)
                ),
            ]
        );
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddType(containerType)
            .AddGlobal("global.container", "container", containerType)
            .Build();
        MutableObjectValue container = new (
            [
                new KeyValuePair<string, object?>(
                    "values",
                    new MutableArrayValue([ "invalid" ])
                ),
            ]
        );
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "container",
            environment
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.container", container) ]
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        Assert.That(exception.Code, Is.EqualTo("MUL6015"));
    }

    [Test]
    public void AllowsNullGenericObjectProperties()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.item", "item", TypeSymbols.Object)
            .Build();
        MutableObjectValue item = new (
            [ new KeyValuePair<string, object?>("value", null) ]
        );
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "item has \"value\"",
            environment
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.item", item) ]
        );

        Assert.That(compiled(context), Is.True);
    }

    [Test]
    public void EnforcesConfigurableTraversalDepth()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal(
                "global.values",
                "values",
                TypeSymbols.Array(TypeSymbols.Array(TypeSymbols.Int))
            )
            .Build();
        MutableArrayValue values = new (
            [ new MutableArrayValue([ 1L ]) ]
        );
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "values",
            environment
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.values", values) ],
            maximumTraversalDepth: 0
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        Assert.That(exception.Code, Is.EqualTo("MUL6015"));
    }

    [Test]
    public void CyclicObjectConformanceTracksRuntimeIdentity()
    {
        ObjectTypeSymbol itemType = new (
            "type.item",
            "Item",
            false,
            [
                new ObjectPropertySymbol("self", TypeSymbols.Object),
                new ObjectPropertySymbol("label", TypeSymbols.String),
            ]
        );
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddType(itemType)
            .AddGlobal("global.value", "value", TypeSymbols.Unknown)
            .Build();
        Func<DotNetRuntimeContext, object?> typeTest = CompileExpression(
            "value is Item",
            environment,
            TypeSymbols.Bool
        );
        Func<DotNetRuntimeContext, object?> cast = CompileExpression(
            "value as Item",
            environment,
            itemType
        );
        MutableObjectValue value = new (
            [ new KeyValuePair<string, object?>("label", "value") ]
        );
        value.Set("self", value);
        DotNetRuntimeContext typeTestContext = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", value) ],
            maximumTraversalDepth: 2
        );
        DotNetRuntimeContext castContext = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.value", value) ],
            maximumTraversalDepth: 2
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(typeTest(typeTestContext), Is.True);
            Assert.That(cast(castContext), Is.SameAs(value));
        }
    }

    [Test]
    public void PreservesProviderCancellation()
    {
        using CancellationTokenSource cts = new ();
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddFunction("function.cancel", "cancel", [ ], TypeSymbols.Void)
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            "cancel();",
            environment,
            TypeSymbols.Void
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            functions:
            [
                new KeyValuePair<string, DotNetProviderFunction>(
                    "function.cancel",
                    (_, _) =>
                    {
                        // ReSharper disable once AccessToDisposedClosure
                        cts.Cancel();
                        return null;
                    }
                ),
            ],
            cancellationToken: cts.Token
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        Assert.That(exception.Code, Is.EqualTo("MUL6016"));
    }

    [Test]
    public void AcceptsAbsentOptionalPropertiesOnClosedProviderObjects()
    {
        ObjectTypeSymbol itemType = new (
            "type.item",
            "Item",
            false,
            [
                new ObjectPropertySymbol("id", TypeSymbols.Int),
                new ObjectPropertySymbol("label", TypeSymbols.String, true),
            ]
        );
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddType(itemType)
            .AddGlobal("global.item", "item", itemType)
            .Build();
        MutableObjectValue item = new (
            [ new KeyValuePair<string, object?>("id", 42L) ]
        );
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "item.id",
            environment
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [ new KeyValuePair<string, object?>("global.item", item) ]
        );

        Assert.That(compiled(context), Is.EqualTo(42L));
    }

    [Test]
    public void SurfacesRejectedProviderMutations()
    {
        ObjectTypeSymbol itemType = new (
            "type.item",
            "Item",
            false,
            [ new ObjectPropertySymbol("value", TypeSymbols.Int) ]
        );
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddType(itemType)
            .AddGlobal("global.item", "item", itemType)
            .Build();
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            "item.value = 2;",
            environment,
            TypeSymbols.Void
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [
                new KeyValuePair<string, object?>(
                    "global.item",
                    new ReadOnlyObjectValue("value", 1L)
                ),
            ]
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        Assert.That(exception.Code, Is.EqualTo("MUL6008"));
    }

    [Test]
    public void StructuralEqualityHandlesCyclicObjects()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.left", "left", TypeSymbols.Object)
            .AddGlobal("global.right", "right", TypeSymbols.Object)
            .Build();
        MutableObjectValue left = new ([ ]);
        MutableObjectValue right = new ([ ]);
        left.Set("self", left);
        right.Set("self", right);
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "left == right",
            environment
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [
                new KeyValuePair<string, object?>("global.left", left),
                new KeyValuePair<string, object?>("global.right", right),
            ]
        );

        Assert.That(compiled(context), Is.True);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void StructuralEqualityRejectsUnreadableArrayElements(bool unreadableLeft)
    {
        DotNetRuntimeContext context = CreateContext(CreateEmptyEnvironment());
        IDotNetReadOnlyArrayValue readable = new ReadOnlyArrayValue([ null ]);
        IDotNetReadOnlyArrayValue unreadable = new UnreadableArrayValue();
        MuLangRuntimeException exception = RequireRuntimeException(
            () => DotNetRuntimeOperations.StructuralEquals(
                context,
                unreadableLeft ? unreadable : readable,
                unreadableLeft ? readable : unreadable,
                default
            )
        );

        Assert.That(exception.Code, Is.EqualTo(DotNetRuntimeErrorCodes.InvalidRuntimeValue));
    }

    [Test]
    public void StructuralEqualityAcceptsPresentNullArrayElements()
    {
        DotNetRuntimeContext context = CreateContext(CreateEmptyEnvironment());
        ReadOnlyArrayValue left = new ([ null ]);
        ReadOnlyArrayValue right = new ([ null ]);

        Assert.That(DotNetRuntimeOperations.StructuralEquals(context, left, right, default), Is.True);
    }

    [Test]
    public void ChargesDeepStructuralEqualityToTheBudget()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.left", "left", TypeSymbols.Object)
            .AddGlobal("global.right", "right", TypeSymbols.Object)
            .Build();
        object left = CreateNestedObject(20);
        object right = CreateNestedObject(20);
        Func<DotNetRuntimeContext, object?> compiled = CompileExpression(
            "left == right",
            environment
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            [
                new KeyValuePair<string, object?>("global.left", left),
                new KeyValuePair<string, object?>("global.right", right),
            ],
            executionBudget: 10
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        Assert.That(exception.Code, Is.EqualTo("MUL6011"));
    }

    [Test]
    public void BudgetTerminatesInfinitePrograms()
    {
        EnvironmentSchema environment = CreateEmptyEnvironment();
        Func<DotNetRuntimeContext, object?> compiled = CompileProgram(
            "while (true) { }",
            environment,
            TypeSymbols.Void
        );
        DotNetRuntimeContext context = CreateContext(
            environment,
            executionBudget: 10
        );

        MuLangRuntimeException exception = RequireRuntimeException(
            () => compiled(context)
        );

        Assert.That(exception.Code, Is.EqualTo("MUL6011"));
    }

    [Test]
    public void LowersShortCircuitToExplicitControlFlow()
    {
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddGlobal("global.flag", "flag", TypeSymbols.Bool)
            .AddFunction("function.touch", "touch", [ ], TypeSymbols.Bool)
            .Build();
        IrProgram program = LowerExpression("flag || touch()", environment);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(program.Blocks, Has.Count.GreaterThanOrEqualTo(4));
            Assert.That(
                program.Blocks.Select(static block => block.Terminator),
                Has.Some.TypeOf<IrTerminator.Branch>()
            );
            Assert.That(IrValidator.Validate(program, environment), Is.Empty);
        }
    }

    [Test]
    public void PreservesAssignmentEvaluationOrderInIr()
    {
        ObjectTypeSymbol itemType = new (
            "type.item",
            "Item",
            false,
            [ new ObjectPropertySymbol("value", TypeSymbols.Int) ]
        );
        EnvironmentSchema environment = new EnvironmentBuilder()
            .AddType(itemType)
            .AddFunction("function.target", "target", [ ], itemType)
            .AddFunction("function.value", "value", [ ], TypeSymbols.Int)
            .Build();
        IrProgram program = LowerProgram(
            "target().value = value();",
            environment,
            TypeSymbols.Void
        );
        IEnumerable<string> callIds =
        [
            .. program.Blocks
                .SelectMany(static block => block.Instructions)
                .OfType<IrInstruction.ProviderCall>()
                .Select(static call => call.FunctionId),
        ];

        Assert.That(
            callIds,
            Is.EqualTo([ "function.target", "function.value" ])
        );
    }

    [Test]
    public void ValidatorRejectsUseBeforeDefinition()
    {
        EnvironmentSchema environment = CreateEmptyEnvironment();
        IrProgram program = new (
            environment.Fingerprint,
            CompilationMode.Expression,
            LanguageProfiles.Version1.Fingerprint,
            new IrFunction(
                "$entry",
                TypeSymbols.Int,
                0,
                [
                    new IrSlot(
                        0,
                        IrSlotKind.Temporary,
                        TypeSymbols.Int,
                        IrSlotMutability.Mutable,
                        0
                    ),
                    new IrSlot(
                        1,
                        IrSlotKind.Temporary,
                        TypeSymbols.Int,
                        IrSlotMutability.Mutable,
                        0
                    ),
                ],
                [
                    new IrBasicBlock(
                        0,
                        [ new IrInstruction.Copy(default, 1, 0) ],
                        new IrTerminator.Return(default, 1),
                        0
                    ),
                ],
                [ new IrLifetimeRegion(0, null, 0) ],
                [ ]
            ),
            [ ]
        );

        DiagnosticCollection diagnostics = IrValidator.Validate(program, environment);

        Assert.That(
            diagnostics.Select(static diagnostic => diagnostic.Code),
            Does.Contain(IrDiagnosticCodes.UseBeforeDefinition)
        );
    }

    [Test]
    public void ValidatorReportsMissingBlockTargetsWithoutThrowing()
    {
        EnvironmentSchema environment = CreateEmptyEnvironment();
        IrProgram program = new (
            environment.Fingerprint,
            CompilationMode.Program,
            LanguageProfiles.Version1.Fingerprint,
            new IrFunction(
                "$entry",
                TypeSymbols.Void,
                0,
                [ ],
                [
                    new IrBasicBlock(
                        0,
                        [ ],
                        new IrTerminator.Jump(default, 1),
                        0
                    ),
                ],
                [ new IrLifetimeRegion(0, null, 0) ],
                [ ]
            ),
            [ ]
        );

        DiagnosticCollection diagnostics = IrValidator.Validate(program, environment);
        Assert.That(
            diagnostics.Select(static diagnostic => diagnostic.Code),
            Does.Contain(IrDiagnosticCodes.InvalidStructure)
        );
    }

    [Test]
    public void ValidatorRejectsDuplicateObjectProperties()
    {
        EnvironmentSchema environment = CreateEmptyEnvironment();
        ObjectTypeSymbol objectType = ObjectTypeSymbol.CreateAnonymous(
            false,
            [ new ObjectPropertySymbol("value", TypeSymbols.Int) ]
        );
        IrProgram program = new (
            environment.Fingerprint,
            CompilationMode.Expression,
            LanguageProfiles.Version1.Fingerprint,
            new IrFunction(
                "$entry",
                objectType,
                0,
                [
                    new IrSlot(
                        0,
                        IrSlotKind.Temporary,
                        TypeSymbols.Int,
                        IrSlotMutability.Mutable,
                        0
                    ),
                    new IrSlot(
                        1,
                        IrSlotKind.Temporary,
                        objectType,
                        IrSlotMutability.Mutable,
                        0
                    ),
                ],
                [
                    new IrBasicBlock(
                        0,
                        [
                            new IrInstruction.Constant(
                                default,
                                0,
                                TypeSymbols.Int,
                                1L
                            ),
                            new IrInstruction.CreateObject(
                                default,
                                1,
                                objectType,
                                [
                                    new IrInstruction.ObjectPropertyValue("value", 0),
                                    new IrInstruction.ObjectPropertyValue("value", 0),
                                ]
                            ),
                        ],
                        new IrTerminator.Return(default, 1),
                        0
                    ),
                ],
                [ new IrLifetimeRegion(0, null, 0) ],
                [ ]
            ),
            [ ]
        );

        DiagnosticCollection diagnostics = IrValidator.Validate(program, environment);

        Assert.That(
            diagnostics.Select(static diagnostic => diagnostic.Code),
            Does.Contain(IrDiagnosticCodes.InvalidStructure)
        );
    }

    private static Func<DotNetRuntimeContext, object?> CompileExpression(
        string source,
        EnvironmentSchema environment,
        TypeSymbol? expectedType = null
    )
    {
        IrProgram program = LowerExpression(source, environment, expectedType);

        return Export(program, environment);
    }

    private static Func<DotNetRuntimeContext, object?> CompileProgram(
        string source,
        EnvironmentSchema environment,
        TypeSymbol resultType
    )
    {
        IrProgram program = LowerProgram(source, environment, resultType);

        return Export(program, environment);
    }

    private static IrProgram LowerExpression(
        string source,
        EnvironmentSchema environment,
        TypeSymbol? expectedType = null
    )
    {
        CompilationResult result = MuLangCompiler.Compile(
            source,
            environment,
            CompilationMode.Expression,
            new MuLangCompilationOptions
            {
                ExpectedResultType = expectedType,
                Profile = GetProfile(environment),
            }
        );
        Assert.That(
            result.Diagnostics.HasErrors,
            Is.False,
            string.Join(
                Environment.NewLine,
                result.Diagnostics.Select(
                    static diagnostic =>
                        $"{diagnostic.Code}: {diagnostic.Message}"
                )
            )
        );

        return result.Program ??
            throw new AssertionException("Expected compilation to produce an IR program.");
    }

    private static IrProgram LowerProgram(
        string source,
        EnvironmentSchema environment,
        TypeSymbol resultType,
        Uri? sourceDocument = null
    )
    {
        CompilationResult result = MuLangCompiler.Compile(
            source,
            environment,
            CompilationMode.Program,
            new MuLangCompilationOptions
            {
                ExpectedResultType = resultType,
                Profile = GetProfile(environment),
                SourceDocument = sourceDocument,
            }
        );
        Assert.That(
            result.Diagnostics.HasErrors,
            Is.False,
            string.Join(
                Environment.NewLine,
                result.Diagnostics.Select(
                    static diagnostic =>
                        $"{diagnostic.Code}: {diagnostic.Message}"
                )
            )
        );

        return result.Program ??
            throw new AssertionException("Expected compilation to produce an IR program.");
    }

    private static Func<DotNetRuntimeContext, object?> Export(
        IrProgram program,
        EnvironmentSchema environment
    )
    {
        DotNetExportResult result = ExportResult(program, environment);

        return result.Delegate ??
            throw new AssertionException("Expected the .NET exporter to produce a delegate.");
    }

    private static DotNetExportResult ExportResult(
        IrProgram program,
        EnvironmentSchema environment
    )
    {
        DotNetExportResult result = DotNetExporter.Export(program, environment);
        Assert.That(result.Diagnostics, Is.Empty);

        return result;
    }

    private static EnvironmentSchema CreateEmptyEnvironment(
        LanguageVersion languageVersion = LanguageVersion.Version1
    )
    {
        return new EnvironmentBuilder().Build(languageVersion);
    }

    private static LanguageProfile GetProfile(EnvironmentSchema environment)
    {
        return environment.LanguageVersion switch
        {
            LanguageVersion.Version1 => LanguageProfiles.Version1,
            LanguageVersion.Version1_1 => LanguageProfiles.Version1_1,
            LanguageVersion.Version1_2 => LanguageProfiles.Version1_2,
            LanguageVersion.Version1_3 => LanguageProfiles.Version1_3,
            _ => throw new ArgumentOutOfRangeException(nameof(environment)),
        };
    }

    private static DotNetRuntimeContext CreateContext(
        EnvironmentSchema environment,
        IEnumerable<KeyValuePair<string, object?>>? globals = null,
        IEnumerable<KeyValuePair<string, DotNetProviderFunction>>? functions = null,
        long? executionBudget = null,
        int maximumTraversalDepth = 256,
        int maximumUserFunctionCallDepth = 256,
        CancellationToken cancellationToken = default
    )
    {
        return DotNetRuntimeContext.Create(
            environment,
            globals ?? [ ],
            functions ?? [ ],
            executionBudget,
            maximumTraversalDepth,
            maximumUserFunctionCallDepth,
            cancellationToken
        );
    }

    private static MuLangRuntimeException RequireRuntimeException(Action action)
    {
        return Assert.Throws<MuLangRuntimeException>(action) ??
            throw new AssertionException("Expected a MuLang runtime exception.");
    }

    private static object CreateNestedObject(int depth)
    {
        object current = new MutableObjectValue(
            [ new KeyValuePair<string, object?>("value", 1L) ]
        );

        for (int index = 0; index < depth; index++)
        {
            current = new MutableObjectValue(
                [ new KeyValuePair<string, object?>("next", current) ]
            );
        }

        return current;
    }

    private sealed class ProviderErrorValue : IDotNetErrorValue
    {
        public ProviderErrorValue(RuntimeError error)
        {
            Error = error;
        }

        public RuntimeError Error { get; }

        public object Identity => Error;

        public IReadOnlyCollection<string> PropertyNames =>
        [
            "code",
            "category",
            "message",
            "spanStart",
            "spanLength",
        ];

        public bool TryGetProperty(string name, out object? value)
        {
            switch (name)
            {
                case "code":
                {
                    value = Error.Code;
                    return true;
                }

                case "category":
                {
                    value = "application";
                    return true;
                }

                case "message":
                {
                    value = Error.Message;
                    return true;
                }

                case "spanStart":
                {
                    value = (long)Error.Span.Start;
                    return true;
                }

                case "spanLength":
                {
                    value = (long)Error.Span.Length;
                    return true;
                }

                default:
                {
                    value = null;
                    return false;
                }
            }
        }

        public bool TrySetProperty(string name, object? value)
        {
            return false;
        }

        public bool TryRemoveProperty(string name)
        {
            return false;
        }

        public bool IsPropertyReadOnly(string name)
        {
            return PropertyNames.Contains(name, StringComparer.Ordinal);
        }
    }

    private sealed class MutableObjectValue : IDotNetObjectValue
    {
        private readonly Dictionary<string, object?> properties;

        public MutableObjectValue(
            IEnumerable<KeyValuePair<string, object?>> properties
        )
        {
            this.properties = properties.ToDictionary(
                static property => property.Key,
                static property => property.Value,
                StringComparer.Ordinal
            );
        }

        public object Identity => this;

        public IReadOnlyCollection<string> PropertyNames => properties.Keys;

        public bool TryGetProperty(string name, out object? value)
        {
            return properties.TryGetValue(name, out value);
        }

        public bool TrySetProperty(string name, object? value)
        {
            properties[name] = value;
            return true;
        }

        public bool TryRemoveProperty(string name)
        {
            return properties.Remove(name);
        }

        public void Set(string name, object? value)
        {
            properties[name] = value;
        }
    }

    private sealed class MutableArrayValue : IDotNetArrayValue
    {
        private readonly IList<object?> elements;

        public MutableArrayValue(IEnumerable<object?> elements)
        {
            this.elements = [ .. elements ];
        }

        public object Identity => this;

        public int Count => elements.Count;

        public bool TryGetElement(int index, out object? value)
        {
            if (index < 0 || index >= elements.Count)
            {
                value = null;
                return false;
            }

            value = elements[index];
            return true;
        }

        public bool TrySetElement(int index, object? value)
        {
            if (index < 0 || index >= elements.Count)
            {
                return false;
            }

            elements[index] = value;
            return true;
        }
    }

    private sealed class UnreadableArrayValue : IDotNetReadOnlyArrayValue
    {
        public object Identity => this;

        public int Count => 1;

        public bool TryGetElement(int index, out object? value)
        {
            value = null;
            return false;
        }
    }

    private sealed class ReadOnlyArrayValue : IDotNetReadOnlyArrayValue
    {
        private readonly IReadOnlyList<object?> elements;

        public ReadOnlyArrayValue(IEnumerable<object?> elements)
        {
            this.elements = [ .. elements ];
        }

        public object Identity => this;

        public int Count => elements.Count;

        public bool TryGetElement(int index, out object? value)
        {
            if (index < 0 || index >= elements.Count)
            {
                value = null;
                return false;
            }

            value = elements[index];
            return true;
        }
    }

    private sealed class ReadOnlyObjectValue : IDotNetObjectValue
    {
        private readonly string name;
        private readonly object? value;

        public ReadOnlyObjectValue(string name, object? value)
        {
            this.name = name;
            this.value = value;
        }

        public object Identity => this;

        public IReadOnlyCollection<string> PropertyNames => [ name ];

        public bool TryGetProperty(string propertyName, out object? propertyValue)
        {
            if (propertyName == name)
            {
                propertyValue = value;
                return true;
            }

            propertyValue = null;
            return false;
        }

        public bool TrySetProperty(string propertyName, object? propertyValue)
        {
            return false;
        }

        public bool TryRemoveProperty(string propertyName)
        {
            return false;
        }
    }
}
