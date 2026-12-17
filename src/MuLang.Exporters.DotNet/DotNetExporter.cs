using MuLang.Core;
using MuLang.Core.Diagnostics;
using MuLang.Core.Environment;
using MuLang.Core.Runtime;
using MuLang.Core.Text;
using MuLang.Core.Types;
using MuLang.IR;
using System.Linq.Expressions;
using System.Reflection;

namespace MuLang.Exporters.DotNet;

/// <summary>Exports validated portable MuLang IR to executable .NET delegates.</summary>
public static class DotNetExporter
{
    private static readonly MethodInfo validateEnvironmentMethod = GetMethod(
        nameof(DotNetRuntimeOperations.ValidateEnvironment),
        typeof(DotNetRuntimeContext),
        typeof(EnvironmentFingerprint),
        typeof(TextSpan)
    );

    private static readonly MethodInfo consumeMethod = GetMethod(
        nameof(DotNetRuntimeOperations.Consume),
        typeof(DotNetRuntimeContext),
        typeof(TextSpan)
    );

    private static readonly MethodInfo getGlobalMethod = GetMethod(
        nameof(DotNetRuntimeOperations.GetGlobal),
        typeof(DotNetRuntimeContext),
        typeof(string),
        typeof(TypeSymbol),
        typeof(TextSpan)
    );

    private static readonly MethodInfo invokeMethod = GetMethod(
        nameof(DotNetRuntimeOperations.Invoke),
        typeof(DotNetRuntimeContext),
        typeof(string),
        typeof(IReadOnlyList<object?>),
        typeof(TypeSymbol),
        typeof(TextSpan)
    );

    private static readonly MethodInfo setGlobalMethod = GetMethod(
        nameof(DotNetRuntimeOperations.SetGlobal),
        typeof(DotNetRuntimeContext),
        typeof(string),
        typeof(object),
        typeof(TextSpan)
    );

    private static readonly MethodInfo requireBooleanMethod = GetMethod(
        nameof(DotNetRuntimeOperations.RequireBoolean),
        typeof(object),
        typeof(TextSpan)
    );

    private static readonly MethodInfo truthinessMethod = GetMethod(
        nameof(DotNetRuntimeOperations.Truthiness),
        typeof(object),
        typeof(TextSpan)
    );

    private static readonly MethodInfo unaryMethod = GetMethod(
        nameof(DotNetRuntimeOperations.Unary),
        typeof(IrUnaryOperator),
        typeof(object),
        typeof(TextSpan)
    );

    private static readonly MethodInfo binaryMethod = GetMethod(
        nameof(DotNetRuntimeOperations.Binary),
        typeof(DotNetRuntimeContext),
        typeof(IrBinaryOperator),
        typeof(object),
        typeof(object),
        typeof(TextSpan)
    );

    private static readonly MethodInfo convertMethod = GetMethod(
        nameof(DotNetRuntimeOperations.ConvertValue),
        typeof(DotNetRuntimeContext),
        typeof(object),
        typeof(TypeSymbol),
        typeof(IrConversionKind),
        typeof(TextSpan)
    );

    private static readonly MethodInfo typeTestMethod = GetMethod(
        nameof(DotNetRuntimeOperations.TypeTest),
        typeof(DotNetRuntimeContext),
        typeof(object),
        typeof(TypeSymbol),
        typeof(TextSpan)
    );

    private static readonly MethodInfo isNullMethod = GetMethod(
        nameof(DotNetRuntimeOperations.IsNull),
        typeof(object)
    );

    private static readonly MethodInfo createArrayMethod = GetMethod(
        nameof(DotNetRuntimeOperations.CreateArray),
        typeof(IEnumerable<object?>),
        typeof(bool)
    );

    private static readonly MethodInfo createObjectMethod = GetMethod(
        nameof(DotNetRuntimeOperations.CreateObject),
        typeof(ObjectTypeSymbol),
        typeof(IEnumerable<string>),
        typeof(IEnumerable<object?>)
    );

