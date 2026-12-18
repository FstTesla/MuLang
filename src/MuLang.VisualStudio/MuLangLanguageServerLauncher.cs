using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace MuLang.VisualStudio;

internal static class MuLangLanguageServerLauncher
{
    internal static async Task<ProcessStartInfo> CreateStartInfoAsync(
        string extensionDirectory,
        string? solutionRoot,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        DirectoryInfo serverDirectory = new (
            Path.Combine(extensionDirectory, "LanguageServer")
        );
        string[] frameworks = serverDirectory.EnumerateDirectories("net*")
            .Select(static directory => directory.Name)
            .ToArray();
        string dotnetPath = GetDotNetPath();
        using Process probe = new ()
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = dotnetPath,
                Arguments = "--list-runtimes",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            },
        };

        if (!probe.Start())
        {
            throw new InvalidOperationException(
                "The installed .NET runtimes could not be detected."
            );
        }

        Task<string> outputTask = probe.StandardOutput.ReadToEndAsync();
        Task<string> errorTask = probe.StandardError.ReadToEndAsync();
        string output = await outputTask.ConfigureAwait(false);
        string error = await errorTask.ConfigureAwait(false);
        probe.WaitForExit();
        cancellationToken.ThrowIfCancellationRequested();

        if (probe.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"The installed .NET runtimes could not be detected: {error}"
            );
        }

        string framework = SelectFramework(frameworks, output);
        string serverPath = Path.Combine(
            serverDirectory.FullName,
            framework,
            "MuLang.LanguageServer.dll"
        );

        if (!File.Exists(serverPath))
        {
            throw new FileNotFoundException(
                "The bundled MuLang language server was not found.",
                serverPath
            );
        }

        return new ProcessStartInfo
        {
            FileName = dotnetPath,
            Arguments = solutionRoot is null
                ? $"\"{serverPath}\" --visual-studio"
                : $"\"{serverPath}\" --visual-studio --workspace-root={solutionRoot}",
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = false,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
    }

    internal static string SelectFramework(
        IReadOnlyCollection<string> frameworks,
        string runtimeList
    )
    {
        Version[] runtimes = runtimeList.Split(
                [ '\r', '\n' ],
                StringSplitOptions.RemoveEmptyEntries
            )
            .Select(static line => line.Split(
                [ ' ' ],
                StringSplitOptions.RemoveEmptyEntries
            ))
            .Where(static parts =>
                parts.Length >= 2 &&
                parts[0] == "Microsoft.NETCore.App"
            )
            .Select(static parts =>
                Version.TryParse(parts[1], out Version? version) ? version : null
            )
            .OfType<Version>()
            .ToArray();

        foreach (
            string framework in frameworks.OrderByDescending(
                static framework => Version.Parse(framework.Substring(3))
            )
        )
        {
            Version target = Version.Parse(framework.Substring(3));

            if (runtimes.Any(runtime =>
                runtime.Major == target.Major &&
                runtime.Minor >= target.Minor
            ))
            {
                return framework;
            }
        }

        throw new InvalidOperationException(
            $"MuLang requires a stable .NET runtime matching one of the bundled targets: {string.Join(", ", frameworks)}. Install a matching runtime for the selected .NET host."
        );
    }

    private static string GetDotNetPath()
    {
        string architecture = RuntimeInformation.ProcessArchitecture
            .ToString()
            .ToUpperInvariant();
        string defaultRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "dotnet"
        );
        string architectureRoot =
            RuntimeInformation.OSArchitecture == Architecture.Arm64 &&
            RuntimeInformation.ProcessArchitecture == Architecture.X64
                ? Path.Combine(defaultRoot, "x64")
                : defaultRoot;
        IEnumerable<string?> roots = new string?[]
            {
                Environment.GetEnvironmentVariable($"DOTNET_ROOT_{architecture}"),
                Environment.GetEnvironmentVariable("DOTNET_ROOT"),
                architectureRoot,
            }
            .Concat(
                (Environment.GetEnvironmentVariable("PATH") ?? "")
                    .Split(Path.PathSeparator)
            );

        foreach (string? root in roots)
        {
            if (root is null)
            {
                continue;
            }

            string directory = root.Trim().Trim('"');

            if (directory.Length == 0)
            {
                continue;
            }

            string path = Path.Combine(directory, "dotnet.exe");

            if (File.Exists(path))
            {
                return path;
            }
        }

        throw new FileNotFoundException(
            "The .NET host was not found. Install a .NET 10 or .NET 11 runtime, or configure DOTNET_ROOT or PATH to point to its installation."
        );
    }
}
