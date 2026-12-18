using MuLang.VisualStudio;

namespace MuLang.LanguageServer.Tests;

public sealed class MuLangLanguageServerLauncherTests
{
    [TestCase(
        "Microsoft.NETCore.App 10.0.16 [C:\\dotnet\\shared\\Microsoft.NETCore.App]",
        "net10.0"
    )]
    [TestCase(
        "Microsoft.NETCore.App 11.0.1 [C:\\dotnet\\shared\\Microsoft.NETCore.App]",
        "net11.0"
    )]
    [TestCase(
        "Microsoft.NETCore.App 11.0.1 [C:\\dotnet\\shared\\Microsoft.NETCore.App]\r\nMicrosoft.NETCore.App 10.0.16 [C:\\dotnet\\shared\\Microsoft.NETCore.App]",
        "net11.0"
    )]
    [TestCase(
        "Microsoft.NETCore.App 10.0.16 [C:\\dotnet\\shared\\Microsoft.NETCore.App]\nMicrosoft.NETCore.App 11.0.1 [C:\\dotnet\\shared\\Microsoft.NETCore.App]",
        "net11.0"
    )]
    [TestCase(
        "Microsoft.NETCore.App 10.0.16 [C:\\dotnet\\shared\\Microsoft.NETCore.App]\nMicrosoft.AspNetCore.App 11.0.1 [C:\\dotnet\\shared\\Microsoft.AspNetCore.App]\nMicrosoft.WindowsDesktop.App 11.0.1 [C:\\dotnet\\shared\\Microsoft.WindowsDesktop.App]",
        "net10.0"
    )]
    [TestCase(
        "Microsoft.NETCore.App 10.0.16 [C:\\dotnet\\shared\\Microsoft.NETCore.App]\nMicrosoft.NETCore.App 11.0.0-preview.1 [C:\\dotnet\\shared\\Microsoft.NETCore.App]",
        "net10.0"
    )]
    public void SelectsNewestBundledFrameworkWithMatchingStableRuntime(
        string runtimes,
        string expectedFramework
    )
    {
        string framework = MuLangLanguageServerLauncher.SelectFramework(
            [ "net10.0", "net11.0" ],
            runtimes
        );

        Assert.That(framework, Is.EqualTo(expectedFramework));
    }

    [TestCase("")]
    [TestCase("Microsoft.NETCore.App 9.0.23 [C:\\dotnet\\shared\\Microsoft.NETCore.App]")]
    [TestCase("Microsoft.NETCore.App 12.0.1 [C:\\dotnet\\shared\\Microsoft.NETCore.App]")]
    [TestCase("Microsoft.NETCore.App 11.0.0-preview.1 [C:\\dotnet\\shared\\Microsoft.NETCore.App]")]
    public void ReportsMissingCompatibleStableRuntime(string runtimes)
    {
        Assert.That(
            () => MuLangLanguageServerLauncher.SelectFramework(
                [ "net10.0", "net11.0" ],
                runtimes
            ),
            Throws.InvalidOperationException.With.Message.Contains("net10.0, net11.0")
        );
    }

    [Test]
    public void DoesNotSelectAnUnbundledFramework()
    {
        string framework = MuLangLanguageServerLauncher.SelectFramework(
            [ "net10.0" ],
            "Microsoft.NETCore.App 10.0.16 [C:\\dotnet\\shared\\Microsoft.NETCore.App]\nMicrosoft.NETCore.App 11.0.1 [C:\\dotnet\\shared\\Microsoft.NETCore.App]"
        );

        Assert.That(framework, Is.EqualTo("net10.0"));
    }
}