    private static readonly MethodInfo getPropertyMethod = GetMethod(
        nameof(DotNetRuntimeOperations.GetProperty),
        typeof(object),
        typeof(string),
        typeof(TypeSymbol),
        typeof(TextSpan)
    );

    private static readonly MethodInfo lengthMethod = GetMethod(
        nameof(DotNetRuntimeOperations.Length),
        typeof(DotNetRuntimeContext),
        typeof(object),
        typeof(TextSpan)
    );

    private static readonly MethodInfo setPropertyMethod = GetMethod(
        nameof(DotNetRuntimeOperations.SetProperty),
        typeof(object),
        typeof(string),
        typeof(object),
        typeof(TextSpan)
    );

    private static readonly MethodInfo removePropertyMethod = GetMethod(
        nameof(DotNetRuntimeOperations.RemoveProperty),
        typeof(object),
        typeof(string),
        typeof(TextSpan)
    );

    private static readonly MethodInfo getElementMethod = GetMethod(
        nameof(DotNetRuntimeOperations.GetElement),
        typeof(DotNetRuntimeContext),
        typeof(object),
        typeof(object),
        typeof(bool),
        typeof(TypeSymbol),
        typeof(TextSpan)
    );

    private static readonly MethodInfo setElementMethod = GetMethod(
        nameof(DotNetRuntimeOperations.SetElement),
        typeof(object),
        typeof(object),
        typeof(object),
        typeof(bool),
        typeof(TextSpan)
    );

    private static readonly MethodInfo removeDynamicPropertyMethod = GetMethod(
        nameof(DotNetRuntimeOperations.RemoveDynamicProperty),
        typeof(object),
        typeof(object),
        typeof(TextSpan)
    );

    private static readonly MethodInfo hasPropertyMethod = GetMethod(
        nameof(DotNetRuntimeOperations.HasProperty),
        typeof(object),
        typeof(object),
        typeof(TextSpan)
    );

    private static readonly MethodInfo invokeUserFunctionMethod =
        typeof(DotNetUserFunctionExecution).GetMethod(
            nameof(DotNetUserFunctionExecution.Invoke),
            BindingFlags.Public | BindingFlags.Instance,
            [
                typeof(DotNetRuntimeContext),
                typeof(string),
                typeof(object[]),
                typeof(TextSpan),
            ]
        ) ?? throw new InvalidOperationException(
            "User-function dispatcher invocation method was not found."
        );

    /// <summary>Exports a program after validating it against the supplied environment.</summary>
    /// <param name="program">The portable IR program.</param>
    /// <param name="environment">The provider environment schema.</param>
    /// <returns>The export result.</returns>
    public static DotNetExportResult Export(
        IrProgram program,
        EnvironmentSchema environment
    )
    {
        return Export(program, environment, null, null);
    }

    /// <summary>Exports a program after validating its environment and compilation metadata.</summary>
    /// <param name="program">The portable IR program.</param>
    /// <param name="environment">The provider environment schema.</param>
    /// <param name="expectedCompilationMode">The expected compilation mode, or <c>null</c> to skip this check.</param>
    /// <param name="expectedLanguageProfileFingerprint">The expected profile fingerprint, or <c>null</c> to skip this check.</param>
    /// <returns>The export result.</returns>
    public static DotNetExportResult Export(
        IrProgram program,
        EnvironmentSchema environment,
        CompilationMode? expectedCompilationMode,
        LanguageProfileFingerprint? expectedLanguageProfileFingerprint
    )
    {
        DiagnosticCollection diagnostics = IrValidator.Validate(
            program,
            environment,
            expectedCompilationMode,
            expectedLanguageProfileFingerprint
        );

        if (diagnostics.HasErrors)
        {
            return new DotNetExportResult(null, diagnostics);
        }

        Func<DotNetRuntimeContext, ExecutionResult> executionDelegate = Compile(program);

        return new DotNetExportResult(
            executionDelegate,
            DiagnosticCollection.Empty
        );
    }

