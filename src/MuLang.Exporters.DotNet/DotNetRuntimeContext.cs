using MuLang.Core;
using MuLang.Core.Environment;
using MuLang.Core.Runtime;
using MuLang.Core.Symbols;
using MuLang.Core.Text;
using MuLang.Core.Types;
using System.Collections.Frozen;
using System.Runtime.CompilerServices;

namespace MuLang.Exporters.DotNet;

/// <summary>Provides runtime values, functions, and execution limits for compiled MuLang code.</summary>
public sealed class DotNetRuntimeContext
{
    private readonly IDictionary<string, object?> globals;
    private readonly IReadOnlyDictionary<string, GlobalSymbol> globalSymbols;
    private readonly IReadOnlyDictionary<string, DotNetProviderFunction> functions;
    private readonly IReadOnlyDictionary<string, FunctionSymbol> functionSymbols;
    private readonly bool hasExecutionBudget;
    private long remainingBudget;
    private int executionState;
    private int executionThread;
    private int entryDepth;
    private int providerDepth;
    private int userFunctionDepth;

    private DotNetRuntimeContext(
        EnvironmentSchema environment,
        IEnumerable<KeyValuePair<string, object?>> globals,
        IReadOnlyDictionary<string, DotNetProviderFunction> functions,
        long? executionBudget,
        int maximumTraversalDepth,
        int maximumUserFunctionCallDepth,
        CancellationToken cancellationToken
    )
    {
        if (environment is null)
        {
            throw new ArgumentNullException(nameof(environment));
        }

        if (globals is null)
        {
            throw new ArgumentNullException(nameof(globals));
        }

        if (executionBudget < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(executionBudget));
        }

