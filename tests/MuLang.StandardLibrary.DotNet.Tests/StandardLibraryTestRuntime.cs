using MuLang.Core;
using MuLang.Core.Environment;
using MuLang.Core.Runtime;
using MuLang.Core.Text;
using MuLang.Exporters.DotNet;
using System.Reflection;
using System.Runtime.ExceptionServices;

namespace MuLang.StandardLibrary.DotNet.Tests;

internal static class StandardLibraryTestRuntime
{
    private static readonly MethodInfo InvokeMethod = typeof(DotNetRuntimeContext).GetMethod(
        "Invoke",
        BindingFlags.Instance | BindingFlags.NonPublic
    )!;

    private static readonly MethodInfo BeginExecutionMethod = typeof(DotNetRuntimeContext).GetMethod(
        "BeginExecution",
        BindingFlags.Instance | BindingFlags.NonPublic
    )!;

    private static readonly MethodInfo EndExecutionMethod = typeof(DotNetRuntimeContext).GetMethod(
        "EndExecution",
        BindingFlags.Instance | BindingFlags.NonPublic
    )!;

    public static object? Invoke(
        StandardLibraryModule module,
        string name,
        IReadOnlyList<object?> arguments,
        DotNetStandardLibrary? standardLibrary = null,
        CancellationToken cancellationToken = default
    )
    {
        StandardLibraryFunction function = module.Functions.Single(
            declaration => string.Equals(declaration.Name, name, StringComparison.Ordinal)
        );
        StandardLibrarySelection selection = StandardLibrarySelection.Create(
            [ function ],
            function.MaximumLanguageVersion ?? LanguageProfiles.Latest.LanguageVersion
        );
        EnvironmentSchema environment = StandardLibraryComposer.Compose(selection);
        DotNetStandardLibraryBindings bindings = (standardLibrary ?? DotNetStandardLibrary.Default)
            .Bind(selection);
        DotNetRuntimeContext context = DotNetRuntimeContext.Create(
            environment,
            bindings.Globals,
            bindings.Functions,
            cancellationToken: cancellationToken
        );

        bool entered = false;

        try
        {
            BeginExecutionMethod.Invoke(context, [ environment.Fingerprint, new TextSpan(0, 0) ]);
            entered = true;
            return InvokeMethod.Invoke(
                context,
                [ function.Id, arguments, function.Declaration.ReturnType, new TextSpan(0, 0) ]
            );
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
        finally
        {
            if (entered)
            {
                EndExecutionMethod.Invoke(context, null);
            }
        }
    }

    public static MuLangRuntimeException InvokeError(
        StandardLibraryModule module,
        string name,
        params object?[] arguments
    )
    {
        return Assert.Throws<MuLangRuntimeException>(
            () => Invoke(module, name, arguments)
        )!;
    }
}