    private static Func<DotNetRuntimeContext, ExecutionResult> Compile(IrProgram program)
    {
        Dictionary<string, DotNetUserFunction> compiledFunctions =
            new (StringComparer.Ordinal);

        foreach (IrFunction function in program.UserFunctions)
        {
            compiledFunctions.Add(
                function.Id,
                CompileFunction(function, program.EnvironmentFingerprint, false)
            );
        }

        DotNetUserFunctionDispatcher dispatcher = new (
            program.UserFunctions,
            compiledFunctions,
            program.Attributes
        );
        DotNetUserFunction entryFunction = CompileFunction(
            program.EntryFunction,
            program.EnvironmentFingerprint,
            true
        );
        TextSpan entrySpan = program.EntryFunction
            .Blocks[program.EntryFunction.EntryBlock]
            .Terminator
            .Span;

        return context =>
        {
            DotNetUserFunctionExecution execution = dispatcher.CreateExecution();
            bool entered = false;

            try
            {
                context.BeginExecution(program.EnvironmentFingerprint, entrySpan);
                entered = true;
                return ExecutionResult.Success(
                    entryFunction(
                        context,
                        execution,
                        [ ]
                    )
                );
            }
            catch (MuLangRuntimeException exception)
            {
                execution.Enrich(exception);
                exception.AddFrame(
                    new RuntimeStackFrame(
                        program.EntryFunction.Id,
                        entrySpan,
                        IrDiagnosticNameResolver.GetFunctionDisplayName(
                            program.Attributes,
                            program.EntryFunction.Id,
                            program.EntryFunction.Id
                        ),
                        execution.GetLocation(entrySpan)
                    )
                );
                return ExecutionResult.Failure(
                    exception.Error,
                    exception.InnerException,
                    exception
                );
            }
            finally
            {
                if (entered)
                {
                    context.EndExecution();
                }
            }
        };
    }

    private static DotNetUserFunction CompileFunction(
        IrFunction function,
        EnvironmentFingerprint environmentFingerprint,
        bool validateEnvironment
    )
    {
        if (function.ExceptionRegions.Count > 0)
        {
            return new DotNetExceptionRegionInterpreter(
                function,
                environmentFingerprint,
                validateEnvironment
            ).Compile();
        }

        ParameterExpression context = Expression.Parameter(
            typeof(DotNetRuntimeContext),
            "context"
        );
        ParameterExpression execution = Expression.Parameter(
            typeof(DotNetUserFunctionExecution),
            "execution"
        );
        ParameterExpression arguments = Expression.Parameter(
            typeof(object[]),
            "arguments"
        );
        IReadOnlyList<ParameterExpression> slots =
            [ .. function.Slots.Select(static slot => Expression.Variable(typeof(object), $"slot{slot.Id}")) ];
        IReadOnlyList<LabelTarget> blockLabels =
            [ .. function.Blocks.Select(static block => Expression.Label($"block{block.Id}")) ];
        LabelTarget returnLabel = Expression.Label(typeof(object), "return");
        ICollection<Expression> expressions = [ ];
        TextSpan entrySpan = function.Blocks[function.EntryBlock].Terminator.Span;

        if (validateEnvironment)
        {
            expressions.Add(
                Expression.Call(
                    validateEnvironmentMethod,
                    context,
                    Expression.Constant(environmentFingerprint),
                    Expression.Constant(entrySpan)
                )
            );
        }

        int parameterIndex = 0;

        foreach (IrSlot slot in function.Slots)
        {
            if (slot.Kind != IrSlotKind.Parameter)
            {
                break;
            }

            expressions.Add(
                Assign(
                    slots,
                    slot.Id,
                    Expression.ArrayIndex(
                        arguments,
                        Expression.Constant(parameterIndex)
                    )
                )
            );
            parameterIndex++;
        }

        expressions.Add(Expression.Goto(blockLabels[function.EntryBlock]));

        foreach (IrBasicBlock block in function.Blocks)
        {
            expressions.Add(Expression.Label(blockLabels[block.Id]));

            foreach (IrInstruction instruction in block.Instructions)
            {
                expressions.Add(CreateConsumeExpression(context, instruction.Span));
                expressions.Add(
                    CreateInstructionExpression(
                        context,
                        execution,
                        slots,
                        function.Slots,
                        instruction
                    )
                );
            }

            expressions.Add(CreateConsumeExpression(context, block.Terminator.Span));
            expressions.Add(
                CreateTerminatorExpression(
                    slots,
                    blockLabels,
                    returnLabel,
                    block.Terminator
                )
            );
        }

        expressions.Add(
            Expression.Label(
                returnLabel,
                Expression.Constant(null, typeof(object))
            )
        );
        BlockExpression body = Expression.Block(slots, expressions);
        Expression<DotNetUserFunction> lambda =
            Expression.Lambda<DotNetUserFunction>(
                body,
                context,
                execution,
                arguments
            );

        return lambda.Compile();
    }