        if (maximumTraversalDepth < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumTraversalDepth));
        }

        if (maximumUserFunctionCallDepth < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumUserFunctionCallDepth));
        }

        EnvironmentFingerprint = environment.Fingerprint;
        this.globals = globals.ToDictionary(
            static pair => pair.Key,
            static pair => pair.Value,
            StringComparer.Ordinal
        );
        globalSymbols = environment.Globals.ToFrozenDictionary(
            static global => global.Id,
            StringComparer.Ordinal
        );

        if (
            environment.LanguageVersion < LanguageVersion.Version1_3 &&
            environment.Globals.Any(static global => global.IsMutable)
        )
        {
            throw new ArgumentException(
                "Mutable globals require MuLang 1.3.",
                nameof(environment)
            );
        }
        this.functions = functions;
        functionSymbols = environment.Functions.ToFrozenDictionary(
            static function => function.Id,
            StringComparer.Ordinal
        );
        hasExecutionBudget = executionBudget is not null;
        remainingBudget = executionBudget ?? 0;
        MaximumTraversalDepth = maximumTraversalDepth;
        MaximumUserFunctionCallDepth = maximumUserFunctionCallDepth;
        CancellationToken = cancellationToken;
    }

    /// <summary>Creates a runtime context using context-aware provider functions.</summary>
    /// <param name="environment">The environment schema available to the compiled code.</param>
    /// <param name="globals">The runtime global values, keyed by provider identifier.</param>
    /// <param name="functions">The context-aware runtime provider functions, keyed by provider identifier.</param>
    /// <param name="executionBudget">The maximum number of budgeted runtime operations, or <c>null</c> for no limit.</param>
    /// <param name="maximumTraversalDepth">The maximum depth used when traversing runtime values.</param>
    /// <param name="cancellationToken">The token used to cancel execution.</param>
    /// <param name="maximumUserFunctionCallDepth">The maximum user-defined function call depth.</param>
    /// <returns>A runtime context using the supplied context-aware provider functions.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="environment" />, <paramref name="globals" />, or <paramref name="functions" /> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when an execution limit is negative.</exception>
    /// <exception cref="ArgumentException">Thrown when a runtime value or function identifier is duplicated.</exception>
    [Obsolete("Use Create with cancellationToken as the last parameter.")]
    public static DotNetRuntimeContext Create(
        EnvironmentSchema environment,
        IEnumerable<KeyValuePair<string, object?>> globals,
        IEnumerable<KeyValuePair<string, DotNetProviderFunction>> functions,
        long? executionBudget = null,
        int maximumTraversalDepth = 256,
        CancellationToken cancellationToken = default,
        int maximumUserFunctionCallDepth = 256
    )
    {
        return Create(
            environment,
            globals,
            functions,
            executionBudget,
            maximumTraversalDepth,
            maximumUserFunctionCallDepth,
            cancellationToken
        );
    }

    /// <summary>Creates a single-execution context using context-aware provider functions.</summary>
    /// <param name="environment">The immutable environment schema.</param>
    /// <param name="globals">The execution-owned initial global values, keyed by provider identifier.</param>
    /// <param name="functions">The context-aware provider functions.</param>
    /// <param name="executionBudget">The maximum number of metered operations, or <c>null</c> for no limit.</param>
    /// <param name="maximumTraversalDepth">The maximum runtime value traversal depth.</param>
    /// <param name="maximumUserFunctionCallDepth">The maximum shared user-function call depth.</param>
    /// <param name="cancellationToken">The execution cancellation token.</param>
    /// <returns>A context for one independent execution and its synchronous provider reentries.</returns>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when identifiers are duplicated or the environment is incompatible.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when an execution limit is negative.</exception>
    /// <remarks>The host and providers must supply independent mutable value graphs for distinct executions. Values are not cloned and binding writes are not propagated to the input collection.</remarks>
    [OverloadResolutionPriority(1)]
    public static DotNetRuntimeContext Create(
        EnvironmentSchema environment,
        IEnumerable<KeyValuePair<string, object?>> globals,
        IEnumerable<KeyValuePair<string, DotNetProviderFunction>> functions,
        long? executionBudget = null,
        int maximumTraversalDepth = 256,
        int maximumUserFunctionCallDepth = 256,
        CancellationToken cancellationToken = default
    )
    {
        return new DotNetRuntimeContext(
            environment,
            globals,
            FreezeFunctions(functions),
            executionBudget,
            maximumTraversalDepth,
            maximumUserFunctionCallDepth,
            cancellationToken
        );
    }

    internal void BeginExecution(EnvironmentFingerprint expected, TextSpan span)
    {
        int previousState = Interlocked.CompareExchange(ref executionState, 1, 0);

        if (previousState != 0)
        {
            if (
                previousState != 1 ||
                Volatile.Read(ref executionThread) != Environment.CurrentManagedThreadId ||
                providerDepth == 0
            )
            {
                throw InvalidExecution(span);
            }

            DotNetRuntimeOperations.ValidateEnvironment(this, expected, span);
            entryDepth++;
            return;
        }

        Volatile.Write(ref executionThread, Environment.CurrentManagedThreadId);
        entryDepth = 1;

        try
        {
            DotNetRuntimeOperations.ValidateEnvironment(this, expected, span);
            foreach (GlobalSymbol global in globalSymbols.Values.OrderBy(static global => global.Id, StringComparer.Ordinal))
            {
                GetGlobal(global.Id, global.Type, span);
            }
        }
        catch
        {
            EndExecution();
            throw;
        }
    }

    internal void EndExecution()
    {
        entryDepth--;

        if (entryDepth == 0)
        {
            Volatile.Write(ref executionState, 2);
            Volatile.Write(ref executionThread, 0);
        }
    }

    internal void EnterUserFunction(TextSpan span)
    {
        if (userFunctionDepth >= MaximumUserFunctionCallDepth)
        {
            throw DotNetRuntimeErrorFactory.Create(
                DotNetRuntimeErrorCodes.CallDepthExceeded,
                "The maximum user-function call depth was exceeded.",
                RuntimeErrorCategory.Resource,
                false,
                span
            );
        }

        userFunctionDepth++;
    }

    internal void ExitUserFunction()
    {
        userFunctionDepth--;
    }

    private static MuLangRuntimeException InvalidExecution(TextSpan span)
    {
        return DotNetRuntimeErrorFactory.Create(
            DotNetRuntimeErrorCodes.InvalidExecutionContext,
            "The execution context is completed or is not available for synchronous provider reentry.",
            RuntimeErrorCategory.RuntimeContract,
            false,
            span
        );
    }

    internal void SetGlobal(string id, object? value, TextSpan span)
    {
        if (!globalSymbols.TryGetValue(id, out GlobalSymbol? global) || !globals.ContainsKey(id))
        {
            throw DotNetRuntimeErrorFactory.Create(
                DotNetRuntimeErrorCodes.MissingGlobal,
                $"Global '{id}' has no runtime binding.",
                RuntimeErrorCategory.Environment,
                false,
                span
            );
        }

        if (!global.IsMutable)
        {
            throw DotNetRuntimeErrorFactory.Create(
                DotNetRuntimeErrorCodes.MutationRejected,
                $"Global '{id}' is read-only.",
                RuntimeErrorCategory.RuntimeContract,
                false,
                span
            );
        }

        if (!DotNetRuntimeOperations.IsValueOfTypeDeep(this, value, global.Type, span))
        {
            throw DotNetRuntimeErrorFactory.Create(
                DotNetRuntimeErrorCodes.InvalidRuntimeValue,
                $"Global '{id}' cannot contain a value incompatible with '{global.Type.DisplayName}'.",
                RuntimeErrorCategory.RuntimeContract,
                false,
                span
            );
        }

        globals[id] = value;
    }

    /// <summary>Gets the environment fingerprint.</summary>
    public EnvironmentFingerprint EnvironmentFingerprint { get; }

    /// <summary>Gets the cancellation token.</summary>
    public CancellationToken CancellationToken { get; }

    /// <summary>Gets the maximum traversal depth.</summary>
    public int MaximumTraversalDepth { get; }

    /// <summary>Gets the maximum user function call depth.</summary>
    public int MaximumUserFunctionCallDepth { get; }

    internal object? GetGlobal(string id, TypeSymbol expectedType, TextSpan span)
    {
        if (!globals.TryGetValue(id, out object? value))
        {
            throw DotNetRuntimeErrorFactory.Create(
                DotNetRuntimeErrorCodes.MissingGlobal,
                $"Global '{id}' has no runtime value.",
                RuntimeErrorCategory.Environment,
                false,
                span
            );
        }

        if (!DotNetRuntimeOperations.IsValueOfTypeDeep(
                this,
                value,
                expectedType,
                span
            ))
        {
            throw DotNetRuntimeErrorFactory.Create(
                DotNetRuntimeErrorCodes.InvalidRuntimeValue,
                $"Global '{id}' does not contain a value of type '{expectedType.DisplayName}'.",
                RuntimeErrorCategory.RuntimeContract,
                false,
                span
            );
        }

        return value;
    }

    internal object? Invoke(
        string id,
        IReadOnlyList<object?> arguments,
        TypeSymbol returnType,
        TextSpan span
    )
    {
        Consume(span);

        if (!functions.TryGetValue(id, out DotNetProviderFunction? function))
        {
            throw DotNetRuntimeErrorFactory.Create(
                DotNetRuntimeErrorCodes.MissingFunction,
                $"Function '{id}' has no runtime implementation.",
                RuntimeErrorCategory.Environment,
                false,
                span
            );
        }

        DotNetProviderInvocationContext invocationContext = new (this, span);

        try
        {
            if (!functionSymbols.TryGetValue(id, out FunctionSymbol? functionSymbol))
            {
                throw DotNetRuntimeErrorFactory.Create(
                    DotNetRuntimeErrorCodes.MissingFunction,
                    $"Function '{id}' is not declared by the runtime environment.",
                    RuntimeErrorCategory.Environment,
                    false,
                    span
                );
            }

            ValidateArguments(
                arguments,
                functionSymbol,
                span
            );
            object? result;
            providerDepth++;

            try
            {
                result = function(invocationContext, arguments);
            }
            finally
            {
                providerDepth--;
            }

            if (
                returnType.Kind != TypeKind.Void &&
                !DotNetRuntimeOperations.IsValueOfTypeDeep(
                    this,
                    result,
                    returnType,
                    span
                )
            )
            {
                throw DotNetRuntimeErrorFactory.Create(
                    DotNetRuntimeErrorCodes.InvalidRuntimeValue,
                    $"Provider function '{id}' returned a value incompatible with '{returnType.DisplayName}'.",
                    RuntimeErrorCategory.RuntimeContract,
                    false,
                    span
                );
            }

            return result;
        }
        catch (MuLangRuntimeException exception)
            when (exception.CanPropagateThroughProvider)
        {
            throw;
        }
        catch (MuLangProviderException exception)
        {
            throw DotNetRuntimeErrorFactory.Create(
                exception.Code,
                exception.Message,
                RuntimeErrorCategory.Application,
                true,
                span,
                exception,
                exception.Cause,
                exception.ErrorData
            );
        }
        catch (OperationCanceledException exception)
            when (CancellationToken.IsCancellationRequested)
        {
            throw DotNetRuntimeErrorFactory.Create(
                DotNetRuntimeErrorCodes.Cancelled,
                "MuLang execution was cancelled.",
                RuntimeErrorCategory.Cancellation,
                false,
                span,
                exception
            );
        }
        catch (MuLangRuntimeException exception)
        {
            throw DotNetRuntimeErrorFactory.Create(
                DotNetRuntimeErrorCodes.ProviderFailure,
                $"Provider function '{id}' failed.",
                RuntimeErrorCategory.Provider,
                false,
                span,
                exception
            );
        }
        catch (Exception exception) when (!IsFatal(exception))
        {
            throw DotNetRuntimeErrorFactory.Create(
                DotNetRuntimeErrorCodes.ProviderFailure,
                $"Provider function '{id}' failed.",
                RuntimeErrorCategory.Provider,
                false,
                span,
                exception
            );
        }
        finally
        {
            invocationContext.Complete();
        }
    }

    private void ValidateArguments(
        IReadOnlyList<object?> arguments,
        FunctionSymbol function,
        TextSpan span
    )
    {
        if (arguments.Count != function.Parameters.Count)
        {
            throw DotNetRuntimeErrorFactory.Create(
                DotNetRuntimeErrorCodes.InvalidRuntimeValue,
                $"Provider function '{function.Id}' received an invalid argument count.",
                RuntimeErrorCategory.RuntimeContract,
                false,
                span
            );
        }

        for (int index = 0; index < arguments.Count; index++)
        {
            object? argument = arguments[index];
            TypeSymbol parameterType = function.Parameters[index].Type;

            if (!DotNetRuntimeOperations.IsValueOfTypeDeep(
                    this,
                    argument,
                    parameterType,
                    span
                ))
            {
                throw DotNetRuntimeErrorFactory.Create(
                    DotNetRuntimeErrorCodes.InvalidRuntimeValue,
                    $"Provider function '{function.Id}' received an argument incompatible with '{parameterType.DisplayName}'.",
                    RuntimeErrorCategory.RuntimeContract,
                    false,
                    span
                );
            }
        }
    }

    internal void Consume(TextSpan span)
    {
        if (CancellationToken.IsCancellationRequested)
        {
            throw DotNetRuntimeErrorFactory.Create(
                DotNetRuntimeErrorCodes.Cancelled,
                "MuLang execution was cancelled.",
                RuntimeErrorCategory.Cancellation,
                false,
                span
            );
        }

        if (!hasExecutionBudget)
        {
            return;
        }

        long remaining = Interlocked.Decrement(ref remainingBudget);

        if (remaining < 0)
        {
            throw DotNetRuntimeErrorFactory.Create(
                DotNetRuntimeErrorCodes.BudgetExceeded,
                "The MuLang execution budget was exhausted.",
                RuntimeErrorCategory.Resource,
                false,
                span
            );
        }
    }

    private static IReadOnlyDictionary<string, DotNetProviderFunction> FreezeFunctions(
        IEnumerable<KeyValuePair<string, DotNetProviderFunction>> functions
    )
    {
        if (functions is null)
        {
            throw new ArgumentNullException(nameof(functions));
        }

        return functions.ToFrozenDictionary(
            static pair => pair.Key,
            static pair => pair.Value,
            StringComparer.Ordinal
        );
    }

    private static bool IsFatal(Exception exception)
    {
        return exception is
            OutOfMemoryException or
            StackOverflowException or
            AccessViolationException;
    }
}