    private static Expression CreateInstructionExpression(
        ParameterExpression context,
        ParameterExpression execution,
        IReadOnlyList<ParameterExpression> slots,
        IReadOnlyList<IrSlot> slotMetadata,
        IrInstruction instruction
    )
    {
        return instruction switch
        {
            IrInstruction.Constant constant => Assign(
                slots,
                constant.Destination,
                Expression.Constant(constant.Value, typeof(object))
            ),
            IrInstruction.Copy copy => Assign(
                slots,
                copy.Destination,
                slots[copy.Source]
            ),
            IrInstruction.LoadGlobal global => Assign(
                slots,
                global.Destination,
                Expression.Call(
                    getGlobalMethod,
                    context,
                    Expression.Constant(global.GlobalId),
                    Expression.Constant(slotMetadata[global.Destination].Type),
                    Expression.Constant(global.Span)
                )
            ),
            IrInstruction.StoreGlobal global => Expression.Call(
                setGlobalMethod,
                context,
                Expression.Constant(global.GlobalId),
                slots[global.Source],
                Expression.Constant(global.Span)
            ),
            IrInstruction.Unary unary => Assign(
                slots,
                unary.Destination,
                Expression.Call(
                    unaryMethod,
                    Expression.Constant(unary.Operator),
                    slots[unary.Operand],
                    Expression.Constant(unary.Span)
                )
            ),
            IrInstruction.Binary binary => Assign(
                slots,
                binary.Destination,
                Expression.Call(
                    binaryMethod,
                    context,
                    Expression.Constant(binary.Operator),
                    slots[binary.Left],
                    slots[binary.Right],
                    Expression.Constant(binary.Span)
                )
            ),
            IrInstruction.Convert conversion => Assign(
                slots,
                conversion.Destination,
                Expression.Call(
                    convertMethod,
                    context,
                    slots[conversion.Source],
                    Expression.Constant(conversion.TargetType),
                    Expression.Constant(conversion.Kind),
                    Expression.Constant(conversion.Span)
                )
            ),
            IrInstruction.Truthiness truthiness => AssignBoxed(
                slots,
                truthiness.Destination,
                Expression.Call(
                    truthinessMethod,
                    slots[truthiness.Source],
                    Expression.Constant(truthiness.Span)
                )
            ),
            IrInstruction.TypeTest typeTest => AssignBoxed(
                slots,
                typeTest.Destination,
                Expression.Call(
                    typeTestMethod,
                    context,
                    slots[typeTest.Source],
                    Expression.Constant(typeTest.TestedType),
                    Expression.Constant(typeTest.Span)
                )
            ),
            IrInstruction.IsNull isNull => AssignBoxed(
                slots,
                isNull.Destination,
                Expression.Call(isNullMethod, slots[isNull.Source])
            ),
            IrInstruction.HasItem item => AssignBoxed(
                slots,
                item.Destination,
                Expression.Call(
                    hasPropertyMethod,
                    slots[item.Target],
                    CreateKeyExpression(slots, item.Key),
                    Expression.Constant(item.Span)
                )
            ),
            IrInstruction.Length length => AssignBoxed(
                slots,
                length.Destination,
                Expression.Call(
                    lengthMethod,
                    context,
                    slots[length.Source],
                    Expression.Constant(length.Span)
                )
            ),
            IrInstruction.CreateArray array => Assign(
                slots,
                array.Destination,
                Expression.Call(
                    createArrayMethod,
                    Expression.NewArrayInit(
                        typeof(object),
                        array.Elements.Select(element => slots[element])
                    ),
                    Expression.Constant(array.Type.IsReadOnly)
                )
            ),
            IrInstruction.CreateObject objectValue => Assign(
                slots,
                objectValue.Destination,
                Expression.Call(
                    createObjectMethod,
                    Expression.Constant(objectValue.Type),
                    Expression.NewArrayInit(
                        typeof(string),
                        objectValue.Properties.Select(
                            static property => Expression.Constant(property.Name)
                        )
                    ),
                    Expression.NewArrayInit(
                        typeof(object),
                        objectValue.Properties.Select(property => slots[property.Value])
                    )
                )
            ),
            IrInstruction.GetItem { Key: IrItemKey.Named named } item => Assign(
                slots,
                item.Destination,
                Expression.Call(
                    getPropertyMethod,
                    slots[item.Target],
                    Expression.Constant(named.Name),
                    Expression.Constant(slotMetadata[item.Destination].Type),
                    Expression.Constant(item.Span)
                )
            ),
            IrInstruction.GetItem { Key: IrItemKey.Computed computed } item => Assign(
                slots,
                item.Destination,
                Expression.Call(
                    getElementMethod,
                    context,
                    slots[item.Target],
                    slots[computed.Slot],
                    Expression.Constant(!IsArrayTarget(slotMetadata, item.Target)),
                    Expression.Constant(slotMetadata[item.Destination].Type),
                    Expression.Constant(item.Span)
                )
            ),
            IrInstruction.SetItem { Key: IrItemKey.Named named } item => Expression.Call(
                setPropertyMethod,
                slots[item.Target],
                Expression.Constant(named.Name),
                slots[item.Value],
                Expression.Constant(item.Span)
            ),
            IrInstruction.SetItem { Key: IrItemKey.Computed computed } item => Expression.Call(
                setElementMethod,
                slots[item.Target],
                slots[computed.Slot],
                slots[item.Value],
                Expression.Constant(!IsArrayTarget(slotMetadata, item.Target)),
                Expression.Constant(item.Span)
            ),
            IrInstruction.RemoveItem { Key: IrItemKey.Named named } item => Expression.Call(
                removePropertyMethod,
                slots[item.Target],
                Expression.Constant(named.Name),
                Expression.Constant(item.Span)
            ),
            IrInstruction.RemoveItem { Key: IrItemKey.Computed computed } item => Expression.Call(
                removeDynamicPropertyMethod,
                slots[item.Target],
                slots[computed.Slot],
                Expression.Constant(item.Span)
            ),
            IrInstruction.ProviderCall call =>
                CreateProviderCallExpression(context, slots, call),
            IrInstruction.UserCall call =>
                CreateUserCallExpression(context, execution, slots, call),
            _ => throw new InvalidOperationException("Unknown IR instruction."),
        };
    }

    private static Expression CreateKeyExpression(
        IReadOnlyList<ParameterExpression> slots,
        IrItemKey key
    ) => key switch
    {
        IrItemKey.Named named => Expression.Constant(named.Name, typeof(object)),
        IrItemKey.Computed computed => slots[computed.Slot],
        _ => throw new InvalidOperationException("Unknown IR item key."),
    };

    internal static bool IsArrayTarget(IReadOnlyList<IrSlot> slots, int target)
    {
        TypeSymbol type = slots[target].Type;

        return (type is NullableTypeSymbol nullable ? nullable.UnderlyingType : type) is ArrayTypeSymbol;
    }

    private static Expression CreateProviderCallExpression(
        ParameterExpression context,
        IReadOnlyList<ParameterExpression> slots,
        IrInstruction.ProviderCall call
    )
    {
        MethodCallExpression invocation = Expression.Call(
            invokeMethod,
            context,
            Expression.Constant(call.FunctionId),
            Expression.NewArrayInit(
                typeof(object),
                call.Arguments.Select(argument => slots[argument])
            ),
            Expression.Constant(call.ReturnType),
            Expression.Constant(call.Span)
        );

        return call.Destination is null
            ? invocation
            : Assign(slots, call.Destination.Value, invocation);
    }

    private static Expression CreateUserCallExpression(
        ParameterExpression context,
        ParameterExpression execution,
        IReadOnlyList<ParameterExpression> slots,
        IrInstruction.UserCall call
    )
    {
        MethodCallExpression invocation = Expression.Call(
            execution,
            invokeUserFunctionMethod,
            context,
            Expression.Constant(call.FunctionId),
            Expression.NewArrayInit(
                typeof(object),
                call.Arguments.Select(argument => slots[argument])
            ),
            Expression.Constant(call.Span)
        );

        return call.Destination is null
            ? invocation
            : Assign(slots, call.Destination.Value, invocation);
    }

    private static Expression CreateTerminatorExpression(
        IReadOnlyList<ParameterExpression> slots,
        IReadOnlyList<LabelTarget> blockLabels,
        LabelTarget returnLabel,
        IrTerminator terminator
    )
    {
        return terminator switch
        {
            IrTerminator.Jump jump =>
                Expression.Goto(blockLabels[jump.TargetBlock]),
            IrTerminator.Branch branch =>
                Expression.IfThenElse(
                    Expression.Call(
                        requireBooleanMethod,
                        slots[branch.Condition],
                        Expression.Constant(branch.Span)
                    ),
                    Expression.Goto(blockLabels[branch.TrueBlock]),
                    Expression.Goto(blockLabels[branch.FalseBlock])
                ),
            IrTerminator.Return result =>
                Expression.Return(
                    returnLabel,
                    result.Value is null
                        ? Expression.Constant(null, typeof(object))
                        : slots[result.Value.Value]
                ),
            _ => throw new InvalidOperationException("Unknown IR terminator."),
        };
    }

    private static MethodCallExpression CreateConsumeExpression(
        ParameterExpression context,
        TextSpan span
    )
    {
        return Expression.Call(
            consumeMethod,
            context,
            Expression.Constant(span)
        );
    }

    private static BinaryExpression Assign(
        IReadOnlyList<ParameterExpression> slots,
        int destination,
        Expression value
    )
    {
        return Expression.Assign(slots[destination], value);
    }

    private static BinaryExpression AssignBoxed(
        IReadOnlyList<ParameterExpression> slots,
        int destination,
        Expression value
    )
    {
        return Assign(
            slots,
            destination,
            Expression.Convert(value, typeof(object))
        );
    }

    private static MethodInfo GetMethod(string name, params Type[] parameterTypes)
    {
        return typeof(DotNetRuntimeOperations).GetMethod(
            name,
            BindingFlags.Public | BindingFlags.Static,
            parameterTypes
        ) ?? throw new InvalidOperationException(
            $"Runtime operation '{name}' was not found."
        );
    }
}
