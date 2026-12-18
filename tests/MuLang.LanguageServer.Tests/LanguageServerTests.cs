using MuLang.Compiler;
using MuLang.Core;
using MuLang.Core.Diagnostics;
using MuLang.Core.Text;
using MuLang.Core.Types;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MuLang.LanguageServer.Tests;

public sealed class LanguageServerTests
{
    [TestCase("{}")]
    [TestCase("""{"profile":"latest"}""")]
    [TestCase("""{"profile":"1.3"}""")]
    [TestCase("""{"profile":{"base":"1.3"}}""")]
    [TestCase("""{"profile":{"base":"1.2","languageVersion":"1.3"}}""")]
    public void AnalyzesVersionOneThreeWorkspaceConfigurations(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        WorkspaceConfiguration configuration =
            WorkspaceConfigurationParser.Parse(document.RootElement);
        AnalysisResult result = MuLangCompiler.Analyze(
            """
            func create(): Item { return { value = 42 }; }
            type Item { value: int }
            var item = create();
            """,
            configuration.Environment,
            configuration.CompilationMode,
            new MuLangCompilationOptions
            {
                Profile = configuration.Profile,
            }
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(configuration.Profile.LanguageVersion, Is.EqualTo(LanguageVersion.Version1_3));
            Assert.That(result.Diagnostics.HasErrors, Is.False);
        }
    }

    [TestCase("latest", "mutable", false)]
    [TestCase("latest", "readOnly", true)]
    [TestCase("1.2", "readOnly", false)]
    [TestCase("1.1", "readOnly", false)]
    [TestCase("1", "readOnly", false)]
    public void AppliesLocalDefaultOnlyInVersionOneThree(string version, string mutability, bool hasErrors)
    {
        using JsonDocument document = JsonDocument.Parse(
            $$$"""{"profile":{"base":"{{{version}}}","defaultLocalsMutability":"{{{mutability}}}"}}"""
        );
        WorkspaceConfiguration configuration = WorkspaceConfigurationParser.Parse(document.RootElement);
        AnalysisResult result = MuLangCompiler.Analyze(
            "var value = 1; value = 2;",
            configuration.Environment,
            configuration.CompilationMode,
            new MuLangCompilationOptions { Profile = configuration.Profile }
        );

        Assert.That(result.Diagnostics.HasErrors, Is.EqualTo(hasErrors));
    }

    [Test]
    public void ExplicitModifiersOverrideWorkspaceLocalDefaultsWithoutChangingParameters()
    {
        using JsonDocument document = JsonDocument.Parse(
            """{"profile":{"defaultLocalsMutability":"readOnly"}}"""
        );
        WorkspaceConfiguration configuration = WorkspaceConfigurationParser.Parse(document.RootElement);
        AnalysisResult valid = Analyze(
            """
            func update(value%: int): int { value = value + 1; return value; }
            var value% = 1;
            value = update(value);
            """
        );
        AnalysisResult invalid = Analyze("func update(value: int): int { value = 2; return value; }");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(valid.Diagnostics.HasErrors, Is.False);
            Assert.That(invalid.Diagnostics.HasErrors, Is.True);
        }

        AnalysisResult Analyze(string source) => MuLangCompiler.Analyze(
            source,
            configuration.Environment,
            configuration.CompilationMode,
            new MuLangCompilationOptions { Profile = configuration.Profile }
        );
    }

    [TestCase("""{"id":"g","name":"g","type":"int"}""", false)]
    [TestCase("""{"id":"g","name":"g","type":"int","isMutable":false}""", false)]
    [TestCase("""{"id":"g","name":"g","type":"int","isMutable":true}""", true)]
    public void AppliesWorkspaceGlobalBindingCapability(string global, bool isMutable)
    {
        using JsonDocument document = JsonDocument.Parse($$$"""{"environment":{"globals":[{{{global}}}]}}""");
        WorkspaceConfiguration configuration = WorkspaceConfigurationParser.Parse(document.RootElement);
        AnalysisResult result = MuLangCompiler.Analyze(
            "g = 2;",
            configuration.Environment,
            configuration.CompilationMode,
            new MuLangCompilationOptions { Profile = configuration.Profile }
        );

        Assert.That(result.Diagnostics.HasErrors, Is.EqualTo(!isMutable));
    }

    [TestCase("1")]
    [TestCase("1.1")]
    [TestCase("1.2")]
    public void DiagnosesUnusedMutableGlobalInOlderWorkspaceTargets(string version)
    {
        string json = $$$"""
                         {"configuration":{"profile":"{{{version}}}","environment":{"globals":[
                           {"id":"g","name":"g","type":"int","isMutable":true}
                         ]}
                         }}
                         """;
        (WorkspaceConfigurationSet? configuration, Diagnostic? diagnostic) =
            WorkspaceConfigurationValidation.Validate(json);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(configuration, Is.Null);
            Assert.That(diagnostic, Is.Not.Null);
            Assert.That(diagnostic!.Code, Is.EqualTo("MULCFG002"));
        }
    }

    [Test]
    public void ParsesCompleteWorkspaceConfiguration()
    {
        using JsonDocument document = JsonDocument.Parse(
            """
            {
              "compilationMode": "expression",
              "expectedResultType": "int",
              "profile": {
                "base": "1.2",
                "userDefinedFunctions": "disabled",
                "loops": ["while"],
                "mutations": [],
                "shadowing": ["nestedScopes"]
              },
              "environment": {
                "types": [
                  {
                    "id": "node",
                    "name": "Node",
                    "properties": [
                      {
                        "name": "next",
                        "type": {
                          "kind": "nullable",
                          "underlyingType": "Node"
                        }
                      }
                    ]
                  }
                ],
                "globals": [
                  {
                    "id": "root",
                    "name": "root",
                    "type": "Node"
                  }
                ],
                "functions": [
                  {
                    "id": "getRoot",
                    "name": "getRoot",
                    "parameters": [],
                    "returnType": "Node"
                  }
                ]
              }
            }
            """
        );

        WorkspaceConfiguration configuration =
            WorkspaceConfigurationParser.Parse(document.RootElement);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                configuration.CompilationMode,
                Is.EqualTo(CompilationMode.Expression)
            );
            Assert.That(configuration.ExpectedResultType, Is.SameAs(TypeSymbols.Int));
            Assert.That(
                configuration.Profile.UserDefinedFunctions,
                Is.EqualTo(UserDefinedFunctionsFeature.Disabled)
            );
            Assert.That(configuration.Profile.Loops, Is.EqualTo(LoopFeatures.While));
            Assert.That(configuration.Profile.Mutations, Is.EqualTo(MutationFeatures.None));
            Assert.That(
                configuration.Profile.Shadowing,
                Is.EqualTo(ShadowingPolicy.NestedScopes)
            );
            Assert.That(configuration.Environment.Types, Has.Count.EqualTo(1));
            Assert.That(configuration.Environment.Globals, Has.Count.EqualTo(1));
            Assert.That(configuration.Environment.Functions, Has.Count.EqualTo(1));
        }
    }

    [Test]
    public void ResolvesOrderedGlobConfigurationOverrides()
    {
        using JsonDocument document = JsonDocument.Parse(
            """
            {
              "$schema": "docs/schemas/mulang.config.schema.json",
              "configuration": {
                "compilationMode": "program"
              },
              "overrides": [
                {
                  "includes": [
                    "**/*.mu"
                  ],
                  "excludes": [
                    "generated/**"
                  ],
                  "configuration": {
                    "compilationMode": "expression",
                    "expectedResultType": "int"
                  }
                },
                {
                  "includes": [
                    "special/*.mu",
                    "tests/?ingle.mu"
                  ],
                  "configuration": {
                    "compilationMode": "program"
                  }
                }
              ]
            }
            """
        );

        WorkspaceConfigurationSet configuration =
            WorkspaceConfigurationSetParser.Parse(document.RootElement);
        WorkspaceConfigurationStore store = new ();
        store.Initialize([ "file:///workspace" ]);
        store.Set("file:///workspace", configuration);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                store
                    .Get("file:///workspace/source/main.mu")
                    .CompilationMode,
                Is.EqualTo(CompilationMode.Expression)
            );
            Assert.That(
                store
                    .Get("file:///workspace/generated/main.mu")
                    .CompilationMode,
                Is.EqualTo(CompilationMode.Program)
            );
            Assert.That(
                store
                    .Get("file:///workspace/special/main.mu")
                    .CompilationMode,
                Is.EqualTo(CompilationMode.Program)
            );
            Assert.That(
                store
                    .Get("file:///workspace/tests/single.mu")
                    .CompilationMode,
                Is.EqualTo(CompilationMode.Program)
            );
            Assert.That(
                store
                    .Get("file:///workspace/source/main.mu")
                    .ExpectedResultType,
                Is.SameAs(TypeSymbols.Int)
            );
        }
    }

    [Test]
    public void MergesHierarchicalConfigurationFiles()
    {
        using JsonDocument rootDocument = JsonDocument.Parse(
            """
            {
              "configuration": {
                "compilationMode": "expression",
                "expectedResultType": "int"
              },
              "overrides": [
                {
                  "includes": [
                    "nested/programs/*.mu"
                  ],
                  "configuration": {
                    "compilationMode": "program"
                  }
                }
              ]
            }
            """
        );
        using JsonDocument nestedDocument = JsonDocument.Parse(
            """
            {
              "overrides": [
                {
                  "includes": [
                    "expressions/*.mu"
                  ],
                  "configuration": {
                    "compilationMode": "expression",
                    "expectedResultType": "bool"
                  }
                }
              ]
            }
            """
        );
        using JsonDocument replacedDocument = JsonDocument.Parse(
            """
            {
              "configuration": {
                "compilationMode": "program"
              }
            }
            """
        );
        WorkspaceConfigurationStore store = new ();
        store.Initialize([ "file:///workspace" ]);
        store.SetConfigurationFile(
            "file:///workspace/mulang.config.json",
            WorkspaceConfigurationSetParser.Parse(rootDocument.RootElement)
        );
        store.SetConfigurationFile(
            "file:///workspace/nested/mulang.config.json",
            WorkspaceConfigurationSetParser.Parse(nestedDocument.RootElement)
        );
        store.SetConfigurationFile(
            "file:///workspace/nested/replaced/mulang.config.json",
            WorkspaceConfigurationSetParser.Parse(replacedDocument.RootElement)
        );

        WorkspaceConfiguration root = store.Get(
            "file:///workspace/main.mu"
        );
        WorkspaceConfiguration inherited = store.Get(
            "file:///workspace/nested/main.mu"
        );
        WorkspaceConfiguration rootOverride = store.Get(
            "file:///workspace/nested/programs/main.mu"
        );
        WorkspaceConfiguration nestedOverride = store.Get(
            "file:///workspace/nested/expressions/condition.mu"
        );
        WorkspaceConfiguration replaced = store.Get(
            "file:///workspace/nested/replaced/main.mu"
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(root.CompilationMode, Is.EqualTo(CompilationMode.Expression));
            Assert.That(root.ExpectedResultType, Is.SameAs(TypeSymbols.Int));
            Assert.That(
                inherited.CompilationMode,
                Is.EqualTo(CompilationMode.Expression)
            );
            Assert.That(
                inherited.ExpectedResultType,
                Is.SameAs(TypeSymbols.Int)
            );
            Assert.That(
                rootOverride.CompilationMode,
                Is.EqualTo(CompilationMode.Program)
            );
            Assert.That(rootOverride.ExpectedResultType, Is.Null);
            Assert.That(
                nestedOverride.CompilationMode,
                Is.EqualTo(CompilationMode.Expression)
            );
            Assert.That(
                nestedOverride.ExpectedResultType,
                Is.SameAs(TypeSymbols.Bool)
            );
            Assert.That(
                replaced.CompilationMode,
                Is.EqualTo(CompilationMode.Program)
            );
            Assert.That(replaced.ExpectedResultType, Is.Null);
        }
    }

    [Test]
    public void RejectsLegacyWorkspaceConfigurationFormat()
    {
        using JsonDocument document = JsonDocument.Parse(
            """
            {
              "compilationMode": "expression"
            }
            """
        );

        Assert.That(
            () => WorkspaceConfigurationSetParser.Parse(document.RootElement),
            Throws.InstanceOf<FormatException>()
        );
    }

    [TestCase(
        """
        {
          "overrides": [
            {
              "include": "**/*.mu",
              "configuration": {}
            }
          ]
        }
        """
    )]
    [TestCase(
        """
        {
          "overrides": [
            {
              "includes": "**/*.mu",
              "configuration": {}
            }
          ]
        }
        """
    )]
    public void RejectsSingularOrScalarGlobProperties(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);

        Assert.That(
            () => WorkspaceConfigurationSetParser.Parse(document.RootElement),
            Throws.InstanceOf<FormatException>()
        );
    }

    [TestCase("null", "null")]
    [TestCase("{\"$schema\":42}", "42")]
    [TestCase("{\"configuration\":null}", "null")]
    [TestCase("{\"overrides\":{}}", "{}")]
    [TestCase("{\"configuration\":{\"compilationMode\":\"invalid\"}}", "\"invalid\"")]
    [TestCase("{\"configuration\":{\"compilationMode\":\"1\"}}", "\"1\"")]
    [TestCase("{\"configuration\":{\"compilationMode\":\"Program\"}}", "\"Program\"")]
    [TestCase("{\"configuration\":{\"unexpected\":true}}", "true")]
    [TestCase(
        """{"configuration":{"profile":{"defaultLocalsMutability":"readonly"}}}""",
        "\"readonly\""
    )]
    [TestCase(
        """{"configuration":{"profile":{"defaultLocalsMutability":1}}}""",
        "1"
    )]
    [TestCase(
        """{"configuration":{"environment":{"globals":[{"id":"g","name":"g","type":"int","isMutable":"false"}]}}}""",
        "\"false\""
    )]
    [TestCase(
        """{"configuration":{"environment":{"globals":[{"id":"g","name":"g","type":"int","isReadOnly":true}]}}}""",
        "true"
    )]
    [TestCase(
        "{\"$schema\":\"\U0001F600\",\"configuration\":{\"profile\":\"invalid\"}}",
        "\"invalid\""
    )]
    [TestCase("{\"configuration\":{\"expectedResultType\":\"Missing\"}}", "\"Missing\"")]
    [TestCase(
        "{\"overrides\":[{\"includes\":[\"../*.mu\"],\"configuration\":{}}]}",
        "\"../*.mu\""
    )]
    [TestCase(
        "{\"overrides\":[{\"includes\":[\"*.mu\"],\"configuration\":{\"environment\":{\"globals\":[{\"id\":\"g\",\"name\":\"g\",\"type\":42}]}}}]}",
        "42"
    )]
    public void LocatesConfigurationValidationWarnings(string json, string invalidText)
    {
        (WorkspaceConfigurationSet? configuration, Diagnostic? diagnostic) =
            WorkspaceConfigurationValidation.Validate(json);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(configuration, Is.Null);
            Assert.That(diagnostic, Is.Not.Null);
            Assert.That(diagnostic!.Code, Is.EqualTo("MULCFG002"));
            Assert.That(
                SourceText.From(json).GetText(diagnostic.Span),
                Is.EqualTo(invalidText)
            );
        }
    }

    [Test]
    public async Task ValidatesConfigurationBuffersWithoutCompilingOrApplyingThem()
    {
        string workspace = Path.Combine(
            Path.GetTempPath(),
            $"MuLang.LanguageServer.Tests-{Guid.NewGuid():N}"
        );
        Directory.CreateDirectory(workspace);

        try
        {
            string configurationFile = Path.Combine(
                workspace,
                WorkspaceConfigurationFile.FileName
            );
            string configurationUri = new Uri(configurationFile).AbsoluteUri;
            string documentUri = new Uri(Path.Combine(workspace, "test.mu")).AbsoluteUri;
            string workspaceUri = new Uri(
                $"{workspace}{Path.DirectorySeparatorChar}"
            ).AbsoluteUri;
            await File.WriteAllTextAsync(
                configurationFile,
                """{"configuration":{"compilationMode":"expression"}}"""
            );
            const string malformedJson = """
                                         {
                                           "$schema": "😀", "configuration": !
                                         }
                                         """;
            IReadOnlyList<JsonElement> output = await RunServerAsync(
                true,
                JsonSerializer.Serialize(
                    new
                    {
                        jsonrpc = "2.0",
                        id = 1,
                        method = "initialize",
                        @params = new { rootUri = workspaceUri },
                    }
                ),
                CreateOpenDocumentMessage(documentUri, "1"),
                CreateOpenDocumentMessage(
                    configurationUri,
                    """{"configuration":{"compilationMode":"invalid"}}"""
                ),
                CreateChangeDocumentMessage(configurationUri, 2, malformedJson),
                CreateChangeDocumentMessage(documentUri, 2, "2"),
                CreateChangeDocumentMessage(
                    configurationUri,
                    3,
                    """{"configuration":{"compilationMode":"program"}}"""
                ),
                CreateChangeDocumentMessage(documentUri, 3, "3"),
                JsonSerializer.Serialize(
                    new
                    {
                        jsonrpc = "2.0",
                        id = 3,
                        method = "textDocument/semanticTokens/full",
                        @params = new { textDocument = new { uri = configurationUri } },
                    }
                ),
                JsonSerializer.Serialize(
                    new
                    {
                        jsonrpc = "2.0",
                        method = "textDocument/didClose",
                        @params = new { textDocument = new { uri = configurationUri } },
                    }
                ),
                """{"jsonrpc":"2.0","method":"shutdown","id":99}""",
                """{"jsonrpc":"2.0","method":"exit"}"""
            );
            JsonElement[] diagnostics =
            [
                .. output
                    .Where(
                        static message =>
                            message.TryGetProperty("method", out JsonElement method) &&
                            method.GetString() == "textDocument/publishDiagnostics"
                    )
                    .Select(static message => message.GetProperty("params")),
            ];
            JsonElement[] configurationDiagnostics =
            [
                .. diagnostics
                    .Where(
                        message => message.GetProperty("uri").GetString() == configurationUri
                    ),
            ];
            JsonElement syntaxError = configurationDiagnostics[1]
                .GetProperty("diagnostics")[0];

            using (Assert.EnterMultipleScope())
            {
                Assert.That(configurationDiagnostics, Has.Length.EqualTo(4));
                Assert.That(
                    configurationDiagnostics[0].GetProperty("diagnostics")[0]
                        .GetProperty("code")
                        .GetString(),
                    Is.EqualTo("MULCFG002")
                );
                Assert.That(
                    configurationDiagnostics[0].GetProperty("diagnostics")[0]
                        .GetProperty("severity")
                        .GetInt32(),
                    Is.EqualTo(2)
                );
                Assert.That(syntaxError.GetProperty("severity").GetInt32(), Is.EqualTo(1));
                Assert.That(syntaxError.GetProperty("code").GetString(), Is.EqualTo("MULCFG001"));
                Assert.That(
                    syntaxError.GetProperty("range")
                        .GetProperty("start")
                        .GetProperty("line")
                        .GetInt32(),
                    Is.EqualTo(1)
                );
                Assert.That(
                    syntaxError.GetProperty("range")
                        .GetProperty("start")
                        .GetProperty("character")
                        .GetInt32(),
                    Is.EqualTo(malformedJson.IndexOf('!') - malformedJson.IndexOf('\n') - 1)
                );
                Assert.That(
                    configurationDiagnostics.Take(3)
                        .Select(static diagnostic => diagnostic.GetProperty("version").GetInt32()),
                    Is.EqualTo([ 1, 2, 3 ])
                );
                Assert.That(
                    configurationDiagnostics.Skip(2)
                        .Select(static diagnostic => diagnostic.GetProperty("diagnostics").GetArrayLength()),
                    Has.All.Zero
                );
                Assert.That(
                    diagnostics.Where(
                            diagnostic => diagnostic.GetProperty("uri").GetString() == documentUri
                        )
                        .Select(static diagnostic => diagnostic.GetProperty("diagnostics").GetArrayLength()),
                    Has.All.Zero
                );
                Assert.That(
                    output.Single(
                            static message =>
                                message.TryGetProperty("id", out JsonElement id) &&
                                id.GetInt32() == 3
                        )
                        .GetProperty("result")
                        .GetProperty("data")
                        .GetArrayLength(),
                    Is.Zero
                );
                Assert.That(
                    output.Any(
                        static message =>
                            message.TryGetProperty("method", out JsonElement method) &&
                            method.GetString() == "window/showMessage"
                    ),
                    Is.False
                );
            }
        }
        finally
        {
            Directory.Delete(workspace, true);
        }
    }

    [Test]
    public async Task RetainsConfigurationAndClearsFileWarningsAfterRecoveryOrDeletion()
    {
        string workspace = Path.Combine(
            Path.GetTempPath(),
            $"MuLang.LanguageServer.Tests-{Guid.NewGuid():N}"
        );
        Directory.CreateDirectory(workspace);
        using CancellationTokenSource cancellation = new (TimeSpan.FromSeconds(15));
        Pipe inputPipe = new ();
        Pipe outputPipe = new ();
        await using Stream input = inputPipe.Reader.AsStream();
        await using Stream inputWriter = inputPipe.Writer.AsStream();
        await using Stream output = outputPipe.Reader.AsStream();
        await using Stream outputWriter = outputPipe.Writer.AsStream();
        LanguageServer server = new (input, outputWriter, true);
        Task<int> serverTask = server.RunAsync(cancellation.Token);

        try
        {
            string configurationFile = Path.Combine(workspace, WorkspaceConfigurationFile.FileName);
            string configurationUri = new Uri(configurationFile).AbsoluteUri;
            string documentUri = new Uri(Path.Combine(workspace, "test.mu")).AbsoluteUri;
            string workspaceUri = new Uri(
                $"{workspace}{Path.DirectorySeparatorChar}"
            ).AbsoluteUri;
            await File.WriteAllTextAsync(
                configurationFile,
                """{"configuration":{"compilationMode":"expression"}}"""
            );
            await WriteMessageAsync(
                inputWriter,
                JsonSerializer.Serialize(
                    new
                    {
                        jsonrpc = "2.0",
                        id = 1,
                        method = "initialize",
                        @params = new { rootUri = workspaceUri },
                    }
                )
            );
            await WriteMessageAsync(inputWriter, CreateOpenDocumentMessage(documentUri, "1"));
            Assert.That((await ReadDiagnosticsAsync(documentUri)).GetArrayLength(), Is.Zero);

            await File.WriteAllTextAsync(configurationFile, "{");
            await NotifyFileChangeAsync();
            JsonElement syntaxError = (await ReadDiagnosticsAsync(configurationUri))[0];
            Assert.That(syntaxError.GetProperty("code").GetString(), Is.EqualTo("MULCFG001"));
            Assert.That(syntaxError.GetProperty("severity").GetInt32(), Is.EqualTo(1));
            await WriteMessageAsync(
                inputWriter,
                CreateChangeDocumentMessage(documentUri, 2, "2")
            );
            Assert.That((await ReadDiagnosticsAsync(documentUri)).GetArrayLength(), Is.Zero);

            await WriteMessageAsync(
                inputWriter,
                CreateOpenDocumentMessage(configurationUri, "{}")
            );
            Assert.That((await ReadDiagnosticsAsync(configurationUri)).GetArrayLength(), Is.Zero);
            await File.WriteAllTextAsync(configurationFile, """{"configuration":{}}""");
            await NotifyConfigurationDocumentAsync("textDocument/didSave");
            Assert.That((await ReadDiagnosticsAsync(documentUri)).GetArrayLength(), Is.GreaterThan(0));
            await NotifyConfigurationDocumentAsync("textDocument/didClose");
            Assert.That((await ReadDiagnosticsAsync(configurationUri)).GetArrayLength(), Is.Zero);
            Assert.That((await ReadDiagnosticsAsync(documentUri)).GetArrayLength(), Is.GreaterThan(0));

            await File.WriteAllTextAsync(configurationFile, """{"unexpected":true}""");
            await NotifyFileChangeAsync();
            Assert.That(
                (await ReadDiagnosticsAsync(configurationUri))[0].GetProperty("code").GetString(),
                Is.EqualTo("MULCFG002")
            );
            await WriteMessageAsync(
                inputWriter,
                CreateOpenDocumentMessage(configurationUri, "{}")
            );
            Assert.That((await ReadDiagnosticsAsync(configurationUri)).GetArrayLength(), Is.Zero);
            await NotifyConfigurationDocumentAsync("textDocument/didClose");
            Assert.That((await ReadDiagnosticsAsync(configurationUri)).GetArrayLength(), Is.Zero);
            Assert.That(
                (await ReadDiagnosticsAsync(configurationUri))[0].GetProperty("code").GetString(),
                Is.EqualTo("MULCFG002")
            );

            File.Delete(configurationFile);
            await NotifyFileChangeAsync();
            Assert.That((await ReadDiagnosticsAsync(configurationUri)).GetArrayLength(), Is.Zero);
            await WriteMessageAsync(inputWriter, """{"jsonrpc":"2.0","method":"shutdown","id":99}""");
            await WriteMessageAsync(inputWriter, """{"jsonrpc":"2.0","method":"exit"}""");
            Assert.That(await serverTask, Is.Zero);

            async Task<JsonElement> ReadDiagnosticsAsync(string uri)
            {
                while (true)
                {
                    using JsonDocument? message = await LspMessageReader.ReadAsync(
                        output,
                        cancellation.Token
                    );
                    Assert.That(message, Is.Not.Null);
                    JsonElement root = message!.RootElement;

                    if (
                        root.TryGetProperty("method", out JsonElement method) &&
                        method.GetString() == "textDocument/publishDiagnostics" &&
                        root.GetProperty("params").GetProperty("uri").GetString() == uri
                    )
                    {
                        return root.GetProperty("params").GetProperty("diagnostics").Clone();
                    }
                }
            }

            Task NotifyFileChangeAsync()
            {
                return WriteMessageAsync(
                    inputWriter,
                    JsonSerializer.Serialize(
                        new
                        {
                            jsonrpc = "2.0",
                            method = "workspace/didChangeWatchedFiles",
                            @params = new
                            {
                                changes = new[] { new { uri = configurationUri, type = 2 } },
                            },
                        }
                    )
                );
            }

            Task NotifyConfigurationDocumentAsync(string method)
            {
                return WriteMessageAsync(
                    inputWriter,
                    JsonSerializer.Serialize(
                        new
                        {
                            jsonrpc = "2.0",
                            method,
                            @params = new { textDocument = new { uri = configurationUri } },
                        }
                    )
                );
            }
        }
        finally
        {
            cancellation.Cancel();

            try
            {
                await serverTask;
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }

            Directory.Delete(workspace, true);
        }
    }

    [Test]
    public async Task ReloadsConfigurationAfterRemovingOverlappingWorkspaceFolder()
    {
        string workspace = Path.Combine(
            Path.GetTempPath(),
            $"MuLang.LanguageServer.Tests-{Guid.NewGuid():N}"
        );
        string nested = Path.Combine(workspace, "nested");
        Directory.CreateDirectory(nested);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(nested, WorkspaceConfigurationFile.FileName),
                """{"configuration":{"compilationMode":"expression"}}"""
            );
            string workspaceUri = new Uri(
                $"{workspace}{Path.DirectorySeparatorChar}"
            ).AbsoluteUri;
            string nestedUri = new Uri(
                $"{nested}{Path.DirectorySeparatorChar}"
            ).AbsoluteUri;
            string documentUri = new Uri(Path.Combine(nested, "test.mu")).AbsoluteUri;
            IReadOnlyList<JsonElement> output = await RunServerAsync(
                true,
                JsonSerializer.Serialize(
                    new
                    {
                        jsonrpc = "2.0",
                        id = 1,
                        method = "initialize",
                        @params = new
                        {
                            workspaceFolders = new[]
                            {
                                new { uri = workspaceUri, name = "workspace" },
                                new { uri = nestedUri, name = "nested" },
                            },
                        },
                    }
                ),
                CreateOpenDocumentMessage(documentUri, "1"),
                JsonSerializer.Serialize(
                    new
                    {
                        jsonrpc = "2.0",
                        method = "workspace/didChangeWorkspaceFolders",
                        @params = new
                        {
                            @event = new
                            {
                                removed = new[] { new { uri = nestedUri, name = "nested" } },
                            },
                        },
                    }
                ),
                """{"jsonrpc":"2.0","method":"shutdown","id":99}""",
                """{"jsonrpc":"2.0","method":"exit"}"""
            );
            int[] diagnosticCounts =
            [
                .. output
                    .Where(
                        static message =>
                            message.TryGetProperty("method", out JsonElement method) &&
                            method.GetString() == "textDocument/publishDiagnostics"
                    )
                    .Select(
                        static message => message.GetProperty("params")
                            .GetProperty("diagnostics")
                            .GetArrayLength()
                    ),
            ];

            Assert.That(diagnosticCounts, Is.EqualTo([ 0, 0 ]));
        }
        finally
        {
            Directory.Delete(workspace, true);
        }
    }

    [Test]
    public async Task AdvertisesFullSynchronizationAndUtf16Positions()
    {
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            """
            {"jsonrpc":"2.0","method":"shutdown","id":2}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement capabilities = output[0]
            .GetProperty("result")
            .GetProperty("capabilities");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                capabilities.GetProperty("positionEncoding").GetString(),
                Is.EqualTo("utf-16")
            );
            Assert.That(capabilities.GetProperty("hoverProvider").GetBoolean(), Is.True);
            Assert.That(
                capabilities
                    .GetProperty("documentHighlightProvider")
                    .GetBoolean(),
                Is.True
            );
            Assert.That(
                capabilities.GetProperty("definitionProvider").GetBoolean(),
                Is.True
            );
            Assert.That(
                capabilities.GetProperty("referencesProvider").GetBoolean(),
                Is.True
            );
            Assert.That(
                capabilities
                    .GetProperty("textDocumentSync")
                    .GetProperty("change")
                    .GetInt32(),
                Is.EqualTo(1)
            );
            Assert.That(
                capabilities
                    .GetProperty("semanticTokensProvider")
                    .GetProperty("legend")
                    .GetProperty("tokenTypes")
                    .EnumerateArray()
                    .Select(static token => token.GetString()),
                Is.EqualTo(
                    [ "type", "method", "parameter", "variable", "property", "label" ]
                )
            );
            Assert.That(
                capabilities
                    .GetProperty("workspace")
                    .GetProperty("workspaceFolders")
                    .GetProperty("supported")
                    .GetBoolean(),
                Is.True
            );
        }
    }

    [Test]
    public async Task AdvertisesVisualStudioSemanticClassifications()
    {
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            true,
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            """
            {"jsonrpc":"2.0","method":"shutdown","id":2}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement capabilities = output[0]
            .GetProperty("result")
            .GetProperty("capabilities");
        JsonElement legend = capabilities
            .GetProperty("semanticTokensProvider")
            .GetProperty("legend");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                capabilities.GetProperty("hoverProvider").GetBoolean(),
                Is.False
            );
            Assert.That(
                legend
                    .GetProperty("tokenTypes")
                    .EnumerateArray()
                    .Select(static token => token.GetString()),
                Is.EqualTo(
                    [
                        "class name",
                        "method name",
                        "parameter",
                        "variable",
                        "property name",
                        "label name",
                    ]
                )
            );
            Assert.That(
                legend.GetProperty("tokenModifiers").GetArrayLength(),
                Is.Zero
            );
        }
    }

    [TestCase("file:///first.muir")]
    [TestCase("file:///first.mu")]
    public async Task RegistersVisualStudioDocumentSymbolsOnceAfterFirstSourceDocumentOpens(string uri)
    {
        string source = uri.EndsWith(".muir", StringComparison.Ordinal)
            ? ReadMuIrFixture("v1", "complete.muir")
            : "func run(): void { var value = 1; }";
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            true,
            """
            {"jsonrpc":"2.0","id":10,"method":"initialize","params":{"capabilities":{"workspace":{"configuration":true},"textDocument":{"documentSymbol":{"dynamicRegistration":true}}}}}
            """,
            """{"jsonrpc":"2.0","method":"initialized","params":{}}""",
            """{"jsonrpc":"2.0","method":"workspace/didChangeConfiguration","params":{"settings":{}}}""",
            """{"jsonrpc":"2.0","id":1,"result":[{"configuration":{"compilationMode":"program"}}]}""",
            CreateOpenDocumentMessage("file:///mulang.config.json", "{}"),
            CreateMuIrRequest(11, "textDocument/documentSymbol", source, uri: uri),
            CreateOpenDocumentMessage(uri, source),
            """{"jsonrpc":"2.0","id":2,"result":null}""",
            CreateMuIrRequest(12, "textDocument/documentSymbol", source, uri: uri),
            CreateOpenDocumentMessage("file:///second.mu", "var second = 2;"),
            JsonSerializer.Serialize(
                new
                {
                    jsonrpc = "2.0",
                    method = "textDocument/didClose",
                    @params = new { textDocument = new { uri } },
                }
            ),
            CreateOpenDocumentMessage(uri, source),
            CreateMuIrRequest(13, "textDocument/documentSymbol", source, uri: uri),
            """{"jsonrpc":"2.0","method":"shutdown","id":99}""",
            """{"jsonrpc":"2.0","method":"exit"}"""
        );
        JsonElement registration = output.Single(
            static message =>
                message.TryGetProperty("method", out JsonElement method) &&
                method.GetString() == "client/registerCapability"
        );
        JsonElement options = registration.GetProperty("params").GetProperty("registrations")[0];
        List<JsonElement> messages = [ .. output ];
        int registrationIndex = messages.FindIndex(
            static message =>
                message.TryGetProperty("method", out JsonElement method) &&
                method.GetString() == "client/registerCapability"
        );
        int beforeOpenIndex = messages.FindIndex(
            static message =>
                message.TryGetProperty("id", out JsonElement id) &&
                id.GetInt32() == 11
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(MuIrResponse(output, 10).GetProperty("capabilities").GetProperty("documentSymbolProvider").GetBoolean(), Is.False);
            Assert.That(registrationIndex, Is.GreaterThan(beforeOpenIndex));
            Assert.That(registration.GetProperty("id").GetInt32(), Is.EqualTo(2));
            Assert.That(options.GetProperty("id").GetString(), Is.EqualTo("mulang.documentSymbol"));
            Assert.That(options.GetProperty("method").GetString(), Is.EqualTo("textDocument/documentSymbol"));
            Assert.That(options.GetProperty("registerOptions").GetProperty("documentSelector").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(MuIrResponse(output, 11).GetArrayLength(), Is.Zero);
            Assert.That(MuIrResponse(output, 12).GetArrayLength(), Is.GreaterThan(0));
            Assert.That(MuIrResponse(output, 13).GetArrayLength(), Is.EqualTo(MuIrResponse(output, 12).GetArrayLength()));
            Assert.That(
                output.Any(
                    static message =>
                        message.TryGetProperty("method", out JsonElement method) &&
                        method.GetString() == "window/showMessage"
                ),
                Is.False
            );
        }
    }

    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(false, false)]
    public async Task RetainsStaticDocumentSymbolsWithoutVisualStudioDynamicSupport(bool visualStudio, bool dynamicRegistration)
    {
        string initialize = JsonSerializer.Serialize(
            new
            {
                jsonrpc = "2.0",
                id = 10,
                method = "initialize",
                @params = new
                {
                    capabilities = new
                    {
                        textDocument = new
                        {
                            documentSymbol = new { dynamicRegistration },
                        },
                    },
                },
            }
        );
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            visualStudio,
            initialize,
            """{"jsonrpc":"2.0","method":"initialized","params":{}}""",
            CreateOpenDocumentMessage("file:///first.muir", ReadMuIrFixture("v1", "complete.muir")),
            CreateMuIrRequest(11, "textDocument/documentSymbol", "", uri: "file:///first.muir"),
            """{"jsonrpc":"2.0","method":"shutdown","id":99}""",
            """{"jsonrpc":"2.0","method":"exit"}"""
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(MuIrResponse(output, 10).GetProperty("capabilities").GetProperty("documentSymbolProvider").GetBoolean(), Is.True);
            Assert.That(MuIrResponse(output, 11).GetArrayLength(), Is.GreaterThan(0));
            Assert.That(
                output.Any(
                    static message =>
                        message.TryGetProperty("method", out JsonElement method) &&
                        method.GetString() == "client/registerCapability"
                ),
                Is.False
            );
        }
    }

    [TestCase("""{"jsonrpc":"2.0","id":2,"error":{"code":-32601,"message":"Unsupported registration"}}""", "Unsupported registration")]
    [TestCase("""{"jsonrpc":"2.0","id":2,"result":{}}""", "invalid result")]
    public async Task ReportsDocumentSymbolRegistrationFailureWithoutConsumingConfigurationResponse(string response, string error)
    {
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            true,
            """
            {"jsonrpc":"2.0","id":10,"method":"initialize","params":{"capabilities":{"workspace":{"configuration":true},"textDocument":{"documentSymbol":{"dynamicRegistration":true}}}}}
            """,
            """{"jsonrpc":"2.0","method":"initialized","params":{}}""",
            """{"jsonrpc":"2.0","method":"workspace/didChangeConfiguration","params":{"settings":{}}}""",
            CreateOpenDocumentMessage("file:///first.muir", ReadMuIrFixture("v1", "complete.muir")),
            response,
            """{"jsonrpc":"2.0","id":1,"result":[{"configuration":{"compilationMode":"expression"}}]}""",
            CreateOpenDocumentMessage("file:///second.mu", "1"),
            """{"jsonrpc":"2.0","method":"shutdown","id":99}""",
            """{"jsonrpc":"2.0","method":"exit"}"""
        );
        JsonElement notification = output.Single(
                static message =>
                    message.TryGetProperty("method", out JsonElement method) &&
                    method.GetString() == "window/showMessage"
            )
            .GetProperty("params");
        JsonElement diagnostics = output.Single(
                static message =>
                    message.TryGetProperty("method", out JsonElement method) &&
                    method.GetString() == "textDocument/publishDiagnostics"
            )
            .GetProperty("params");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(notification.GetProperty("type").GetInt32(), Is.EqualTo(1));
            Assert.That(notification.GetProperty("message").GetString(), Does.Contain(error));
            Assert.That(diagnostics.GetProperty("uri").GetString(), Is.EqualTo("file:///second.mu"));
            Assert.That(diagnostics.GetProperty("diagnostics").GetArrayLength(), Is.Zero);
            Assert.That(
                output.Count(
                    static message =>
                        message.TryGetProperty("method", out JsonElement method) &&
                        method.GetString() == "client/registerCapability"
                ),
                Is.EqualTo(1)
            );
        }
    }

    [Test]
    public async Task PublishesVersionedDiagnosticsUsingUtf16Characters()
    {
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            """
            {"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"file:///test.mu","languageId":"mulang","version":7,"text":"😀@"}}}
            """,
            """
            {"jsonrpc":"2.0","method":"shutdown","id":2}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement parameters = output[1].GetProperty("params");
        JsonElement diagnostics = parameters.GetProperty("diagnostics");
        JsonElement secondInvalidCharacter = diagnostics
            .EnumerateArray()
            .Single(
                static diagnostic =>
                    diagnostic.GetProperty("code").GetString() == "MUL1001" &&
                    diagnostic
                        .GetProperty("range")
                        .GetProperty("start")
                        .GetProperty("character")
                        .GetInt32() == 2
            );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(parameters.GetProperty("version").GetInt32(), Is.EqualTo(7));
            Assert.That(
                secondInvalidCharacter
                    .GetProperty("range")
                    .GetProperty("start")
                    .GetProperty("character")
                    .GetInt32(),
                Is.EqualTo(2)
            );
        }
    }

    [Test]
    public async Task ReanalyzesChangesAndClearsClosedDocuments()
    {
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            """
            {"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"file:///test.mulang","languageId":"mulang","version":1,"text":"@"}}}
            """,
            """
            {"jsonrpc":"2.0","method":"textDocument/didChange","params":{"textDocument":{"uri":"file:///test.mulang","version":2},"contentChanges":[{"text":"var value: int = 1;"}]}}
            """,
            """
            {"jsonrpc":"2.0","method":"textDocument/didClose","params":{"textDocument":{"uri":"file:///test.mulang"}}}
            """,
            """
            {"jsonrpc":"2.0","method":"shutdown","id":2}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                output[1]
                    .GetProperty("params")
                    .GetProperty("diagnostics")
                    .GetArrayLength(),
                Is.GreaterThan(0)
            );
            Assert.That(
                output[2]
                    .GetProperty("params")
                    .GetProperty("version")
                    .GetInt32(),
                Is.EqualTo(2)
            );
            Assert.That(
                output[2]
                    .GetProperty("params")
                    .GetProperty("diagnostics")
                    .GetArrayLength(),
                Is.EqualTo(0)
            );
            Assert.That(
                output[3]
                    .GetProperty("params")
                    .GetProperty("diagnostics")
                    .GetArrayLength(),
                Is.EqualTo(0)
            );
        }
    }

    [Test]
    public void MuIrThreeSupportsMutableParameterWritesAndGlobalStoreHover()
    {
        string source = ReadMuIrFixture("v2", "user-function-names.muir")
            .Replace("muir 2", "muir 3", StringComparison.Ordinal)
            .Replace("slot %0 parameter t0 readonly", "slot %0 parameter t0 mutable", StringComparison.Ordinal)
            .Replace("block bb0 region lr0 instructions 1 {", "block bb0 region lr0 instructions 3 {", StringComparison.Ordinal)
            .Replace(
                "term return 4 1 %1",
                "ins copy 4 1 %0 %1\n    ins store-global 5 1 \"global.counter\" %0\n    term return 6 1 %0",
                StringComparison.Ordinal
            );
        MuIrEditorDocument document = new (source, SourceText.From(source));
        int declaration = source.IndexOf("slot %0 parameter", StringComparison.Ordinal) + "slot ".Length;
        int write = source.IndexOf("ins copy 4 1 %0", StringComparison.Ordinal) + "ins copy 4 1 ".Length;
        int store = source.IndexOf("store-global", StringComparison.Ordinal);
        int read = source.IndexOf("\"global.counter\" %0", StringComparison.Ordinal) + "\"global.counter\" ".Length;
        int function = source.IndexOf("user \"user.double\"", StringComparison.Ordinal) + "user ".Length;

        Assert.That(document.Analysis.ReadResult.Success, Is.True);
        EditorHoverItem instruction = document.GetHover(store)!.Items.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(document.GetHover(declaration)!.Items.Single().Content, Is.EqualTo("value%: int"));
            Assert.That(document.GetHover(function)!.Items.Single().Content, Is.EqualTo("double(value%: int): int"));
            Assert.That(document.GetOccurrence(declaration)!.Modifiers.HasFlag(SemanticClassificationModifiers.ReadOnly), Is.False);
            Assert.That(document.GetOccurrence(write)!.Role, Is.EqualTo(SemanticOccurrenceRole.Write));
            Assert.That(document.GetOccurrence(read)!.Role, Is.EqualTo(SemanticOccurrenceRole.Read));
            Assert.That(document.GetOccurrence(read)!.Symbol, Is.EqualTo(document.GetOccurrence(declaration)!.Symbol));
            Assert.That(instruction.Content, Is.EqualTo("store-global"));
            Assert.That(instruction.Arguments.Select(static argument => argument.Name), Is.EqualTo([ "sourceSpan", "globalId", "source" ]));
            Assert.That(document.GetOccurrence(store), Is.Null);
        }
    }

    [TestCase("v3", "complete.muir", "get-item", new[] { "sourceSpan", "destination", "target", "key" })]
    [TestCase("v3", "complete.muir", "set-item", new[] { "sourceSpan", "target", "key", "value" })]
    [TestCase("v3", "complete.muir", "remove-item", new[] { "sourceSpan", "target", "key" })]
    [TestCase("v3", "complete.muir", "has-item", new[] { "sourceSpan", "destination", "target", "key" })]
    [TestCase("v3", "optional-access.muir", "length", new[] { "sourceSpan", "destination", "source" })]
    [TestCase("v2", "complete.muir", "get-property", new[] { "sourceSpan", "destination", "target", "name", "isOptional", "isArrayLength" })]
    public void MuIrItemInstructionsProvideQuickInfo(string version, string fileName, string opcode, string[] arguments)
    {
        string source = ReadMuIrFixture(version, fileName);
        MuIrEditorDocument document = new (source, SourceText.From(source));
        EditorHoverItem instruction = document.GetHover(source.IndexOf($"ins {opcode} ", StringComparison.Ordinal) + "ins ".Length)!
            .Items
            .Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(instruction.Content, Is.EqualTo(opcode));
            Assert.That(instruction.Arguments.Select(static argument => argument.Name), Is.EqualTo(arguments));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ReturnsHoverWithUtf16Ranges(bool useVisualStudioClassifications)
    {
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            useVisualStudioClassifications,
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"capabilities":{"textDocument":{"hover":{"contentFormat":["markdown","plaintext"]}}}}}
            """,
            """
            {"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"file:///test.mu","version":1,"text":"\"😀\";\r\n\"😀\"; var value$ = 1; value;"}}}
            """,
            """
            {"jsonrpc":"2.0","id":3,"method":"textDocument/hover","params":{"textDocument":{"uri":"file:///test.mu"},"position":{"line":1,"character":24}}}
            """,
            """
            {"jsonrpc":"2.0","id":2,"method":"shutdown"}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement hover = output.Single(
                static message =>
                    message.TryGetProperty("id", out JsonElement id) &&
                    id.GetInt32() == 3
            )
            .GetProperty("result");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                hover.GetProperty("contents").GetProperty("kind").GetString(),
                Is.EqualTo("markdown")
            );
            Assert.That(
                hover.GetProperty("contents").GetProperty("value").GetString(),
                Is.EqualTo("*(variable)* value$: int")
            );
            Assert.That(
                hover.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32(),
                Is.EqualTo(1)
            );
            Assert.That(
                hover.GetProperty("range").GetProperty("start").GetProperty("character").GetInt32(),
                Is.EqualTo(22)
            );
            Assert.That(
                hover.GetProperty("range").GetProperty("end").GetProperty("character").GetInt32(),
                Is.EqualTo(27)
            );
        }
    }

    [TestCase(false, "textDocument/hover")]
    [TestCase(true, "textDocument/hover")]
    [TestCase(true, "mulang/quickInfo")]
    public async Task ReturnsSymbolHoverOnDeclarationModifiers(
        bool useVisualStudioClassifications,
        string method
    )
    {
        const string source =
            "\"😀\"; var value$ = { count$? = 1 }; value.count;";
        int variable = source.IndexOf("value", StringComparison.Ordinal);
        int property = source.IndexOf("count", StringComparison.Ordinal);
        int variableModifier = variable + "value".Length;
        int propertyModifier = property + "count".Length;

        string Request(int id, int character) =>
            JsonSerializer.Serialize(
                new
                {
                    jsonrpc = "2.0",
                    id,
                    method,
                    @params = new
                    {
                        textDocument = new { uri = "file:///test.mu" },
                        position = new { line = 0, character },
                    },
                }
            );

        IReadOnlyList<JsonElement> output = await RunServerAsync(
            useVisualStudioClassifications,
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            CreateOpenDocumentMessage("file:///test.mu", source),
            Request(3, variable),
            Request(4, variableModifier),
            Request(5, property),
            Request(6, propertyModifier),
            Request(7, propertyModifier + 1),
            """
            {"jsonrpc":"2.0","id":2,"method":"shutdown"}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        IReadOnlyList<JsonElement> results =
        [
            .. output.Where(
                    static message =>
                        message.TryGetProperty("id", out JsonElement id) &&
                        id.GetInt32() is >= 3 and <= 7
                )
                .OrderBy(static message => message.GetProperty("id").GetInt32())
                .Select(static message => message.GetProperty("result")),
        ];
        string contentProperty = method == "mulang/quickInfo" ? "items" : "contents";

        using (Assert.EnterMultipleScope())
        {
            Assert.That(results, Has.Count.EqualTo(5));
            Assert.That(
                results[1].GetProperty(contentProperty).GetRawText(),
                Is.EqualTo(results[0].GetProperty(contentProperty).GetRawText())
            );
            Assert.That(
                results[3].GetProperty(contentProperty).GetRawText(),
                Is.EqualTo(results[2].GetProperty(contentProperty).GetRawText())
            );
            Assert.That(
                results[4].GetProperty(contentProperty).GetRawText(),
                Is.EqualTo(results[2].GetProperty(contentProperty).GetRawText())
            );

            foreach (
                (int index, int character) in new[]
                {
                    (1, variableModifier),
                    (3, propertyModifier),
                    (4, propertyModifier + 1),
                }
            )
            {
                JsonElement range = results[index].GetProperty("range");
                Assert.That(
                    range.GetProperty("start").GetProperty("character").GetInt32(),
                    Is.EqualTo(character)
                );
                Assert.That(
                    range.GetProperty("end").GetProperty("character").GetInt32(),
                    Is.EqualTo(character + 1)
                );
            }
        }
    }

    [Test]
    public async Task ReturnsClassifiedQuickInfoWithUtf16Ranges()
    {
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            true,
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            """
            {"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"file:///test.mu","version":1,"text":"\"😀\";\r\nvar value$ = 1; value;"}}}
            """,
            """
            {"jsonrpc":"2.0","id":3,"method":"mulang/quickInfo","params":{"textDocument":{"uri":"file:///test.mu"},"position":{"line":1,"character":17}}}
            """,
            """
            {"jsonrpc":"2.0","id":2,"method":"shutdown"}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement quickInfo = output.Single(
                static message =>
                    message.TryGetProperty("id", out JsonElement id) &&
                    id.GetInt32() == 3
            )
            .GetProperty("result");
        JsonElement item = quickInfo
            .GetProperty("items")
            .EnumerateArray()
            .Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                item.GetProperty("category").GetString(),
                Is.EqualTo("variable")
            );
            Assert.That(
                item.GetProperty("content").GetString(),
                Is.EqualTo("value$: int")
            );
            Assert.That(
                item.GetProperty("parts")
                    .EnumerateArray()
                    .Select(
                        static part => (
                            part.GetProperty("kind").GetString(),
                            part.GetProperty("text").GetString()
                        )
                    ),
                Is.EqualTo(
                    [
                        ("variable", "value"),
                        ("operator", "$"),
                        ("punctuation", ":"),
                        ("text", " "),
                        ("keyword", "int"),
                    ]
                )
            );
            Assert.That(
                quickInfo
                    .GetProperty("range")
                    .GetProperty("start")
                    .GetProperty("line")
                    .GetInt32(),
                Is.EqualTo(1)
            );
            Assert.That(
                quickInfo
                    .GetProperty("range")
                    .GetProperty("start")
                    .GetProperty("character")
                    .GetInt32(),
                Is.EqualTo(16)
            );
            Assert.That(
                quickInfo
                    .GetProperty("range")
                    .GetProperty("end")
                    .GetProperty("character")
                    .GetInt32(),
                Is.EqualTo(21)
            );
        }
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task PreservesMultilineHoverSignatures(
        bool useVisualStudioClassifications,
        bool markdown
    )
    {
        const string source =
            "var value = { first = { x = 1, y = \"two\" }, second = true };";
        const string signature =
            "value: {\n  first: {\n    x: int,\n    y: string\n  },\n  second: bool\n}";
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            useVisualStudioClassifications,
            markdown
                ? """
                  {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"capabilities":{"textDocument":{"hover":{"contentFormat":["markdown"]}}}}}
                  """
                : """
                  {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
                  """,
            CreateOpenDocumentMessage("file:///test.mu", source),
            """
            {"jsonrpc":"2.0","id":3,"method":"textDocument/hover","params":{"textDocument":{"uri":"file:///test.mu"},"position":{"line":0,"character":4}}}
            """,
            """
            {"jsonrpc":"2.0","id":4,"method":"mulang/quickInfo","params":{"textDocument":{"uri":"file:///test.mu"},"position":{"line":0,"character":4}}}
            """,
            """
            {"jsonrpc":"2.0","id":2,"method":"shutdown"}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement hover = output.Single(
                static message =>
                    message.TryGetProperty("id", out JsonElement id) &&
                    id.GetInt32() == 3
            )
            .GetProperty("result");
        JsonElement item = output.Single(
                static message =>
                    message.TryGetProperty("id", out JsonElement id) &&
                    id.GetInt32() == 4
            )
            .GetProperty("result")
            .GetProperty("items")
            .EnumerateArray()
            .Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                hover.GetProperty("contents").GetProperty("value").GetString(),
                Is.EqualTo(
                    markdown
                        ? $"*(variable)*\n```mulang\n{signature}\n```"
                        : $"[variable] {signature}"
                )
            );
            Assert.That(item.GetProperty("content").GetString(), Is.EqualTo(signature));
            Assert.That(
                string.Concat(
                    item.GetProperty("parts")
                        .EnumerateArray()
                        .Select(
                            static part => part.GetProperty("text").GetString()
                        )
                ),
                Is.EqualTo(signature)
            );
            Assert.That(
                item.GetProperty("parts")
                    .EnumerateArray()
                    .Where(
                        static part => part.GetProperty("kind").GetString() == "property"
                    )
                    .Select(static part => part.GetProperty("text").GetString()),
                Is.EqualTo([ "first", "x", "y", "second" ])
            );
        }
    }

    [Test]
    public async Task FormatsCategorizedMarkdownHover()
    {
        const string source =
            "var obj: object = { }; var key = \"name\"; " +
            "var missingValue = missing; var access = obj[key]; " +
            "var comparison = 1 > 2;";
        int missing = source.IndexOf(
            "missing;",
            StringComparison.Ordinal
        );
        int key = source.IndexOf(
            "obj[key]",
            StringComparison.Ordinal
        ) + "obj[".Length;
        int comparison = source.LastIndexOf(
            ">",
            StringComparison.Ordinal
        );

        static string HoverRequest(int id, int character) =>
            JsonSerializer.Serialize(
                new
                {
                    jsonrpc = "2.0",
                    id,
                    method = "textDocument/hover",
                    @params = new
                    {
                        textDocument = new { uri = "file:///test.mu" },
                        position = new { line = 0, character },
                    },
                }
            );

        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"capabilities":{"textDocument":{"hover":{"contentFormat":["markdown"]}}}}}
            """,
            CreateOpenDocumentMessage("file:///test.mu", source),
            HoverRequest(3, missing),
            HoverRequest(4, key),
            HoverRequest(5, comparison),
            """
            {"jsonrpc":"2.0","id":2,"method":"shutdown"}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        IReadOnlyList<string?> values =
        [
            .. output
                .Where(
                    static message =>
                        message.TryGetProperty(
                            "id",
                            out JsonElement id
                        ) &&
                        id.GetInt32() is 3 or 4 or 5
                )
                .OrderBy(
                    static message =>
                        message.GetProperty("id").GetInt32()
                )
                .Select(
                    static message =>
                        message
                            .GetProperty("result")
                            .GetProperty("contents")
                            .GetProperty("value")
                            .GetString()
                ),
        ];

        Assert.That(
            values,
            Is.EqualTo(
                [
                    "*(variable)* missing: ‹unresolved›",
                    "*(variable)* key: string",
                    "*(operator)* &gt;(int, int): bool",
                ]
            )
        );
    }

    [Test]
    public async Task RefreshesHoverAfterDocumentAndConfigurationChanges()
    {
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            """
            {"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"file:///test.mu","version":1,"text":"var value = 1; value;"}}}
            """,
            """
            {"jsonrpc":"2.0","id":3,"method":"textDocument/hover","params":{"textDocument":{"uri":"file:///test.mu"},"position":{"line":0,"character":15}}}
            """,
            """
            {"jsonrpc":"2.0","method":"textDocument/didChange","params":{"textDocument":{"uri":"file:///test.mu","version":2},"contentChanges":[{"text":"var value = \"text\"; value;"}]}}
            """,
            """
            {"jsonrpc":"2.0","id":4,"method":"textDocument/hover","params":{"textDocument":{"uri":"file:///test.mu"},"position":{"line":0,"character":20}}}
            """,
            """
            {"jsonrpc":"2.0","method":"workspace/didChangeConfiguration","params":{"settings":{"mulang":{"configuration":{"compilationMode":"expression","expectedResultType":"string","environment":{"globals":[{"id":"value","name":"value","type":"string"}]}}}}}}
            """,
            """
            {"jsonrpc":"2.0","method":"textDocument/didChange","params":{"textDocument":{"uri":"file:///test.mu","version":3},"contentChanges":[{"text":"value"}]}}
            """,
            """
            {"jsonrpc":"2.0","id":5,"method":"textDocument/hover","params":{"textDocument":{"uri":"file:///test.mu"},"position":{"line":0,"character":1}}}
            """,
            """
            {"jsonrpc":"2.0","method":"workspace/didChangeConfiguration","params":{"settings":{"mulang":{"configuration":{"compilationMode":"expression","environment":{"globals":[{"id":"value","name":"value","type":"int"}]}}}}}}
            """,
            """
            {"jsonrpc":"2.0","id":6,"method":"textDocument/hover","params":{"textDocument":{"uri":"file:///test.mu"},"position":{"line":0,"character":1}}}
            """,
            """
            {"jsonrpc":"2.0","method":"workspace/didChangeConfiguration","params":{"settings":{"mulang":{"configuration":{"compilationMode":"invalid"}}}}}
            """,
            """
            {"jsonrpc":"2.0","id":7,"method":"textDocument/hover","params":{"textDocument":{"uri":"file:///test.mu"},"position":{"line":0,"character":1}}}
            """,
            """
            {"jsonrpc":"2.0","id":2,"method":"shutdown"}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        IReadOnlyList<JsonElement> hovers =
        [
            .. output.Where(
                    static message =>
                        message.TryGetProperty("id", out JsonElement id) &&
                        id.GetInt32() >= 3
                )
                .Select(static message => message.GetProperty("result").GetProperty("contents")),
        ];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                hovers.Select(static hover => hover.GetProperty("kind").GetString()),
                Is.All.EqualTo("plaintext")
            );
            Assert.That(
                hovers.Select(static hover => hover.GetProperty("value").GetString()),
                Is.EqualTo(
                    [
                        "[variable] value: int",
                        "[variable] value: string",
                        "[variable] value: string",
                        "[variable] value: int",
                        "[variable] value: int",
                    ]
                )
            );
        }
    }

    [Test]
    public async Task ReturnsRecoveryHoverForDeclaredAndUnresolvedNames()
    {
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            """
            {"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"file:///test.mu","version":1,"text":"var value = missing;"}}}
            """,
            """
            {"jsonrpc":"2.0","id":3,"method":"textDocument/hover","params":{"textDocument":{"uri":"file:///test.mu"},"position":{"line":0,"character":5}}}
            """,
            """
            {"jsonrpc":"2.0","id":4,"method":"textDocument/hover","params":{"textDocument":{"uri":"file:///test.mu"},"position":{"line":0,"character":13}}}
            """,
            """
            {"jsonrpc":"2.0","id":5,"method":"mulang/quickInfo","params":{"textDocument":{"uri":"file:///test.mu"},"position":{"line":0,"character":13}}}
            """,
            """
            {"jsonrpc":"2.0","id":2,"method":"shutdown"}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement localHover = output.Single(
                static message =>
                    message.TryGetProperty("id", out JsonElement id) &&
                    id.GetInt32() == 3
            )
            .GetProperty("result");
        JsonElement missingHover = output.Single(
                static message =>
                    message.TryGetProperty("id", out JsonElement id) &&
                    id.GetInt32() == 4
            )
            .GetProperty("result");
        JsonElement quickInfo = output.Single(
                static message =>
                    message.TryGetProperty("id", out JsonElement id) &&
                    id.GetInt32() == 5
            )
            .GetProperty("result")
            .GetProperty("items")[0];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                localHover
                    .GetProperty("contents")
                    .GetProperty("value")
                    .GetString(),
                Is.EqualTo("[variable] value: ‹unresolved›")
            );
            Assert.That(
                missingHover
                    .GetProperty("contents")
                    .GetProperty("value")
                    .GetString(),
                Is.EqualTo("[variable] missing: ‹unresolved›")
            );
            Assert.That(quickInfo.GetProperty("content").GetString(), Is.EqualTo("missing: ‹unresolved›"));
            Assert.That(
                quickInfo.GetProperty("parts")
                    .EnumerateArray()
                    .Any(
                        static part => part.GetProperty("kind").GetString() == "text" &&
                            part.GetProperty("text").GetString() == "‹unresolved›"
                    ),
                Is.True
            );
        }
    }

    [Test]
    public async Task ReturnsLiteralFunctionPropertyAndDynamicKeyHovers()
    {
        const string source =
            "var obj: object = { }; var key = \"name\"; " +
            "var literal = 1; var call = missing(2); " +
            "var access = obj[key]; obj.dynamic;";

        static string HoverRequest(int id, int character) =>
            JsonSerializer.Serialize(
                new
                {
                    jsonrpc = "2.0",
                    id,
                    method = "textDocument/hover",
                    @params = new
                    {
                        textDocument = new { uri = "file:///test.mu" },
                        position = new { line = 0, character },
                    },
                }
            );

        int literal = source.IndexOf(
            "= 1",
            StringComparison.Ordinal
        ) + 2;
        int function = source.IndexOf(
            "missing",
            StringComparison.Ordinal
        );
        int argument = source.IndexOf(
            "(2)",
            StringComparison.Ordinal
        ) + 1;
        int key = source.IndexOf(
            "obj[key]",
            StringComparison.Ordinal
        ) + "obj[".Length;
        int property = source.LastIndexOf(
            "dynamic",
            StringComparison.Ordinal
        );
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            CreateOpenDocumentMessage("file:///test.mu", source),
            HoverRequest(3, literal),
            HoverRequest(4, function),
            HoverRequest(5, argument),
            HoverRequest(6, key),
            HoverRequest(7, property),
            """
            {"jsonrpc":"2.0","id":2,"method":"shutdown"}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        IReadOnlyList<string?> hovers =
        [
            .. output
                .Where(
                    static message =>
                        message.TryGetProperty(
                            "id",
                            out JsonElement id
                        ) &&
                        id.GetInt32() is >= 3 and <= 7
                )
                .OrderBy(
                    static message =>
                        message.GetProperty("id").GetInt32()
                )
                .Select(
                    static message =>
                        message
                            .GetProperty("result")
                            .GetProperty("contents")
                            .GetProperty("value")
                            .GetString()
                ),
        ];

        Assert.That(
            hovers,
            Is.EqualTo(
                [
                    "[literal] 1: int",
                    "[function] missing(...): ‹unresolved›",
                    "[literal] 2: int",
                    "[variable] key: string",
                    "[property] dynamic: unknown?",
                ]
            )
        );
    }

    [TestCase(0, 3)]
    [TestCase(0, 0)]
    [TestCase(0, 14)]
    [TestCase(0, 100)]
    [TestCase(0, int.MaxValue)]
    [TestCase(100, 0)]
    public async Task ReturnsNullHoverForNonSymbolsAndClosedDocuments(int line, int character)
    {
        string request = JsonSerializer.Serialize(
            new
            {
                jsonrpc = "2.0",
                id = 3,
                method = "textDocument/hover",
                @params = new
                {
                    textDocument = new { uri = "file:///test.mu" },
                    position = new { line, character },
                },
            }
        );
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            request,
            """
            {"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"file:///test.mu","version":1,"text":"var value = 1; missing;"}}}
            """,
            request.Replace("\"id\":3", "\"id\":4", StringComparison.Ordinal),
            """
            {"jsonrpc":"2.0","method":"textDocument/didClose","params":{"textDocument":{"uri":"file:///test.mu"}}}
            """,
            request.Replace("\"id\":3", "\"id\":5", StringComparison.Ordinal),
            """
            {"jsonrpc":"2.0","id":2,"method":"shutdown"}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );

        Assert.That(
            output.Where(
                    static message =>
                        message.TryGetProperty("id", out JsonElement id) &&
                        id.GetInt32() >= 3
                )
                .Select(static message => message.GetProperty("result").ValueKind),
            Is.All.EqualTo(JsonValueKind.Null)
        );
    }

    [TestCase(-1, 0)]
    [TestCase(0, -1)]
    public async Task RejectsNegativeHoverPositions(int line, int character)
    {
        string request = JsonSerializer.Serialize(
            new
            {
                jsonrpc = "2.0",
                id = 3,
                method = "textDocument/hover",
                @params = new
                {
                    textDocument = new { uri = "file:///test.mu" },
                    position = new { line, character },
                },
            }
        );
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            request,
            """
            {"jsonrpc":"2.0","id":2,"method":"shutdown"}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );

        Assert.That(
            output[0].GetProperty("error").GetProperty("code").GetInt32(),
            Is.EqualTo(-32602)
        );
    }

    [TestCase("""{}""")]
    [TestCase("""{"textDocument":{"uri":null},"position":{"line":0,"character":0}}""")]
    [TestCase("""{"textDocument":{"uri":"file:///test.mu"},"position":{"line":"0","character":0}}""")]
    [TestCase("""{"textDocument":{"uri":"file:///test.mu"},"position":{"line":0}}""")]
    public async Task RejectsMalformedHoverParameters(string parameters)
    {
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            $$"""
              {"jsonrpc":"2.0","id":3,"method":"textDocument/hover","params":{{parameters}}}
              """,
            """
            {"jsonrpc":"2.0","id":2,"method":"shutdown"}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );

        Assert.That(
            output[0].GetProperty("error").GetProperty("code").GetInt32(),
            Is.EqualTo(-32602)
        );
    }

    [Test]
    public async Task ReturnsSemanticDocumentHighlights()
    {
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            """
            {"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"file:///test.mu","version":1,"text":"var value = 1; value = 2; var copy = value;"}}}
            """,
            """
            {"jsonrpc":"2.0","id":3,"method":"textDocument/documentHighlight","params":{"textDocument":{"uri":"file:///test.mu"},"position":{"line":0,"character":5}}}
            """,
            """
            {"jsonrpc":"2.0","id":2,"method":"shutdown"}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement highlights = output.Single(
                static message =>
                    message.TryGetProperty("id", out JsonElement id) &&
                    id.GetInt32() == 3
            )
            .GetProperty("result");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                highlights.EnumerateArray()
                    .Select(
                        static highlight =>
                            highlight.GetProperty("kind").GetInt32()
                    ),
                Is.EqualTo([ 1, 3, 2 ])
            );
            Assert.That(
                highlights.EnumerateArray()
                    .Select(
                        static highlight =>
                            highlight
                                .GetProperty("range")
                                .GetProperty("start")
                                .GetProperty("character")
                                .GetInt32()
                    ),
                Is.EqualTo([ 4, 15, 37 ])
            );
        }
    }

    [Test]
    public async Task HighlightsOnlyTheResolvedProperty()
    {
        const string source =
            "type First { value: int }; type Second { value: int }; " +
            "var first: First = { value = 1 }; " +
            "var second: Second = { value = 2 }; " +
            "var a = first.value; var b = second.value;";
        string openDocument = CreateOpenDocumentMessage(
            "file:///test.mu",
            source
        );
        int firstAccess = source.IndexOf(
            "first.value",
            StringComparison.Ordinal
        ) + "first.".Length;
        string request = JsonSerializer.Serialize(
            new
            {
                jsonrpc = "2.0",
                id = 3,
                method = "textDocument/documentHighlight",
                @params = new
                {
                    textDocument = new { uri = "file:///test.mu" },
                    position = new { line = 0, character = firstAccess },
                },
            }
        );
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            openDocument,
            request,
            """
            {"jsonrpc":"2.0","id":2,"method":"shutdown"}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement highlights = output.Single(
                static message =>
                    message.TryGetProperty("id", out JsonElement id) &&
                    id.GetInt32() == 3
            )
            .GetProperty("result");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                highlights.EnumerateArray()
                    .Select(
                        static highlight => highlight.GetProperty("kind").GetInt32()
                    ),
                Is.EqualTo([ 1, 3, 2 ])
            );
            Assert.That(
                highlights.EnumerateArray()
                    .Select(
                        static highlight =>
                            highlight.GetProperty("range")
                                .GetProperty("start")
                                .GetProperty("character")
                                .GetInt32()
                    ),
                Is.EqualTo(
                    [
                        source.IndexOf("value", StringComparison.Ordinal),
                        source.IndexOf("value = 1", StringComparison.Ordinal),
                        firstAccess,
                    ]
                )
            );
        }
    }

    [Test]
    public async Task HighlightsIntrinsicTypesAndWellKnownErrorProperties()
    {
        const string source =
            "func run(): void { try { throw { message = \"failure\" }; } " +
            "catch (failure) { var text = failure.message; } } " +
            "var first: int = 1; var second: int = 2; var inferred = 3;";
        int intrinsicType = source.IndexOf(
            "int",
            StringComparison.Ordinal
        );
        int errorProperty = source.IndexOf(
            "message",
            StringComparison.Ordinal
        );

        static string HighlightRequest(int id, int character) =>
            JsonSerializer.Serialize(
                new
                {
                    jsonrpc = "2.0",
                    id,
                    method = "textDocument/documentHighlight",
                    @params = new
                    {
                        textDocument = new { uri = "file:///test.mu" },
                        position = new { line = 0, character },
                    },
                }
            );

        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            CreateOpenDocumentMessage("file:///test.mu", source),
            HighlightRequest(3, intrinsicType),
            HighlightRequest(4, errorProperty),
            """
            {"jsonrpc":"2.0","id":2,"method":"shutdown"}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        IReadOnlyList<JsonElement> highlights =
        [
            .. output
                .Where(
                    static message =>
                        message.TryGetProperty(
                            "id",
                            out JsonElement id
                        ) &&
                        id.GetInt32() is 3 or 4
                )
                .OrderBy(
                    static message =>
                        message.GetProperty("id").GetInt32()
                )
                .Select(
                    static message =>
                        message.GetProperty("result")
                ),
        ];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                highlights[0].GetArrayLength(),
                Is.EqualTo(2)
            );
            Assert.That(
                highlights[1].GetArrayLength(),
                Is.EqualTo(2)
            );
        }
    }

    [Test]
    public async Task HighlightsAssociatedControlFlowKeywords()
    {
        const string source =
            "func run(flag: bool): int { " +
            "if (flag) return 1; else if (!flag) " +
            "throw { message = \"failure\" }; else return 2; } " +
            "func guarded(): void { try { } catch (failure) { } finally { } } " +
            "func loops(): void { while (true) { for (;;) { " +
            "continue; break +2; } } }";

        static string HighlightRequest(int id, int character) =>
            JsonSerializer.Serialize(
                new
                {
                    jsonrpc = "2.0",
                    id,
                    method = "textDocument/documentHighlight",
                    @params = new
                    {
                        textDocument = new { uri = "file:///test.mu" },
                        position = new { line = 0, character },
                    },
                }
            );

        int function = source.IndexOf(
            "func run",
            StringComparison.Ordinal
        );
        int result = source.IndexOf(
            "return",
            StringComparison.Ordinal
        );
        int conditional = source.IndexOf(
            "if",
            StringComparison.Ordinal
        );
        int guarded = source.IndexOf(
            "try",
            StringComparison.Ordinal
        );
        int loop = source.IndexOf(
            "while",
            StringComparison.Ordinal
        );
        int nestedLoop = source.IndexOf(
            "for",
            StringComparison.Ordinal
        );
        int singletonFunction = source.IndexOf(
            "func loops",
            StringComparison.Ordinal
        );
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            CreateOpenDocumentMessage("file:///test.mu", source),
            HighlightRequest(3, conditional),
            HighlightRequest(4, guarded),
            HighlightRequest(5, loop),
            HighlightRequest(6, nestedLoop),
            HighlightRequest(7, function),
            HighlightRequest(8, result),
            HighlightRequest(9, singletonFunction),
            """
            {"jsonrpc":"2.0","id":2,"method":"shutdown"}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        IReadOnlyList<JsonElement> highlights =
        [
            .. output
                .Where(
                    static message =>
                        message.TryGetProperty(
                            "id",
                            out JsonElement id
                        ) &&
                        id.GetInt32() is >= 3 and <= 9
                )
                .OrderBy(
                    static message =>
                        message.GetProperty("id").GetInt32()
                )
                .Select(
                    static message =>
                        message.GetProperty("result")
                ),
        ];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                highlights.Select(
                    static value => value.GetArrayLength()
                ),
                Is.EqualTo([ 4, 3, 2, 2, 4, 4, 1 ])
            );
            Assert.That(
                highlights.SelectMany(
                        static value => value.EnumerateArray()
                    )
                    .Select(
                        static highlight =>
                            highlight.GetProperty("kind").GetInt32()
                    ),
                Is.All.EqualTo(1)
            );
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ReturnsSourceDefinitionLocations(bool fromInitializer)
    {
        const string source =
            "type Node { name: string } " +
            "var node: Node = { name = \"root\" }; " +
            "var selected = node.name;";
        int propertyAccess = fromInitializer
            ? source.IndexOf("name =", StringComparison.Ordinal)
            : source.LastIndexOf("name", StringComparison.Ordinal);
        string request = JsonSerializer.Serialize(
            new
            {
                jsonrpc = "2.0",
                id = 3,
                method = "textDocument/definition",
                @params = new
                {
                    textDocument = new { uri = "file:///test.mu" },
                    position = new { line = 0, character = propertyAccess },
                },
            }
        );
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            CreateOpenDocumentMessage("file:///test.mu", source),
            request,
            """
            {"jsonrpc":"2.0","id":2,"method":"shutdown"}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement definition = output.Single(
                static message =>
                    message.TryGetProperty("id", out JsonElement id) &&
                    id.GetInt32() == 3
            )
            .GetProperty("result");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                definition.GetProperty("uri").GetString(),
                Is.EqualTo("file:///test.mu")
            );
            Assert.That(
                definition
                    .GetProperty("range")
                    .GetProperty("start")
                    .GetProperty("character")
                    .GetInt32(),
                Is.EqualTo(source.IndexOf("name", StringComparison.Ordinal))
            );
        }
    }

    [TestCase(false, 2)]
    [TestCase(true, 3)]
    public async Task ReturnsDocumentLocalReferences(
        bool includeDeclaration,
        int expectedCount
    )
    {
        const string source =
            "var value = 1; value = 2; var copy = value;";
        string request = JsonSerializer.Serialize(
            new
            {
                jsonrpc = "2.0",
                id = 3,
                method = "textDocument/references",
                @params = new
                {
                    textDocument = new { uri = "file:///test.mu" },
                    position = new { line = 0, character = 5 },
                    context = new { includeDeclaration },
                },
            }
        );
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            CreateOpenDocumentMessage("file:///test.mu", source),
            request,
            """
            {"jsonrpc":"2.0","id":2,"method":"shutdown"}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement references = output.Single(
                static message =>
                    message.TryGetProperty("id", out JsonElement id) &&
                    id.GetInt32() == 3
            )
            .GetProperty("result");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(references.GetArrayLength(), Is.EqualTo(expectedCount));
            Assert.That(
                references.EnumerateArray()
                    .All(
                        static reference =>
                            reference.TryGetProperty("uri", out _) &&
                            reference.TryGetProperty("range", out _) &&
                            !reference.TryGetProperty("_vs_kind", out _)
                    ),
                Is.True
            );
        }
    }

    [TestCase(true, new[] { 14, 4, 3 })]
    [TestCase(false, new[] { 4, 3 })]
    public async Task ReturnsVisualStudioReferenceKinds(
        bool includeDeclaration,
        int[] expectedKinds
    )
    {
        const string source =
            "var value = 1;\r\nvalue = 2;\r\nvar copy = value;";
        string request = JsonSerializer.Serialize(
            new
            {
                jsonrpc = "2.0",
                id = 3,
                method = "textDocument/references",
                @params = new
                {
                    textDocument = new { uri = "file:///test.mu" },
                    position = new { line = 0, character = 5 },
                    context = new { includeDeclaration },
                },
            }
        );
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"capabilities":{"_vs_supportsVisualStudioExtensions":true}}}
            """,
            CreateOpenDocumentMessage("file:///test.mu", source),
            request,
            """
            {"jsonrpc":"2.0","id":2,"method":"shutdown"}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement references = output.Single(
                static message =>
                    message.TryGetProperty("id", out JsonElement id) &&
                    id.GetInt32() == 3
            )
            .GetProperty("result");
        JsonElement[] items = [ .. references.EnumerateArray() ];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                items.Select(
                    static item => item.GetProperty("_vs_kind")[0].GetInt32()
                ),
                Is.EqualTo(expectedKinds)
            );
            Assert.That(
                items.Select(
                    static item => item.GetProperty("_vs_id").GetInt32()
                ),
                Is.Unique
            );
            Assert.That(
                items.Select(
                    static item => item.GetProperty("_vs_location")
                        .GetProperty("uri")
                        .GetString()
                ),
                Is.All.EqualTo("file:///test.mu")
            );
            Assert.That(
                items.Select(
                    static item => item.GetProperty("_vs_resolutionStatus")
                        .GetInt32()
                ),
                Is.All.Zero
            );
            Assert.That(
                items.Select(
                    static item => item.GetProperty("_vs_text").GetString()
                ),
                Is.EqualTo(
                    includeDeclaration
                        ? source.Split("\r\n")
                        : source.Split("\r\n").Skip(1)
                )
            );
            Assert.That(
                items.Select(
                    static item => item.GetProperty("_vs_location")
                        .GetProperty("range")
                        .GetProperty("start")
                        .GetProperty("line")
                        .GetInt32()
                ),
                Is.EqualTo<int>(
                    includeDeclaration ? [ 0, 1, 2 ] : [ 1, 2 ]
                )
            );
        }
    }

    [Test]
    public async Task ReturnsVisualStudioTypeReferenceKind()
    {
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"capabilities":{"_vs_supportsVisualStudioExtensions":true}}}
            """,
            CreateOpenDocumentMessage(
                "file:///test.mu",
                "var value: int = 1;"
            ),
            """
            {"jsonrpc":"2.0","id":3,"method":"textDocument/references","params":{"textDocument":{"uri":"file:///test.mu"},"position":{"line":0,"character":12},"context":{"includeDeclaration":false}}}
            """,
            """
            {"jsonrpc":"2.0","id":2,"method":"shutdown"}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement references = output.Single(
                static message =>
                    message.TryGetProperty("id", out JsonElement id) &&
                    id.GetInt32() == 3
            )
            .GetProperty("result");

        Assert.That(
            references[0].GetProperty("_vs_kind")[0].GetInt32(),
            Is.EqualTo(5)
        );
    }

    [TestCase("textDocument/documentHighlight")]
    [TestCase("textDocument/definition")]
    [TestCase("textDocument/references")]
    public async Task RejectsMalformedNavigationParameters(string method)
    {
        string request = JsonSerializer.Serialize(
            new
            {
                jsonrpc = "2.0",
                id = 3,
                method,
                @params = new { },
            }
        );
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            request,
            """
            {"jsonrpc":"2.0","id":2,"method":"shutdown"}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );

        Assert.That(
            output[0].GetProperty("error").GetProperty("code").GetInt32(),
            Is.EqualTo(-32602)
        );
    }

    [Test]
    public async Task ReturnsNullNavigationForUnknownDocuments()
    {
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            """
            {"jsonrpc":"2.0","id":3,"method":"textDocument/documentHighlight","params":{"textDocument":{"uri":"file:///unknown.mu"},"position":{"line":0,"character":0}}}
            """,
            """
            {"jsonrpc":"2.0","id":4,"method":"textDocument/definition","params":{"textDocument":{"uri":"file:///unknown.mu"},"position":{"line":0,"character":0}}}
            """,
            """
            {"jsonrpc":"2.0","id":5,"method":"textDocument/references","params":{"textDocument":{"uri":"file:///unknown.mu"},"position":{"line":0,"character":0},"context":{"includeDeclaration":true}}}
            """,
            """
            {"jsonrpc":"2.0","id":2,"method":"shutdown"}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );

        Assert.That(
            output.Where(
                    static message =>
                        message.TryGetProperty("id", out JsonElement id) &&
                        id.GetInt32() is 3 or 4 or 5
                )
                .Select(
                    static message =>
                        message.GetProperty("result").ValueKind
                ),
            Is.All.EqualTo(JsonValueKind.Null)
        );
    }

    [Test]
    public async Task FindsConfiguredReferencesInUnopenedWorkspaceFiles()
    {
        string workspace = Path.Combine(
            Path.GetTempPath(),
            $"MuLang.LanguageServer.References-{Guid.NewGuid():N}"
        );
        Directory.CreateDirectory(workspace);

        try
        {
            string openPath = Path.Combine(workspace, "open.mu");
            string unopenedPath = Path.Combine(workspace, "unopened.mulang");
            await File.WriteAllTextAsync(openPath, "0");
            await File.WriteAllTextAsync(unopenedPath, "current");
            string workspaceUri = new Uri(workspace).AbsoluteUri;
            string openUri = new Uri(openPath).AbsoluteUri;
            string initialize = JsonSerializer.Serialize(
                new
                {
                    jsonrpc = "2.0",
                    id = 1,
                    method = "initialize",
                    @params = new
                    {
                        workspaceFolders = new[]
                        {
                            new
                            {
                                uri = workspaceUri,
                                name = "workspace",
                            },
                        },
                    },
                }
            );
            string request = JsonSerializer.Serialize(
                new
                {
                    jsonrpc = "2.0",
                    id = 3,
                    method = "textDocument/references",
                    @params = new
                    {
                        textDocument = new { uri = openUri },
                        position = new { line = 0, character = 1 },
                        context = new { includeDeclaration = false },
                    },
                }
            );
            IReadOnlyList<JsonElement> output = await RunServerAsync(
                initialize,
                """
                {"jsonrpc":"2.0","method":"workspace/didChangeConfiguration","params":{"settings":{"mulang":{"configuration":{"compilationMode":"expression","environment":{"globals":[{"id":"current","name":"current","type":"int"}]}}}}}}
                """,
                CreateOpenDocumentMessage(openUri, "current + current"),
                request,
                """
                {"jsonrpc":"2.0","id":2,"method":"shutdown"}
                """,
                """
                {"jsonrpc":"2.0","method":"exit"}
                """
            );
            JsonElement references = output.Single(
                    static message =>
                        message.TryGetProperty("id", out JsonElement id) &&
                        id.GetInt32() == 3
                )
                .GetProperty("result");

            using (Assert.EnterMultipleScope())
            {
                Assert.That(references.GetArrayLength(), Is.EqualTo(3));
                Assert.That(
                    references.EnumerateArray()
                        .Count(
                            reference =>
                                reference
                                    .GetProperty("uri")
                                    .GetString() ==
                                new Uri(unopenedPath).AbsoluteUri
                        ),
                    Is.EqualTo(1)
                );
            }
        }
        finally
        {
            Directory.Delete(workspace, true);
        }
    }

    [Test]
    public async Task RestrictsReferencesToCurrentSolutionDocuments()
    {
        string directory = Path.Combine(
            Path.GetTempPath(),
            $"MuLang.LanguageServer.SolutionReferences-{Guid.NewGuid():N}"
        );
        string workspace = Path.Combine(directory, "workspace");
        Directory.CreateDirectory(Path.Combine(workspace, "bin"));
        Directory.CreateDirectory(Path.Combine(workspace, "obj"));

        try
        {
            const string source = "var value: int = 1;";
            string openPath = Path.Combine(workspace, "open.mu");
            string memberPath = Path.Combine(workspace, "bin", "included.mulang");
            string linkedPath = Path.Combine(directory, "linked.mu");
            string excludedPath = Path.Combine(workspace, "excluded.mu");
            string binPath = Path.Combine(workspace, "bin", "output.mu");
            string objPath = Path.Combine(workspace, "obj", "output.mu");

            foreach (
                string path in new[]
                {
                    memberPath,
                    linkedPath,
                    excludedPath,
                    binPath,
                    objPath,
                }
            )
            {
                await File.WriteAllTextAsync(path, source);
            }

            await File.WriteAllTextAsync(openPath, "0");
            string openUri = new Uri(openPath).AbsoluteUri;
            string memberUri = new Uri(memberPath).AbsoluteUri;
            string linkedUri = new Uri(linkedPath).AbsoluteUri;
            string initialize = JsonSerializer.Serialize(
                new
                {
                    jsonrpc = "2.0",
                    id = 1,
                    method = "initialize",
                    @params = new
                    {
                        rootUri = new Uri(workspace).AbsoluteUri,
                    },
                }
            );

            static string ReferencesRequest(
                int id,
                string uri,
                IReadOnlyCollection<string> documentUris
            )
            {
                return JsonSerializer.Serialize(
                    new
                    {
                        jsonrpc = "2.0",
                        id,
                        method = "textDocument/references",
                        @params = new
                        {
                            textDocument = new { uri },
                            position = new { line = 0, character = 12 },
                            context = new { includeDeclaration = false },
                            _muLang_solutionDocumentUris = documentUris,
                        },
                    }
                );
            }

            IReadOnlyList<JsonElement> output = await RunServerAsync(
                initialize,
                CreateOpenDocumentMessage(openUri, source),
                CreateOpenDocumentMessage(
                    new Uri(excludedPath).AbsoluteUri,
                    source
                ),
                CreateOpenDocumentMessage(linkedUri, source),
                ReferencesRequest(
                    3,
                    openUri,
                    [ openUri, memberUri, linkedUri, memberUri ]
                ),
                ReferencesRequest(4, linkedUri, [ linkedUri ]),
                ReferencesRequest(5, openUri, [ ]),
                ReferencesRequest(6, openUri, [ linkedUri ]),
                JsonSerializer.Serialize(
                    new
                    {
                        jsonrpc = "2.0",
                        id = 7,
                        method = "textDocument/references",
                        @params = new
                        {
                            textDocument = new { uri = openUri },
                            position = new { line = 0, character = 12 },
                            context = new { includeDeclaration = false },
                        },
                    }
                ),
                """
                {"jsonrpc":"2.0","id":2,"method":"shutdown"}
                """,
                """
                {"jsonrpc":"2.0","method":"exit"}
                """
            );
            IReadOnlyList<JsonElement> references =
            [
                .. output.Where(
                        static message =>
                            message.TryGetProperty("id", out JsonElement id) &&
                            id.GetInt32() is >= 3 and <= 7
                    )
                    .Select(static message => message.GetProperty("result")),
            ];

            using (Assert.EnterMultipleScope())
            {
                Assert.That(
                    references[0].EnumerateArray()
                        .Select(
                            static reference =>
                                reference.GetProperty("uri").GetString()
                        ),
                    Is.EquivalentTo([ openUri, memberUri, linkedUri ])
                );
                Assert.That(references[1].GetArrayLength(), Is.EqualTo(1));
                Assert.That(
                    references[1][0].GetProperty("uri").GetString(),
                    Is.EqualTo(linkedUri)
                );
                Assert.That(references[2].GetArrayLength(), Is.Zero);
                Assert.That(references[3].GetArrayLength(), Is.Zero);
                Assert.That(
                    references[4].EnumerateArray()
                        .Select(
                            static reference =>
                                reference.GetProperty("uri").GetString()
                        ),
                    Is.EquivalentTo(
                        [
                            openUri,
                            memberUri,
                            new Uri(excludedPath).AbsoluteUri,
                            new Uri(binPath).AbsoluteUri,
                            new Uri(objPath).AbsoluteUri,
                        ]
                    )
                );
            }
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Test]
    public async Task FindsIntrinsicAndWellKnownPropertyReferencesInWorkspace()
    {
        string workspace = Path.Combine(
            Path.GetTempPath(),
            $"MuLang.LanguageServer.BuiltInReferences-{Guid.NewGuid():N}"
        );
        Directory.CreateDirectory(workspace);

        try
        {
            string openPath = Path.Combine(workspace, "open.mu");
            string unopenedPath = Path.Combine(workspace, "unopened.mu");
            const string openSource =
                "func fail(): void { throw { message = \"failure\" }; } " +
                "var value: int = 1;";
            const string unopenedSource =
                "func observe(failure: error): void { " +
                "var text = failure.message; } " +
                "var other: int = 2;";
            await File.WriteAllTextAsync(openPath, openSource);
            await File.WriteAllTextAsync(
                unopenedPath,
                unopenedSource
            );
            string openUri = new Uri(openPath).AbsoluteUri;
            string workspaceUri = new Uri(workspace).AbsoluteUri;
            string initialize = JsonSerializer.Serialize(
                new
                {
                    jsonrpc = "2.0",
                    id = 1,
                    method = "initialize",
                    @params = new
                    {
                        workspaceFolders = new[]
                        {
                            new
                            {
                                uri = workspaceUri,
                                name = "workspace",
                            },
                        },
                    },
                }
            );

            string ReferencesRequest(int id, int character) =>
                JsonSerializer.Serialize(
                    new
                    {
                        jsonrpc = "2.0",
                        id,
                        method = "textDocument/references",
                        @params = new
                        {
                            textDocument = new { uri = openUri },
                            position = new { line = 0, character },
                            context = new
                            {
                                includeDeclaration = true,
                            },
                        },
                    }
                );

            int intrinsicType = openSource.IndexOf(
                "int",
                StringComparison.Ordinal
            );
            int errorProperty = openSource.IndexOf(
                "message",
                StringComparison.Ordinal
            );
            IReadOnlyList<JsonElement> output = await RunServerAsync(
                initialize,
                CreateOpenDocumentMessage(openUri, openSource),
                ReferencesRequest(3, intrinsicType),
                ReferencesRequest(4, errorProperty),
                """
                {"jsonrpc":"2.0","id":2,"method":"shutdown"}
                """,
                """
                {"jsonrpc":"2.0","method":"exit"}
                """
            );
            IReadOnlyList<JsonElement> references =
            [
                .. output
                    .Where(
                        static message =>
                            message.TryGetProperty(
                                "id",
                                out JsonElement id
                            ) &&
                            id.GetInt32() is 3 or 4
                    )
                    .OrderBy(
                        static message =>
                            message.GetProperty("id").GetInt32()
                    )
                    .Select(
                        static message =>
                            message.GetProperty("result")
                    ),
            ];

            using (Assert.EnterMultipleScope())
            {
                Assert.That(
                    references[0].GetArrayLength(),
                    Is.EqualTo(2)
                );
                Assert.That(
                    references[1].GetArrayLength(),
                    Is.EqualTo(2)
                );
            }
        }
        finally
        {
            Directory.Delete(workspace, true);
        }
    }

    [Test]
    public async Task KeepsConfiguredReferenceIdentitiesSeparate()
    {
        string workspace = Path.Combine(
            Path.GetTempPath(),
            $"MuLang.LanguageServer.ReferenceIdentity-{Guid.NewGuid():N}"
        );
        string nested = Path.Combine(workspace, "nested");
        Directory.CreateDirectory(nested);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(workspace, WorkspaceConfigurationFile.FileName),
                """
                {
                  "configuration": {
                    "compilationMode": "expression",
                    "environment": {
                      "globals": [
                        { "id": "root-current", "name": "current", "type": "int" }
                      ]
                    }
                  }
                }
                """
            );
            await File.WriteAllTextAsync(
                Path.Combine(nested, WorkspaceConfigurationFile.FileName),
                """
                {
                  "configuration": {
                    "compilationMode": "expression",
                    "environment": {
                      "globals": [
                        { "id": "nested-current", "name": "current", "type": "int" }
                      ]
                    }
                  }
                }
                """
            );
            string rootPath = Path.Combine(workspace, "root.mu");
            string nestedPath = Path.Combine(nested, "nested.mu");
            await File.WriteAllTextAsync(rootPath, "current");
            await File.WriteAllTextAsync(nestedPath, "current");
            string rootUri = new Uri(rootPath).AbsoluteUri;
            string request = JsonSerializer.Serialize(
                new
                {
                    jsonrpc = "2.0",
                    id = 3,
                    method = "textDocument/references",
                    @params = new
                    {
                        textDocument = new { uri = rootUri },
                        position = new { line = 0, character = 1 },
                        context = new { includeDeclaration = false },
                    },
                }
            );
            IReadOnlyList<JsonElement> output =
                await RunServerWithWorkspaceRootAsync(
                    new Uri(workspace).AbsoluteUri,
                    """
                    {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
                    """,
                    CreateOpenDocumentMessage(rootUri, "current"),
                    request,
                    """
                    {"jsonrpc":"2.0","id":2,"method":"shutdown"}
                    """,
                    """
                    {"jsonrpc":"2.0","method":"exit"}
                    """
                );
            JsonElement references = output.Single(
                    static message =>
                        message.TryGetProperty("id", out JsonElement id) &&
                        id.GetInt32() == 3
                )
                .GetProperty("result");

            Assert.That(references.GetArrayLength(), Is.EqualTo(1));
            Assert.That(
                references[0].GetProperty("uri").GetString(),
                Is.EqualTo(rootUri)
            );
        }
        finally
        {
            Directory.Delete(workspace, true);
        }
    }

    [Test]
    public async Task RefreshesUnopenedReferencesAfterFileChanges()
    {
        string workspace = Path.Combine(
            Path.GetTempPath(),
            $"MuLang.LanguageServer.ReferenceRefresh-{Guid.NewGuid():N}"
        );
        Directory.CreateDirectory(workspace);

        try
        {
            string openPath = Path.Combine(workspace, "open.mu");
            string unopenedPath = Path.Combine(workspace, "unopened.mu");
            await File.WriteAllTextAsync(openPath, "current");
            await File.WriteAllTextAsync(unopenedPath, "current");
            string openUri = new Uri(openPath).AbsoluteUri;
            string unopenedUri = new Uri(unopenedPath).AbsoluteUri;
            string workspaceUri = new Uri(workspace).AbsoluteUri;
            string initialize = JsonSerializer.Serialize(
                new
                {
                    jsonrpc = "2.0",
                    id = 1,
                    method = "initialize",
                    @params = new
                    {
                        workspaceFolders = new[]
                        {
                            new
                            {
                                uri = workspaceUri,
                                name = "workspace",
                            },
                        },
                    },
                }
            );

            string ReferencesRequest(int id) => JsonSerializer.Serialize(
                new
                {
                    jsonrpc = "2.0",
                    id,
                    method = "textDocument/references",
                    @params = new
                    {
                        textDocument = new { uri = openUri },
                        position = new { line = 0, character = 1 },
                        context = new { includeDeclaration = false },
                    },
                }
            );

            string watchedChange = JsonSerializer.Serialize(
                new
                {
                    jsonrpc = "2.0",
                    method = "workspace/didChangeWatchedFiles",
                    @params = new
                    {
                        changes = new[]
                        {
                            new
                            {
                                uri = unopenedUri,
                                type = 2,
                            },
                        },
                    },
                }
            );
            Pipe inputPipe = new ();
            await using Stream input = inputPipe.Reader.AsStream();
            await using Stream inputWriter = inputPipe.Writer.AsStream();
            using MemoryStream outputStream = new ();
            LanguageServer server = new (
                input,
                outputStream
            );
            Task<int> serverTask = server.RunAsync(CancellationToken.None);
            await WriteMessageAsync(inputWriter, initialize);
            await WriteMessageAsync(
                inputWriter,
                """
                {"jsonrpc":"2.0","method":"workspace/didChangeConfiguration","params":{"settings":{"mulang":{"configuration":{"compilationMode":"expression","environment":{"globals":[{"id":"current","name":"current","type":"int"}]}}}}}}
                """
            );
            await WriteMessageAsync(
                inputWriter,
                CreateOpenDocumentMessage(openUri, "current")
            );
            await WriteMessageAsync(inputWriter, ReferencesRequest(3));
            await Task.Delay(250);
            await File.WriteAllTextAsync(
                unopenedPath,
                "current + current"
            );
            await WriteMessageAsync(inputWriter, watchedChange);
            await WriteMessageAsync(inputWriter, ReferencesRequest(4));
            await WriteMessageAsync(
                inputWriter,
                """
                {"jsonrpc":"2.0","id":2,"method":"shutdown"}
                """
            );
            await WriteMessageAsync(
                inputWriter,
                """
                {"jsonrpc":"2.0","method":"exit"}
                """
            );
            Assert.That(
                await serverTask.WaitAsync(TimeSpan.FromSeconds(5)),
                Is.Zero
            );
            outputStream.Position = 0;
            IReadOnlyList<JsonElement> output =
                await ReadMessagesAsync(outputStream);
            IReadOnlyList<JsonElement> responses =
            [
                .. output.Where(
                    static message =>
                        message.TryGetProperty(
                            "id",
                            out JsonElement id
                        ) &&
                        id.GetInt32() is 3 or 4
                ),
            ];

            Assert.That(
                responses.Select(
                    static response =>
                        response
                            .GetProperty("result")
                            .GetArrayLength()
                ),
                Is.EqualTo([ 2, 3 ])
            );
        }
        finally
        {
            Directory.Delete(workspace, true);
        }
    }

    [Test]
    public async Task ReturnsDeltaEncodedSemanticTokens()
    {
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            """
            {"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"file:///test.mu","languageId":"mulang","version":1,"text":"\"😀\"; var value = 1; value = 2;"}}}
            """,
            """
            {"jsonrpc":"2.0","id":3,"method":"textDocument/semanticTokens/full","params":{"textDocument":{"uri":"file:///test.mu"}}}
            """,
            """
            {"jsonrpc":"2.0","method":"shutdown","id":2}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement response = output.Single(
            static message =>
                message.TryGetProperty("id", out JsonElement id) &&
                id.ValueKind == JsonValueKind.Number &&
                id.GetInt32() == 3
        );

        Assert.That(
            response
                .GetProperty("result")
                .GetProperty("data")
                .EnumerateArray()
                .Select(static value => value.GetInt32()),
            Is.EqualTo(
                [
                    0,
                    10,
                    5,
                    3,
                    1,
                    0,
                    11,
                    5,
                    3,
                    0,
                ]
            )
        );
    }

    [Test]
    public async Task ReturnsMethodAndNamedTypeSemanticTokens()
    {
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            """
            {"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"file:///test.mu","languageId":"mulang","version":1,"text":"func identity(value: Customer): Customer { return value; } identity(1);"}}}
            """,
            """
            {"jsonrpc":"2.0","id":3,"method":"textDocument/semanticTokens/full","params":{"textDocument":{"uri":"file:///test.mu"}}}
            """,
            """
            {"jsonrpc":"2.0","method":"shutdown","id":2}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement response = output.Single(
            static message =>
                message.TryGetProperty("id", out JsonElement id) &&
                id.ValueKind == JsonValueKind.Number &&
                id.GetInt32() == 3
        );

        Assert.That(
            response
                .GetProperty("result")
                .GetProperty("data")
                .EnumerateArray()
                .Select(static value => value.GetInt32()),
            Is.EqualTo(
                [
                    0,
                    5,
                    8,
                    1,
                    1,
                    0,
                    9,
                    5,
                    2,
                    3,
                    0,
                    7,
                    8,
                    0,
                    0,
                    0,
                    11,
                    8,
                    0,
                    0,
                    0,
                    18,
                    5,
                    2,
                    2,
                    0,
                    9,
                    8,
                    1,
                    0,
                ]
            )
        );
    }

    [Test]
    public async Task ReturnsVisualStudioMethodAndTypeClassifications()
    {
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            true,
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            """
            {"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"file:///test.mu","languageId":"mulang","version":1,"text":"func identity(value: Customer): Customer { return value; } identity(1);"}}}
            """,
            """
            {"jsonrpc":"2.0","id":3,"method":"textDocument/semanticTokens/full","params":{"textDocument":{"uri":"file:///test.mu"}}}
            """,
            """
            {"jsonrpc":"2.0","method":"shutdown","id":2}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement response = output.Single(
            static message =>
                message.TryGetProperty("id", out JsonElement id) &&
                id.ValueKind == JsonValueKind.Number &&
                id.GetInt32() == 3
        );

        Assert.That(
            response
                .GetProperty("result")
                .GetProperty("data")
                .EnumerateArray()
                .Select(static value => value.GetInt32()),
            Is.EqualTo(
                [
                    0,
                    5,
                    8,
                    1,
                    0,
                    0,
                    9,
                    5,
                    2,
                    0,
                    0,
                    7,
                    8,
                    0,
                    0,
                    0,
                    11,
                    8,
                    0,
                    0,
                    0,
                    18,
                    5,
                    2,
                    0,
                    0,
                    9,
                    8,
                    1,
                    0,
                ]
            )
        );
    }

    [TestCase(false, 1)]
    [TestCase(true, 0)]
    public async Task ReturnsSourceAndInlineTypeSemanticTokens(
        bool visualStudio,
        int declarationModifier
    )
    {
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            visualStudio,
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            """
            {"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"file:///test.mu","languageId":"mulang","version":1,"text":"type Node { next?: Node, payload: { value: int } } var node: Node;"}}}
            """,
            """
            {"jsonrpc":"2.0","id":3,"method":"textDocument/semanticTokens/full","params":{"textDocument":{"uri":"file:///test.mu"}}}
            """,
            """
            {"jsonrpc":"2.0","method":"shutdown","id":2}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement response = output.Single(
            static message =>
                message.TryGetProperty("id", out JsonElement id) &&
                id.ValueKind == JsonValueKind.Number &&
                id.GetInt32() == 3
        );

        Assert.That(
            response
                .GetProperty("result")
                .GetProperty("data")
                .EnumerateArray()
                .Select(static value => value.GetInt32()),
            Is.EqualTo(
                [
                    0,
                    5,
                    4,
                    0,
                    declarationModifier,
                    0,
                    7,
                    4,
                    4,
                    declarationModifier,
                    0,
                    7,
                    4,
                    0,
                    0,
                    0,
                    6,
                    7,
                    4,
                    declarationModifier,
                    0,
                    11,
                    5,
                    4,
                    declarationModifier,
                    0,
                    19,
                    4,
                    3,
                    declarationModifier,
                    0,
                    6,
                    4,
                    0,
                    0,
                ]
            )
        );
    }

    [Test]
    public async Task ReturnsEmptySemanticTokensForUnknownDocument()
    {
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            """
            {"jsonrpc":"2.0","id":3,"method":"textDocument/semanticTokens/full","params":{"textDocument":{"uri":"file:///unknown.mu"}}}
            """,
            """
            {"jsonrpc":"2.0","method":"shutdown","id":2}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement response = output.Single(
            static message =>
                message.TryGetProperty("id", out JsonElement id) &&
                id.ValueKind == JsonValueKind.Number &&
                id.GetInt32() == 3
        );

        Assert.That(
            response
                .GetProperty("result")
                .GetProperty("data")
                .GetArrayLength(),
            Is.Zero
        );
    }

    [Test]
    public async Task HighlightsWarningSampleWithDiagnostics()
    {
        string source = await File.ReadAllTextAsync(
            Path.Combine(
                AppContext.BaseDirectory,
                "Samples",
                "warnings",
                "semantic-warnings.mu"
            )
        );
        string openDocument = JsonSerializer.Serialize(
            new
            {
                jsonrpc = "2.0",
                method = "textDocument/didOpen",
                @params = new
                {
                    textDocument = new
                    {
                        uri = "file:///semantic-warnings.mu",
                        languageId = "mulang",
                        version = 1,
                        text = source,
                    },
                },
            }
        );
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            openDocument,
            """
            {"jsonrpc":"2.0","id":3,"method":"textDocument/semanticTokens/full","params":{"textDocument":{"uri":"file:///semantic-warnings.mu"}}}
            """,
            """
            {"jsonrpc":"2.0","method":"shutdown","id":2}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement diagnostics = output
            .Single(
                static message =>
                    message.TryGetProperty("method", out JsonElement method) &&
                    method.GetString() == "textDocument/publishDiagnostics"
            )
            .GetProperty("params")
            .GetProperty("diagnostics");
        JsonElement semanticTokens = output
            .Single(
                static message =>
                    message.TryGetProperty("id", out JsonElement id) &&
                    id.ValueKind == JsonValueKind.Number &&
                    id.GetInt32() == 3
            )
            .GetProperty("result")
            .GetProperty("data");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                diagnostics
                    .EnumerateArray()
                    .Select(
                        static diagnostic =>
                            diagnostic.GetProperty("code").GetString()
                    )
                    .Order(),
                Is.EqualTo(
                    [
                        "MUL3030",
                        "MUL3032",
                        "MUL3033",
                        "MUL3033",
                        "MUL3034",
                        "MUL3035",
                        "MUL3036",
                        "MUL3037",
                        "MUL3038",
                        "MUL3039",
                        "MUL3040",
                        "MUL3048",
                    ]
                )
            );
            Assert.That(
                diagnostics
                    .EnumerateArray()
                    .Select(
                        static diagnostic =>
                            diagnostic.GetProperty("severity").GetInt32()
                    ),
                Has.All.EqualTo(2)
            );
            Assert.That(semanticTokens.GetArrayLength(), Is.GreaterThan(0));
            Assert.That(semanticTokens.GetArrayLength() % 5, Is.Zero);
        }
    }

    [Test]
    public async Task RequestsAndAppliesConfigurationPerWorkspaceFolder()
    {
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"capabilities":{"workspace":{"configuration":true}},"workspaceFolders":[{"uri":"file:///expression","name":"expression"},{"uri":"file:///program","name":"program"}]}}
            """,
            """
            {"jsonrpc":"2.0","method":"initialized","params":{}}
            """,
            """
            {"jsonrpc":"2.0","id":1,"result":[{"configuration":{"compilationMode":"expression"}},{}]}
            """,
            """
            {"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"file:///expression/test.mu","languageId":"mulang","version":1,"text":"1"}}}
            """,
            """
            {"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"file:///program/test.mu","languageId":"mulang","version":1,"text":"1"}}}
            """,
            """
            {"jsonrpc":"2.0","method":"shutdown","id":2}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement configurationRequest = output.Single(
            static message =>
                message.TryGetProperty("method", out JsonElement method) &&
                method.GetString() == "workspace/configuration"
        );
        IReadOnlyDictionary<string, JsonElement> diagnosticsByUri = output
            .Where(
                static message =>
                    message.TryGetProperty("method", out JsonElement method) &&
                    method.GetString() == "textDocument/publishDiagnostics"
            )
            .ToDictionary(
                static message => message
                    .GetProperty("params")
                    .GetProperty("uri")
                    .GetString()!,
                static message => message
                    .GetProperty("params")
                    .GetProperty("diagnostics")
            );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                configurationRequest
                    .GetProperty("params")
                    .GetProperty("items")
                    .EnumerateArray()
                    .Select(
                        static item =>
                            item.GetProperty("scopeUri").GetString()
                    ),
                Is.EqualTo([ "file:///expression/", "file:///program/" ])
            );
            Assert.That(
                diagnosticsByUri["file:///expression/test.mu"].GetArrayLength(),
                Is.Zero
            );
            Assert.That(
                diagnosticsByUri["file:///program/test.mu"].GetArrayLength(),
                Is.GreaterThan(0)
            );
        }
    }

    [Test]
    public async Task LoadsCommentedConfigurationFromWorkspaceFile()
    {
        string workspace = Path.Combine(
            Path.GetTempPath(),
            $"MuLang.LanguageServer.Tests-{Guid.NewGuid():N}"
        );
        string configurationFile = Path.Combine(
            workspace,
            WorkspaceConfigurationFile.FileName
        );
        Directory.CreateDirectory(workspace);

        try
        {
            await File.WriteAllTextAsync(
                configurationFile,
                """
                {
                  // Documents are compiled as integer expressions.
                  "configuration": {
                    "compilationMode": "expression",
                    /* The expected type is validated by the compiler. */
                    "expectedResultType": "int",
                  },
                  "overrides": [],
                }
                """
            );
            string workspaceUri = new Uri(
                $"{workspace}{Path.DirectorySeparatorChar}"
            ).AbsoluteUri;
            string documentUri = new Uri(
                Path.Combine(workspace, "test.mu")
            ).AbsoluteUri;
            IReadOnlyList<JsonElement> output = await RunServerAsync(
                true,
                JsonSerializer.Serialize(
                    new
                    {
                        jsonrpc = "2.0",
                        id = 1,
                        method = "initialize",
                        @params = new
                        {
                            workspaceFolders = new[]
                            {
                                new
                                {
                                    uri = workspaceUri,
                                    name = "workspace",
                                },
                            },
                        },
                    }
                ),
                """
                {"jsonrpc":"2.0","method":"initialized","params":{}}
                """,
                JsonSerializer.Serialize(
                    new
                    {
                        jsonrpc = "2.0",
                        method = "textDocument/didOpen",
                        @params = new
                        {
                            textDocument = new
                            {
                                uri = documentUri,
                                languageId = "mulang",
                                version = 1,
                                text = "1",
                            },
                        },
                    }
                ),
                JsonSerializer.Serialize(
                    new
                    {
                        jsonrpc = "2.0",
                        method = "workspace/didChangeWatchedFiles",
                        @params = new
                        {
                            changes = new[]
                            {
                                new
                                {
                                    uri = new Uri(configurationFile).AbsoluteUri,
                                    type = 2,
                                },
                            },
                        },
                    }
                ),
                """
                {"jsonrpc":"2.0","method":"shutdown","id":2}
                """,
                """
                {"jsonrpc":"2.0","method":"exit"}
                """
            );
            IReadOnlyList<JsonElement> diagnostics =
            [
                .. output
                    .Where(
                        static message =>
                            message.TryGetProperty(
                                "method",
                                out JsonElement method
                            ) &&
                            method.GetString() ==
                            "textDocument/publishDiagnostics"
                    )
                    .Select(
                        static message => message
                            .GetProperty("params")
                            .GetProperty("diagnostics")
                    ),
            ];

            Assert.That(
                diagnostics,
                Has.Count.EqualTo(2)
                    .And.All.Matches<JsonElement>(
                        static value => value.GetArrayLength() == 0
                    )
            );
        }
        finally
        {
            Directory.Delete(workspace, true);
        }
    }

    [Test]
    public async Task LoadsConfigurationFromFallbackWorkspaceRoot()
    {
        string workspace = Path.Combine(
            Path.GetTempPath(),
            $"MuLang.LanguageServer.Tests-{Guid.NewGuid():N}"
        );
        string configurationFile = Path.Combine(
            workspace,
            WorkspaceConfigurationFile.FileName
        );
        Directory.CreateDirectory(workspace);

        try
        {
            await File.WriteAllTextAsync(
                configurationFile,
                """
                {
                  "configuration": {
                    "compilationMode": "expression",
                    "expectedResultType": "int"
                  }
                }
                """
            );
            string workspaceUri = new Uri(
                $"{workspace}{Path.DirectorySeparatorChar}"
            ).AbsoluteUri;
            string documentUri = new Uri(
                Path.Combine(workspace, "test.mu")
            ).AbsoluteUri;
            IReadOnlyList<JsonElement> output =
                await RunServerWithWorkspaceRootAsync(
                    workspaceUri,
                    """
                    {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
                    """,
                    """
                    {"jsonrpc":"2.0","method":"initialized","params":{}}
                    """,
                    CreateOpenDocumentMessage(documentUri, "1"),
                    """
                    {"jsonrpc":"2.0","method":"shutdown","id":2}
                    """,
                    """
                    {"jsonrpc":"2.0","method":"exit"}
                    """
                );
            JsonElement diagnostics = output
                .Single(
                    static message =>
                        message.TryGetProperty(
                            "method",
                            out JsonElement method
                        ) &&
                        method.GetString() ==
                        "textDocument/publishDiagnostics"
                )
                .GetProperty("params")
                .GetProperty("diagnostics");

            Assert.That(diagnostics.GetArrayLength(), Is.Zero);
        }
        finally
        {
            Directory.Delete(workspace, true);
        }
    }

    [Test]
    public async Task MergesConfigurationFilesWithLocalGlobs()
    {
        string workspace = Path.Combine(
            Path.GetTempPath(),
            $"MuLang.LanguageServer.Tests-{Guid.NewGuid():N}"
        );
        string nestedDirectory = Path.Combine(workspace, "nested");
        string expressionDirectory = Path.Combine(
            nestedDirectory,
            "expressions"
        );
        string programDirectory = Path.Combine(
            nestedDirectory,
            "programs"
        );
        Directory.CreateDirectory(expressionDirectory);
        Directory.CreateDirectory(programDirectory);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(
                    workspace,
                    WorkspaceConfigurationFile.FileName
                ),
                """
                {
                  "configuration": {
                    "compilationMode": "expression",
                    "expectedResultType": "int"
                  },
                  "overrides": [
                    {
                      "includes": [
                        "nested/programs/*.mu"
                      ],
                      "configuration": {
                        "compilationMode": "program"
                      }
                    }
                  ]
                }
                """
            );
            await File.WriteAllTextAsync(
                Path.Combine(
                    nestedDirectory,
                    WorkspaceConfigurationFile.FileName
                ),
                """
                {
                  "overrides": [
                    {
                      "includes": [
                        "expressions/**/*.mu"
                      ],
                      "configuration": {
                        "compilationMode": "expression",
                        "expectedResultType": "bool"
                      }
                    }
                  ]
                }
                """
            );
            string workspaceUri = new Uri(
                $"{workspace}{Path.DirectorySeparatorChar}"
            ).AbsoluteUri;
            string rootDocumentUri = new Uri(
                Path.Combine(workspace, "root.mu")
            ).AbsoluteUri;
            string nestedDocumentUri = new Uri(
                Path.Combine(nestedDirectory, "nested.mu")
            ).AbsoluteUri;
            string expressionDocumentUri = new Uri(
                Path.Combine(expressionDirectory, "condition.mu")
            ).AbsoluteUri;
            string programDocumentUri = new Uri(
                Path.Combine(programDirectory, "program.mu")
            ).AbsoluteUri;
            IReadOnlyList<JsonElement> output = await RunServerAsync(
                true,
                JsonSerializer.Serialize(
                    new
                    {
                        jsonrpc = "2.0",
                        id = 1,
                        method = "initialize",
                        @params = new
                        {
                            workspaceFolders = new[]
                            {
                                new
                                {
                                    uri = workspaceUri,
                                    name = "workspace",
                                },
                            },
                        },
                    }
                ),
                """
                {"jsonrpc":"2.0","method":"initialized","params":{}}
                """,
                CreateOpenDocumentMessage(rootDocumentUri, "1"),
                CreateOpenDocumentMessage(nestedDocumentUri, "1"),
                CreateOpenDocumentMessage(expressionDocumentUri, "true"),
                CreateOpenDocumentMessage(programDocumentUri, "1"),
                """
                {"jsonrpc":"2.0","method":"shutdown","id":2}
                """,
                """
                {"jsonrpc":"2.0","method":"exit"}
                """
            );
            IReadOnlyDictionary<string, JsonElement> diagnostics = output
                .Where(
                    static message =>
                        message.TryGetProperty(
                            "method",
                            out JsonElement method
                        ) &&
                        method.GetString() ==
                        "textDocument/publishDiagnostics"
                )
                .ToDictionary(
                    static message => message
                        .GetProperty("params")
                        .GetProperty("uri")
                        .GetString()!,
                    static message => message
                        .GetProperty("params")
                        .GetProperty("diagnostics")
                );

            using (Assert.EnterMultipleScope())
            {
                Assert.That(
                    diagnostics[rootDocumentUri].GetArrayLength(),
                    Is.Zero
                );
                Assert.That(
                    diagnostics[nestedDocumentUri].GetArrayLength(),
                    Is.Zero
                );
                Assert.That(
                    diagnostics[expressionDocumentUri].GetArrayLength(),
                    Is.Zero
                );
                Assert.That(
                    diagnostics[programDocumentUri].GetArrayLength(),
                    Is.GreaterThan(0)
                );
            }
        }
        finally
        {
            Directory.Delete(workspace, true);
        }
    }

    [Test]
    public void InvalidatesCachedConfigurationFileDiscovery()
    {
        string workspace = Path.Combine(
            Path.GetTempPath(),
            $"MuLang.LanguageServer.Tests-{Guid.NewGuid():N}"
        );
        string nestedDirectory = Path.Combine(workspace, "nested");
        string rootConfiguration = Path.Combine(
            workspace,
            WorkspaceConfigurationFile.FileName
        );
        string nestedConfiguration = Path.Combine(
            nestedDirectory,
            WorkspaceConfigurationFile.FileName
        );
        Directory.CreateDirectory(nestedDirectory);
        File.WriteAllText(rootConfiguration, "{}");
        WorkspaceConfigurationFile resolver = new ();
        string workspaceUri = new Uri(
            $"{workspace}{Path.DirectorySeparatorChar}"
        ).AbsoluteUri;
        string documentUri = new Uri(
            Path.Combine(nestedDirectory, "test.mu")
        ).AbsoluteUri;

        try
        {
            Assert.That(
                resolver.TryResolve(
                    documentUri,
                    workspaceUri,
                    out IReadOnlyList<Uri> initialFiles
                ),
                Is.True
            );
            Assert.That(initialFiles, Has.Count.EqualTo(1));
            Assert.That(
                initialFiles[0].LocalPath,
                Is.EqualTo(rootConfiguration)
            );

            File.WriteAllText(nestedConfiguration, "{}");
            resolver.ClearCache();

            Assert.That(
                resolver.TryResolve(
                    documentUri,
                    workspaceUri,
                    out IReadOnlyList<Uri> nestedFiles
                ),
                Is.True
            );
            Assert.That(nestedFiles, Has.Count.EqualTo(2));
            Assert.That(
                nestedFiles.Select(static file => file.LocalPath),
                Is.EqualTo([ rootConfiguration, nestedConfiguration ])
            );

            File.Delete(nestedConfiguration);
            resolver.ClearCache();

            Assert.That(
                resolver.TryResolve(
                    documentUri,
                    workspaceUri,
                    out IReadOnlyList<Uri> restoredFiles
                ),
                Is.True
            );
            Assert.That(restoredFiles, Has.Count.EqualTo(1));
            Assert.That(
                restoredFiles[0].LocalPath,
                Is.EqualTo(rootConfiguration)
            );
        }
        finally
        {
            Directory.Delete(workspace, true);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ReloadsConfigurationChangesFromFallbackWorkspaceRoot(
        bool providesRootUri
    )
    {
        string workspace = Path.Combine(
            Path.GetTempPath(),
            $"MuLang.LanguageServer.Tests-{Guid.NewGuid():N}"
        );
        string configurationFile = Path.Combine(
            workspace,
            WorkspaceConfigurationFile.FileName
        );
        Directory.CreateDirectory(workspace);

        try
        {
            await File.WriteAllTextAsync(
                configurationFile,
                """
                {
                  "configuration": {
                    "compilationMode": "expression",
                    "expectedResultType": "int"
                  }
                }
                """
            );
            string workspaceUri = new Uri(
                $"{workspace}{Path.DirectorySeparatorChar}"
            ).AbsoluteUri;
            string documentUri = new Uri(
                Path.Combine(workspace, "test.mu")
            ).AbsoluteUri;
            Pipe inputPipe = new ();
            await using Stream input = inputPipe.Reader.AsStream();
            await using Stream inputWriter = inputPipe.Writer.AsStream();
            using MemoryStream output = new ();
            LanguageServer server = new (
                input,
                output,
                true,
                workspaceUri
            );
            Task<int> serverTask = server.RunAsync(CancellationToken.None);
            string initializeMessage = providesRootUri
                ? JsonSerializer.Serialize(
                    new
                    {
                        jsonrpc = "2.0",
                        id = 1,
                        method = "initialize",
                        @params = new { rootUri = workspaceUri },
                    }
                )
                : """
                  {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
                  """;

            await WriteMessageAsync(
                inputWriter,
                initializeMessage
            );
            await WriteMessageAsync(
                inputWriter,
                """
                {"jsonrpc":"2.0","method":"initialized","params":{}}
                """
            );
            await WriteMessageAsync(
                inputWriter,
                CreateOpenDocumentMessage(documentUri, "1")
            );
            await Task.Delay(500);
            await File.WriteAllTextAsync(
                configurationFile,
                """
                {
                  "configuration": {
                    "compilationMode": "program"
                  }
                }
                """
            );
            await Task.Delay(750);
            File.Delete(configurationFile);
            await Task.Delay(750);
            await File.WriteAllTextAsync(
                configurationFile,
                """
                {
                  "configuration": {
                    "compilationMode": "expression",
                    "expectedResultType": "int"
                  }
                }
                """
            );
            await Task.Delay(750);
            File.Delete(configurationFile);
            await Task.Delay(750);
            await WriteMessageAsync(
                inputWriter,
                """
                {"jsonrpc":"2.0","method":"shutdown","id":2}
                """
            );
            await WriteMessageAsync(
                inputWriter,
                """
                {"jsonrpc":"2.0","method":"exit"}
                """
            );
            Assert.That(
                await serverTask.WaitAsync(TimeSpan.FromSeconds(5)),
                Is.Zero
            );
            output.Position = 0;
            IReadOnlyList<JsonElement> messages = await ReadMessagesAsync(output);
            IReadOnlyList<JsonElement> diagnostics =
            [
                .. messages
                    .Where(
                        static message =>
                            message.TryGetProperty(
                                "method",
                                out JsonElement method
                            ) &&
                            method.GetString() ==
                            "textDocument/publishDiagnostics"
                    )
                    .Select(
                        static message => message
                            .GetProperty("params")
                            .GetProperty("diagnostics")
                    ),
            ];

            using (Assert.EnterMultipleScope())
            {
                Assert.That(diagnostics, Has.Count.GreaterThanOrEqualTo(5));
                Assert.That(diagnostics[0].GetArrayLength(), Is.Zero);
                Assert.That(diagnostics[^1].GetArrayLength(), Is.GreaterThan(0));
                Assert.That(
                    diagnostics.Any(
                        static value => value.GetArrayLength() == 0
                    ),
                    Is.True
                );
                Assert.That(
                    diagnostics.Any(
                        static value => value.GetArrayLength() > 0
                    ),
                    Is.True
                );
            }
        }
        finally
        {
            Directory.Delete(workspace, true);
        }
    }

    [Test]
    public async Task AppliesDeclarativeRecursiveEnvironment()
    {
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"capabilities":{"workspace":{"configuration":true}},"workspaceFolders":[{"uri":"file:///workspace","name":"workspace"}]}}
            """,
            """
            {"jsonrpc":"2.0","method":"initialized","params":{}}
            """,
            """
            {"jsonrpc":"2.0","id":1,"result":[{"configuration":{"environment":{"types":[{"id":"node","name":"Node","properties":[{"name":"next","type":{"kind":"nullable","underlyingType":"Node"},"isOptional":true}]}],"globals":[{"id":"root","name":"root","type":"Node"}]}}}]}
            """,
            """
            {"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"file:///workspace/test.mu","languageId":"mulang","version":1,"text":"var node: Node = root; var next = node.next;"}}}
            """,
            """
            {"jsonrpc":"2.0","method":"shutdown","id":2}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement diagnostics = output
            .Single(
                static message =>
                    message.TryGetProperty("method", out JsonElement method) &&
                    method.GetString() == "textDocument/publishDiagnostics"
            )
            .GetProperty("params")
            .GetProperty("diagnostics");

        Assert.That(diagnostics.GetArrayLength(), Is.Zero);
    }

    [Test]
    public async Task RetainsLastValidConfiguration()
    {
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"capabilities":{"workspace":{"configuration":true}},"workspaceFolders":[{"uri":"file:///workspace","name":"workspace"}]}}
            """,
            """
            {"jsonrpc":"2.0","method":"initialized","params":{}}
            """,
            """
            {"jsonrpc":"2.0","id":1,"result":[{"configuration":{"compilationMode":"expression"}}]}
            """,
            """
            {"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"file:///workspace/test.mu","languageId":"mulang","version":1,"text":"1"}}}
            """,
            """
            {"jsonrpc":"2.0","method":"workspace/didChangeConfiguration","params":{"settings":{}}}
            """,
            """
            {"jsonrpc":"2.0","id":2,"result":[{"configuration":{"compilationMode":"invalid"}}]}
            """,
            """
            {"jsonrpc":"2.0","method":"textDocument/didChange","params":{"textDocument":{"uri":"file:///workspace/test.mu","version":2},"contentChanges":[{"text":"2"}]}}
            """,
            """
            {"jsonrpc":"2.0","method":"shutdown","id":99}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        IReadOnlyList<JsonElement> diagnostics =
        [
            .. output
                .Where(
                    static message =>
                        message.TryGetProperty("method", out JsonElement method) &&
                        method.GetString() == "textDocument/publishDiagnostics"
                )
                .Select(
                    static message => message
                        .GetProperty("params")
                        .GetProperty("diagnostics")
                ),
        ];
        JsonElement error = output.Single(
            static message =>
                message.TryGetProperty("method", out JsonElement method) &&
                method.GetString() == "window/showMessage"
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                diagnostics,
                Has.All.Matches<JsonElement>(
                    static value => value.GetArrayLength() == 0
                )
            );
            Assert.That(
                error
                    .GetProperty("params")
                    .GetProperty("message")
                    .GetString(),
                Does.Contain("Invalid MuLang configuration")
            );
        }
    }

    [TestCase("v1", "complete.muir", false)]
    [TestCase("v2", "diagnostic-attributes.muir", true)]
    public async Task ProvidesMuIrSemanticProtocolWithoutCompilation(string version, string fixture, bool visualStudio)
    {
        string source = ReadMuIrFixture(version, fixture);
        int declaration = source.IndexOf("slot %0 ", StringComparison.Ordinal) + 5;
        int read = source.IndexOf("%0", source.IndexOf(visualStudio ? "ins create-object" : "ins copy", StringComparison.Ordinal), StringComparison.Ordinal);
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            visualStudio,
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"capabilities":{"textDocument":{"documentSymbol":{"hierarchicalDocumentSymbolSupport":true}}}}}
            """,
            CreateOpenDocumentMessage("file:///test.muir", source),
            CreateMuIrRequest(10, "textDocument/hover", source, declaration),
            CreateMuIrRequest(11, "mulang/quickInfo", source, declaration),
            CreateMuIrRequest(12, "textDocument/definition", source, read),
            CreateMuIrRequest(13, "textDocument/references", source, declaration),
            CreateMuIrRequest(14, "textDocument/documentHighlight", source, declaration),
            CreateMuIrRequest(15, "textDocument/semanticTokens/full", source),
            CreateMuIrRequest(16, "textDocument/documentSymbol", source),
            CreateMuIrRequest(17, "textDocument/foldingRange", source),
            """
            {"jsonrpc":"2.0","method":"shutdown","id":99}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                output.Any(
                    static message => message.TryGetProperty("method", out JsonElement method) &&
                        method.GetString() == "textDocument/publishDiagnostics"
                ),
                Is.False
            );
            Assert.That(
                MuIrResponse(output, 10).GetProperty("contents").GetProperty("value").GetString(),
                Is.EqualTo(visualStudio ? "[local variable] result: int" : "[local variable] input: int")
            );
            Assert.That(MuIrResponse(output, 11).GetProperty("items")[0].GetProperty("parts").GetArrayLength(), Is.GreaterThan(1));
            Assert.That(MuIrResponse(output, 12).GetProperty("uri").GetString(), Is.EqualTo("file:///test.muir"));
            Assert.That(MuIrResponse(output, 12).GetProperty("range").GetProperty("start").GetRawText(), Is.EqualTo(MuIrPosition(source, declaration).GetRawText()));
            Assert.That(MuIrResponse(output, 13).GetArrayLength(), Is.GreaterThan(1));
            Assert.That(MuIrResponse(output, 14).EnumerateArray().Any(static highlight => highlight.GetProperty("kind").GetInt32() == 2), Is.True);
            Assert.That(MuIrResponse(output, 14).EnumerateArray().Any(static highlight => highlight.GetProperty("kind").GetInt32() == 3), Is.True);
            Assert.That(MuIrResponse(output, 15).GetProperty("data").GetArrayLength(), Is.GreaterThan(0));
            JsonElement function = MuIrResponse(output, 16).EnumerateArray().Single(static symbol => symbol.GetProperty("name").GetString() == "\"$entry\"");
            Assert.That(function.GetProperty("children").EnumerateArray().Any(static symbol => symbol.GetProperty("name").GetString() == "%0"), Is.True);
            Assert.That(function.GetProperty("children").EnumerateArray().Any(static symbol => symbol.GetProperty("name").GetString() == "lr0"), Is.EqualTo(visualStudio));
            Assert.That(
                MuIrResponse(output, 17)
                    .EnumerateArray()
                    .All(
                        static fold =>
                            fold.GetProperty("endLine").GetInt32() > fold.GetProperty("startLine").GetInt32()
                    ),
                Is.True
            );
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task MuIrDocumentedQuickInfoFormatsCommandsAndOperators(bool markdown)
    {
        string source = ReadMuIrFixture("v1", "complete.muir")
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\\u{1}", "😀", StringComparison.Ordinal)
            .Replace("\n    ins copy", " ins copy", StringComparison.Ordinal)
            .Replace("\n", "\r\n", StringComparison.Ordinal);
        string[] names = [ "copy", "branch", "user-call", "negate", "add", "value", "constant", "create-array", "create-object" ];
        string[] categories =
        [
            "instruction",
            "terminator",
            "instruction",
            "unary operator",
            "binary operator",
            "conversion kind",
            "instruction",
            "instruction",
            "instruction",
        ];
        int[] positions =
        [
            source.IndexOf("ins copy", StringComparison.Ordinal) + "ins ".Length,
            source.IndexOf("term branch", StringComparison.Ordinal) + "term ".Length,
            source.IndexOf("ins user-call", StringComparison.Ordinal) + "ins ".Length,
            source.IndexOf(" negate ", StringComparison.Ordinal) + 1,
            source.IndexOf(" add ", StringComparison.Ordinal) + 1,
            source.IndexOf("t7 value", StringComparison.Ordinal) + "t7 ".Length,
            source.IndexOf("ins constant", StringComparison.Ordinal) + "ins ".Length,
            source.IndexOf("ins create-array", StringComparison.Ordinal) + "ins ".Length,
            source.IndexOf("ins create-object", StringComparison.Ordinal) + "ins ".Length,
        ];
        IList<string> messages = new List<string>
        {
            markdown
                ? """
                  {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"capabilities":{"textDocument":{"hover":{"contentFormat":["markdown"]}}}}}
                  """
                : """
                  {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
                  """,
            CreateOpenDocumentMessage("file:///test.muir", source),
        };

        for (int index = 0; index < names.Length; index++)
        {
            messages.Add(CreateMuIrRequest(10 + index * 2, "textDocument/hover", source, positions[index]));
            messages.Add(CreateMuIrRequest(11 + index * 2, "mulang/quickInfo", source, positions[index]));
        }

        messages.Add("""{"jsonrpc":"2.0","method":"shutdown","id":99}""");
        messages.Add("""{"jsonrpc":"2.0","method":"exit"}""");
        IReadOnlyList<JsonElement> output = await RunServerAsync([ .. messages ]);

        using (Assert.EnterMultipleScope())
        {
            for (int index = 0; index < names.Length; index++)
            {
                JsonElement hover = MuIrResponse(output, 10 + index * 2);
                JsonElement quickInfo = MuIrResponse(output, 11 + index * 2);
                JsonElement item = quickInfo.GetProperty("items")[0];
                string text = hover.GetProperty("contents").GetProperty("value").GetString()!;
                Assert.That(item.GetProperty("category").GetString(), Is.EqualTo(categories[index]));
                Assert.That(item.GetProperty("content").GetString(), Is.EqualTo(names[index]));
                Assert.That(item.GetProperty("parts")[0].GetProperty("text").GetString(), Is.EqualTo(names[index]));
                Assert.That(item.GetProperty("description")[0].GetProperty("kind").GetString(), Is.EqualTo("text"));
                Assert.That(
                    text,
                    Does.StartWith(markdown ? $"*({categories[index]})* `{names[index]}`\n\n" : $"[{categories[index]}] {names[index]}\n\n")
                );
                Assert.That(text, Does.Not.Contain("```"));
                Assert.That(
                    hover.GetProperty("range").GetProperty("start").GetRawText(),
                    Is.EqualTo(MuIrPosition(source, positions[index]).GetRawText())
                );
                Assert.That(
                    quickInfo.GetProperty("range").GetProperty("end").GetRawText(),
                    Is.EqualTo(MuIrPosition(source, positions[index] + names[index].Length).GetRawText())
                );

                if (categories[index] is "unary operator" or "binary operator" or "conversion kind")
                {
                    Assert.That(item.TryGetProperty("arguments", out _), Is.False);
                }
            }

            JsonElement copy = MuIrResponse(output, 11).GetProperty("items")[0];
            JsonElement copyArguments = copy.GetProperty("arguments");
            Assert.That(copyArguments.GetArrayLength(), Is.EqualTo(3));
            Assert.That(copyArguments[0].GetProperty("index").GetInt32(), Is.EqualTo(1));
            Assert.That(copyArguments[0].GetProperty("indexLabel").GetString(), Is.EqualTo("#1A #1B"));
            Assert.That(copyArguments[0].GetProperty("name").GetString(), Is.EqualTo("sourceSpan"));
            Assert.That(copyArguments[0].GetProperty("type").GetString(), Is.EqualTo("span"));
            Assert.That(copyArguments[1].GetProperty("name").GetString(), Is.EqualTo("destination"));
            Assert.That(copyArguments[1].GetProperty("indexLabel").GetString(), Is.EqualTo("#2"));
            Assert.That(copyArguments[2].GetProperty("index").GetInt32(), Is.EqualTo(3));
            Assert.That(copyArguments[2].GetProperty("name").GetString(), Is.EqualTo("source"));
            Assert.That(
                MuIrResponse(output, 10).GetProperty("contents").GetProperty("value").GetString(),
                Is.EqualTo(
                    markdown
                        ? """
                          *(instruction)* `copy`

                          Copies a value between slots.

                          **Arguments**
                          - `#1A #1B` - `sourceSpan: span` - Source range, encoded as start offset and length.
                          - `#2` - `destination: slot` - Slot receiving the value.
                          - `#3` - `source: slot` - Slot providing the value.
                          """.Replace("\r\n", "\n", StringComparison.Ordinal)
                        : """
                          [instruction] copy

                          Copies a value between slots.

                          Arguments
                          - #1A #1B - sourceSpan: span - Source range, encoded as start offset and length.
                          - #2 - destination: slot - Slot receiving the value.
                          - #3 - source: slot - Slot providing the value.
                          """.Replace("\r\n", "\n", StringComparison.Ordinal)
                )
            );
            JsonElement callArguments = MuIrResponse(output, 15).GetProperty("items")[0].GetProperty("arguments");
            Assert.That(callArguments[1].GetProperty("type").GetString(), Is.EqualTo("slot | none"));
            Assert.That(callArguments[1].GetProperty("description")[1].GetProperty("kind").GetString(), Is.EqualTo("keyword"));
            Assert.That(callArguments[1].GetProperty("description")[1].GetProperty("text").GetString(), Is.EqualTo("none"));
            Assert.That(callArguments[4].GetProperty("index").GetInt32(), Is.EqualTo(5));
            Assert.That(callArguments[4].GetProperty("type").GetString(), Is.EqualTo("[slot]"));
            Assert.That(
                MuIrResponse(output, 14).GetProperty("contents").GetProperty("value").GetString(),
                Does.Contain(markdown ? "or `none` for a void call." : "or none for a void call.")
            );
            JsonElement constantArguments = MuIrResponse(output, 23).GetProperty("items")[0].GetProperty("arguments");
            Assert.That(constantArguments[3].GetProperty("index").GetInt32(), Is.EqualTo(4));
            Assert.That(constantArguments[3].GetProperty("indexLabel").GetString(), Is.EqualTo("#4A #4B?"));
            Assert.That(
                MuIrResponse(output, 22).GetProperty("contents").GetProperty("value").GetString(),
                Does.Contain(markdown ? "- `#4A #4B?` - `value: constant`" : "- #4A #4B? - value: constant")
            );
            Assert.That(
                MuIrResponse(output, 25).GetProperty("items")[0].GetProperty("arguments")[3].GetProperty("type").GetString(),
                Is.EqualTo("[slot]")
            );
            Assert.That(
                MuIrResponse(output, 24).GetProperty("contents").GetProperty("value").GetString(),
                Does.Contain(markdown ? "`elements: [slot]`" : "elements: [slot]")
            );
            Assert.That(
                MuIrResponse(output, 27).GetProperty("items")[0].GetProperty("arguments")[3].GetProperty("type").GetString(),
                Is.EqualTo("[string: slot]")
            );
            Assert.That(
                MuIrResponse(output, 26).GetProperty("contents").GetProperty("value").GetString(),
                Does.Contain(markdown ? "`properties: [string: slot]`" : "properties: [string: slot]")
            );
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task MuIrAttributeQuickInfoDocumentsPayloads(bool markdown)
    {
        string source = ReadMuIrFixture("v2", "diagnostic-attributes.muir")
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\"next\"", "\"😀next\"", StringComparison.Ordinal)
            .Replace("}\n  attribute program provider-global-name", "} attribute program provider-global-name", StringComparison.Ordinal)
            .Replace("\n", "\r\n", StringComparison.Ordinal);
        string[] names =
        [
            "source-document",
            "source-line-map",
            "provider-global-name",
            "provider-function-name",
            "source-name",
            "qualified-source-name",
            "declaration-span",
            "source-type-names",
        ];
        int[] argumentCounts = [ 1, 3, 2, 2, 1, 1, 1, 2 ];
        IList<string> messages = new List<string>
        {
            markdown
                ? """
                  {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"capabilities":{"textDocument":{"hover":{"contentFormat":["markdown"]}}}}}
                  """
                : """
                  {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
                  """,
            CreateOpenDocumentMessage("file:///test.muir", source),
        };

        for (int index = 0; index < names.Length; index++)
        {
            int position = source.IndexOf($" {names[index]} {{", StringComparison.Ordinal) + 1;
            messages.Add(CreateMuIrRequest(10 + index * 2, "textDocument/hover", source, position + 1));
            messages.Add(CreateMuIrRequest(11 + index * 2, "mulang/quickInfo", source, position + 1));
        }

        messages.Add("""{"jsonrpc":"2.0","method":"shutdown","id":99}""");
        messages.Add("""{"jsonrpc":"2.0","method":"exit"}""");
        IReadOnlyList<JsonElement> output = await RunServerAsync([ .. messages ]);

        using (Assert.EnterMultipleScope())
        {
            for (int index = 0; index < names.Length; index++)
            {
                int position = source.IndexOf($" {names[index]} {{", StringComparison.Ordinal) + 1;
                JsonElement hover = MuIrResponse(output, 10 + index * 2);
                JsonElement quickInfo = MuIrResponse(output, 11 + index * 2);
                JsonElement item = quickInfo.GetProperty("items")[0];
                string text = hover.GetProperty("contents").GetProperty("value").GetString()!;
                Assert.That(item.GetProperty("category").GetString(), Is.EqualTo("attribute"));
                Assert.That(item.GetProperty("content").GetString(), Is.EqualTo(names[index]));
                Assert.That(item.GetProperty("description")[0].GetProperty("kind").GetString(), Is.EqualTo("text"));
                Assert.That(item.GetProperty("arguments").GetArrayLength(), Is.EqualTo(argumentCounts[index]));
                Assert.That(
                    text,
                    Does.StartWith(markdown ? $"*(attribute)* `{names[index]}`\n\n" : $"[attribute] {names[index]}\n\n")
                );
                Assert.That(text, Does.Contain(markdown ? "**Arguments**\n- `" : "Arguments\n- #"));
                Assert.That(text, Does.Not.Contain("```"));
                Assert.That(
                    hover.GetProperty("range").GetProperty("start").GetRawText(),
                    Is.EqualTo(MuIrPosition(source, position).GetRawText())
                );
                Assert.That(
                    quickInfo.GetProperty("range").GetProperty("end").GetRawText(),
                    Is.EqualTo(MuIrPosition(source, position + names[index].Length).GetRawText())
                );
            }

            JsonElement lineMap = MuIrResponse(output, 13).GetProperty("items")[0].GetProperty("arguments");
            Assert.That(
                lineMap.EnumerateArray().Select(static argument => argument.GetProperty("name").GetString()),
                Is.EqualTo([ "sourceLength", "lineCount", "lineStarts" ])
            );
            Assert.That(lineMap[2].GetProperty("type").GetString(), Is.EqualTo("integer..."));
            Assert.That(lineMap[2].GetProperty("indexLabel").GetString(), Is.EqualTo("#3..."));
            Assert.That(
                MuIrResponse(output, 12).GetProperty("contents").GetProperty("value").GetString(),
                Does.Contain(markdown ? "`#3...` - `lineStarts: integer...`" : "#3... - lineStarts: integer...")
            );
            JsonElement declarationSpan = MuIrResponse(output, 23).GetProperty("items")[0].GetProperty("arguments");
            Assert.That(declarationSpan[0].GetProperty("type").GetString(), Is.EqualTo("span"));
            Assert.That(declarationSpan[0].GetProperty("indexLabel").GetString(), Is.EqualTo("#1A #1B"));
            Assert.That(
                MuIrResponse(output, 22).GetProperty("contents").GetProperty("value").GetString(),
                Does.Contain(markdown ? "`#1A #1B` - `sourceSpan: span`" : "#1A #1B - sourceSpan: span")
            );
            Assert.That(
                MuIrResponse(output, 25).GetProperty("items")[0].GetProperty("arguments")[1].GetProperty("type").GetString(),
                Is.EqualTo("[string]")
            );
            Assert.That(
                MuIrResponse(output, 18).GetProperty("contents").GetProperty("value").GetString(),
                Is.EqualTo(
                    markdown
                        ? """
                          *(attribute)* `source-name`

                          Records the source name of a function or slot.

                          **Arguments**
                          - `#1` - `name: string` - Source name displayed for the target.
                          """.Replace("\r\n", "\n", StringComparison.Ordinal)
                        : """
                          [attribute] source-name

                          Records the source name of a function or slot.

                          Arguments
                          - #1 - name: string - Source name displayed for the target.
                          """.Replace("\r\n", "\n", StringComparison.Ordinal)
                )
            );
        }
    }

    [TestCase("attribute function user \"user.double\" ", "qualified-source-name")]
    [TestCase("attribute function user \"user.double\" ", "source-name")]
    [TestCase("attribute slot user \"user.double\" %0 ", "source-name")]
    [TestCase("attribute slot entry %1 ", "source-name")]
    public void MuIrAttributeQuickInfoRecognizesFunctionAndSlotTargets(string prefix, string name)
    {
        string source = ReadMuIrFixture("v2", "user-function-names.muir")
            .Replace("user.double", "user{😀}", StringComparison.Ordinal);
        string targetPrefix = prefix.Replace("user.double", "user{😀}", StringComparison.Ordinal);
        int position = source.IndexOf($"{targetPrefix}{name}", StringComparison.Ordinal) + targetPrefix.Length;
        SourceText text = SourceText.From(source);
        MuIrEditorDocument document = new (source, text);
        EditorHover? hover = document.GetHover(EditorPositions.GetScalarOffset(text, position));
        Assert.That(document.Analysis.ReadResult.Success, Is.True);
        Assert.That(hover, Is.Not.Null);
        Assert.That(hover!.Items.Single().Category, Is.EqualTo("attribute"));
        Assert.That(hover.Items.Single().Content, Is.EqualTo(name));
        Assert.That(document.GetOccurrence(EditorPositions.GetScalarOffset(text, position)), Is.Null);
    }

    [Test]
    public void MuIrAttributeQuickInfoIgnoresStringsCommentsUnknownPayloadsAndUnsupportedTargets()
    {
        const string words = "attribute function entry source-name { attribute program source-document { \"https://example.com\" } }";
        string source = $"# {words}\n{ReadMuIrFixture("v2", "diagnostic-attributes.muir")}"
            .Replace("\"global.value\"", "\"source-name\"", StringComparison.Ordinal)
            .Replace(
                "attributes 10 {",
                $"attributes 11 {{\n  attribute program future {{ {words} }}",
                StringComparison.Ordinal
            );
        SourceText text = SourceText.From(source);
        MuIrEditorDocument document = new (source, text);
        Assert.That(document.Analysis.ReadResult.Success, Is.True);
        int position = -1;

        while ((position = source.IndexOf(words, position + 1, StringComparison.Ordinal)) >= 0)
        {
            for (int index = 0; index < words.Length; index++)
            {
                Assert.That(document.GetHover(EditorPositions.GetScalarOffset(text, position + index)), Is.Null);
            }
        }

        int quoted = source.IndexOf("\"source-name\"", StringComparison.Ordinal) + 1;
        int supported = source.IndexOf("attribute function entry source-name { \"main\"", StringComparison.Ordinal) + "attribute function entry ".Length;
        Assert.That(document.GetHover(EditorPositions.GetScalarOffset(text, quoted)), Is.Null);
        Assert.That(document.GetHover(EditorPositions.GetScalarOffset(text, supported)), Is.Not.Null);
        string unsupportedSource = source.Replace(
            "attribute function entry source-name { \"main\" }",
            "attribute program source-name { \"ignored\" }",
            StringComparison.Ordinal
        );
        SourceText unsupportedText = SourceText.From(unsupportedSource);
        MuIrEditorDocument unsupportedDocument = new (unsupportedSource, unsupportedText);
        int unsupported = unsupportedSource.IndexOf("attribute program source-name", StringComparison.Ordinal) + "attribute program ".Length;
        Assert.That(unsupportedDocument.Analysis.ReadResult.Success, Is.False);
        Assert.That(unsupportedDocument.GetHover(EditorPositions.GetScalarOffset(unsupportedText, unsupported)), Is.Null);
        MuIrEditorDocument invalid = new (source[..^4], SourceText.From(source[..^4]));
        Assert.That(invalid.GetHover(EditorPositions.GetScalarOffset(text, supported)), Is.Null);
    }

    [TestCase("v1", "complete.muir", 35)]
    [TestCase("v2", "exception-regions.muir", 3)]
    public void MuIrCommandQuickInfoCoversInstructionsAndTerminatorsWithoutAddingOccurrences(string version, string fixture, int count)
    {
        string source = ReadMuIrFixture(version, fixture);
        MuIrEditorDocument document = new (source, SourceText.From(source));
        MatchCollection commands =
            Regex.Matches(source, @"\b(ins|term)\s+([a-z-]+)");

        Assert.That(document.Analysis.ReadResult.Success, Is.True);
        Assert.That(commands, Has.Count.EqualTo(count));

        foreach (Match command in commands)
        {
            Group name = command.Groups[2];
            EditorHover? hover = document.GetHover(name.Index);
            Assert.That(hover, Is.Not.Null, name.Value);
            EditorHoverItem item = hover!.Items.Single();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(item.Content, Is.EqualTo(name.Value));
                Assert.That(item.Category, Is.EqualTo(command.Groups[1].Value == "ins" ? "instruction" : "terminator"));
                Assert.That(item.Description, Is.Not.Empty);
                Assert.That(item.Arguments[0].Name, Is.EqualTo("sourceSpan"));
                Assert.That(item.Arguments[0].Type, Is.EqualTo("span"));
                Assert.That(hover.Span, Is.EqualTo(new TextSpan(name.Index, name.Length)));
                Assert.That(document.GetOccurrence(name.Index), Is.Null);
            }
        }

        if (fixture == "exception-regions.muir")
        {
            EditorHoverItem resume = document.GetHover(source.IndexOf("resume", StringComparison.Ordinal))!.Items.Single();
            Assert.That(resume.Arguments, Has.Count.EqualTo(1));
        }
    }

    [TestCase("negate", "identity negate logical-not bitwise-not", "unary operator")]
    [TestCase("add", "add subtract multiply divide remainder left-shift right-shift less-than less-than-or-equal greater-than greater-than-or-equal structural-equal structural-not-equal identity-equal identity-not-equal bitwise-and bitwise-xor bitwise-or", "binary operator")]
    [TestCase("value", "value checked", "conversion kind")]
    public void MuIrOperatorQuickInfoUsesGrammaticalOperands(string original, string replacements, string category)
    {
        foreach (string replacement in replacements.Split(' '))
        {
            string source = ReadMuIrFixture("v1", "complete.muir")
                .Replace($" {original}\n", $" {replacement}\n", StringComparison.Ordinal)
                .Replace($" {original}\r\n", $" {replacement}\r\n", StringComparison.Ordinal)
                .Replace($" {original} ", $" {replacement} ", StringComparison.Ordinal);
            int position = original == "value"
                ? source.IndexOf($"t7 {replacement}", StringComparison.Ordinal) + "t7 ".Length
                : source.IndexOf($" {replacement} ", StringComparison.Ordinal) + 1;
            MuIrEditorDocument document = new (source, SourceText.From(source));
            EditorHover? hover = document.GetHover(position);
            Assert.That(hover, Is.Not.Null, replacement);
            EditorHoverItem item = hover!.Items.Single();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(item.Content, Is.EqualTo(replacement));
                Assert.That(item.Category, Is.EqualTo(category));
                Assert.That(item.Description, Is.Not.Empty);
                Assert.That(item.Arguments, Is.Empty);
                Assert.That(document.GetOccurrence(position), Is.Null);
            }
        }
    }

    [Test]
    public void MuIrCommandQuickInfoIgnoresStringsCommentsUnknownAttributesAndInvalidDocuments()
    {
        const string words = "ins copy 0 0 binary add unary negate convert value term return";
        string source = $"# {words}\n{ReadMuIrFixture("v2", "diagnostic-attributes.muir")}"
            .Replace("\"value\"", $"\"{words}\"", StringComparison.Ordinal)
            .Replace("attributes 10 {", $"attributes 11 {{\n  attribute program future {{ {words} }}", StringComparison.Ordinal);
        MuIrEditorDocument document = new (source, SourceText.From(source));
        Assert.That(document.Analysis.ReadResult.Success, Is.True);
        int position = -1;

        while ((position = source.IndexOf(words, position + 1, StringComparison.Ordinal)) >= 0)
        {
            for (int index = 0; index < words.Length; index++)
            {
                Assert.That(document.GetHover(position + index), Is.Null);
            }
        }

        int command = source.IndexOf("ins constant", StringComparison.Ordinal) + "ins ".Length;
        MuIrEditorDocument invalid = new (source[..^4], SourceText.From(source[..^4]));
        Assert.That(document.GetHover(command), Is.Not.Null);
        Assert.That(invalid.GetHover(command), Is.Null);
    }

    [TestCase("v1", "complete.muir", "slot ", "%0", "local variable", "input: int", "variable")]
    [TestCase("v1", "complete.muir", "slot ", "%2", "temporary variable", "%2: int?", "variable")]
    [TestCase("v1", "complete.muir", "slot ", "%11", "local variable", "result$: int", "variable")]
    [TestCase("v1", "complete.muir", "slot ", "%0 parameter", "parameter", "value: int", "parameter")]
    [TestCase("v1", "complete.muir", "user ", "\"user.call\"", "function", "\"user.call\"(value: int): void", "function")]
    [TestCase("v2", "diagnostic-attributes.muir", "slot ", "%0", "local variable", "result: int", "variable")]
    [TestCase("v2", "diagnostic-attributes.muir", "entry ", "\"$entry\"", "function", "main(): int", "function")]
    [TestCase("v2", "user-function-names.muir", "user ", "\"user.double\"", "function", "double(value: int): int", "function")]
    [TestCase("v2", "user-function-names.muir", "slot ", "%0 parameter", "parameter", "value: int", "parameter")]
    [TestCase("v2", "user-function-names.muir", "slot ", "%1 local t0 mutable", "local variable", "result: int", "variable")]
    [TestCase("v2", "exception-regions.muir", "block ", "bb0", "block", "bb0", "label")]
    [TestCase("v2", "exception-regions.muir", "lifetime-region ", "lr0", "lifetime region", "lr0", "label")]
    [TestCase("v2", "exception-regions.muir", "lifetime-region ", "lr1", "lifetime region", "lr1", "label")]
    [TestCase("v2", "exception-regions.muir", "exception-region ", "er0", "exception region", "er0", "label")]
    public async Task MuIrQuickInfoUsesSpecificCategoriesWithoutStructuralDetails(
        string version,
        string fixture,
        string prefix,
        string identifier,
        string category,
        string content,
        string identifierKind
    )
    {
        string source = ReadMuIrFixture(version, fixture);
        int position = source.IndexOf($"{prefix}{identifier}", StringComparison.Ordinal) + prefix.Length;
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            CreateOpenDocumentMessage("file:///test.muir", source),
            CreateMuIrRequest(10, "textDocument/hover", source, position),
            CreateMuIrRequest(11, "mulang/quickInfo", source, position),
            """
            {"jsonrpc":"2.0","method":"shutdown","id":99}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement item = MuIrResponse(output, 11).GetProperty("items")[0];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                MuIrResponse(output, 10).GetProperty("contents").GetProperty("value").GetString(),
                Is.EqualTo($"[{category}] {content}")
            );
            Assert.That(item.GetProperty("category").GetString(), Is.EqualTo(category));
            Assert.That(item.GetProperty("content").GetString(), Is.EqualTo(content));
            Assert.That(item.GetProperty("parts")[0].GetProperty("kind").GetString(), Is.EqualTo(identifierKind));
            Assert.That(
                item.GetProperty("parts")
                    .EnumerateArray()
                    .Where(static part => part.GetProperty("text").GetString() == "$")
                    .Select(static part => part.GetProperty("kind").GetString()),
                Has.All.EqualTo("operator")
            );
            Assert.That(
                string.Concat(item.GetProperty("parts").EnumerateArray().Select(static part => part.GetProperty("text").GetString())),
                Is.EqualTo(content)
            );
        }
    }

    [TestCase("double", null, "double")]
    [TestCase(null, "sample.double", "sample.double")]
    [TestCase(null, null, "\"user.double\"")]
    public void MuIrQuickInfoFallsBackToQualifiedAndInternalNames(
        string? sourceName,
        string? qualifiedSourceName,
        string functionName
    )
    {
        string fixture = ReadMuIrFixture("v2", "user-function-names.muir");
        IList<string> attributes = new List<string>();

        if (sourceName is not null)
        {
            attributes.Add($"  attribute function user \"user.double\" source-name {{ \"{sourceName}\" }}");
        }

        if (qualifiedSourceName is not null)
        {
            attributes.Add($"  attribute function user \"user.double\" qualified-source-name {{ \"{qualifiedSourceName}\" }}");
        }

        string source = $"{fixture[..fixture.IndexOf("attributes ", StringComparison.Ordinal)]}attributes {attributes.Count} {{\n{string.Join("\n", attributes)}\n}}\nend\n";
        MuIrEditorDocument projection = new (source, SourceText.From(source));
        int functionPosition = source.IndexOf("user \"user.double\"", StringComparison.Ordinal) + "user ".Length;
        int parameterPosition = source.IndexOf("slot %0 parameter", StringComparison.Ordinal) + "slot ".Length;
        EditorHoverItem function = projection.Occurrences.Single(
                occurrence => occurrence.Span.Start == functionPosition
            )
            .HoverItems
            .Single();
        EditorHoverItem parameter = projection.Occurrences.Single(
                occurrence => occurrence.Span.Start == parameterPosition
            )
            .HoverItems
            .Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(function.Content, Is.EqualTo($"{functionName}(%0: int): int"));
            Assert.That(parameter.Content, Is.EqualTo("%0: int"));
            Assert.That(parameter.Parts[0].Kind, Is.EqualTo(SemanticHoverPartKind.Parameter));
        }
    }

    [TestCase("v1", "complete.muir", "type ", "t0", "int", "int")]
    [TestCase("v1", "complete.muir", "type ", "t2", "int?", "int")]
    [TestCase("v1", "complete.muir", "type ", "t8", "number[]$", "number")]
    [TestCase("v1", "complete.muir", "type ", "t9", "{ items: number[]$ }", "number")]
    [TestCase("v1", "complete.muir", "type ", "t6", "@{\n  label?: string,\n  value: int\n}", "string,int")]
    [TestCase("v1", "complete.muir", "slot ", "%6", "%6: @{\n  label?: string,\n  value: int\n}", "string,int")]
    [TestCase("v1", "complete.muir", "slot ", "%0", "input: int", "int")]
    [TestCase("v1", "complete.muir", "user ", "\"user.call\"", "\"user.call\"(value: int): void", "int,void")]
    [TestCase("v2", "recursive-types.muir", "type ", "t1", "Node = {\n  next$?: Node,\n  payload: primitive\n}", "primitive")]
    [TestCase("v2", "recursive-types.muir", "slot ", "%2", "%2: Node", "")]
    [TestCase("v2", "recursive-types.muir", "entry ", "\"$entry\"", "\"$entry\"(): Node", "")]
    public async Task MuIrQuickInfoClassifiesIntrinsicTypesAsKeywords(
        string version,
        string fixture,
        string prefix,
        string identifier,
        string content,
        string keywords
    )
    {
        string source = ReadMuIrFixture(version, fixture);
        int position = source.IndexOf($"{prefix}{identifier}", StringComparison.Ordinal) + prefix.Length;
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            CreateOpenDocumentMessage("file:///test.muir", source),
            CreateMuIrRequest(10, "mulang/quickInfo", source, position),
            CreateMuIrRequest(11, "textDocument/hover", source, position),
            """
            {"jsonrpc":"2.0","method":"shutdown","id":99}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        JsonElement item = MuIrResponse(output, 10).GetProperty("items")[0];
        IReadOnlyList<(string? Kind, string? Text)> parts =
        [
            .. item.GetProperty("parts")
                .EnumerateArray()
                .Select(
                    static part => (part.GetProperty("kind").GetString(), part.GetProperty("text").GetString())
                ),
        ];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(item.GetProperty("content").GetString(), Is.EqualTo(content));
            Assert.That(string.Concat(parts.Select(static part => part.Text)), Is.EqualTo(content));
            Assert.That(
                MuIrResponse(output, 11).GetProperty("contents").GetProperty("value").GetString(),
                Is.EqualTo($"[{item.GetProperty("category").GetString()}] {content}")
            );

            foreach (string keyword in keywords.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                Assert.That(parts, Does.Contain(("keyword", keyword)));
                Assert.That(parts.Any(part => part.Text == keyword && part.Kind != "keyword"), Is.False);
            }

            Assert.That(
                parts.Where(static part => part.Text?.StartsWith('t') == true),
                Has.All.Matches<(string? Kind, string? Text)>(static part => part.Kind == "type")
            );
            Assert.That(
                parts.Where(static part => part.Text is "?" or "$"),
                Has.All.Matches<(string? Kind, string? Text)>(static part => part.Kind == "operator")
            );
            Assert.That(
                parts.Where(static part => part.Text == "[]"),
                Has.All.Matches<(string? Kind, string? Text)>(static part => part.Kind == "punctuation")
            );
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task MuIrRecursiveTypeQuickInfoDistinguishesDeclarationsAndUses(bool markdown)
    {
        string source = ReadMuIrFixture("v2", "recursive-types.muir")
            .Replace("attributes 1", "attributes 0", StringComparison.Ordinal)
            .Replace("attribute type t1 source-type-names { 1 [\"Node\"] }", "", StringComparison.Ordinal);
        int declaration = source.IndexOf("type t1", StringComparison.Ordinal) + "type ".Length;
        int reference = source.IndexOf("entry \"$entry\" t1", StringComparison.Ordinal) + "entry \"$entry\" ".Length;
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            markdown
                ? """
                  {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"capabilities":{"textDocument":{"hover":{"contentFormat":["markdown"]}}}}}
                  """
                : """
                  {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
                  """,
            CreateOpenDocumentMessage("file:///test.muir", source),
            CreateMuIrRequest(10, "textDocument/hover", source, declaration),
            CreateMuIrRequest(11, "textDocument/hover", source, reference),
            CreateMuIrRequest(12, "mulang/quickInfo", source, declaration),
            CreateMuIrRequest(13, "mulang/quickInfo", source, reference),
            """
            {"jsonrpc":"2.0","method":"shutdown","id":99}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );
        const string signature = "t1 = {\n  next$?: «t1»,\n  payload: primitive\n}";
        JsonElement declarationItem = MuIrResponse(output, 12).GetProperty("items")[0];
        JsonElement referenceItem = MuIrResponse(output, 13).GetProperty("items")[0];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                MuIrResponse(output, 10).GetProperty("contents").GetProperty("value").GetString(),
                Is.EqualTo(markdown ? $"*(type)*\n```muir\n{signature}\n```" : $"[type] {signature}")
            );
            Assert.That(
                MuIrResponse(output, 11).GetProperty("contents").GetProperty("value").GetString(),
                Is.EqualTo(markdown ? "*(type)* «t1»" : "[type] «t1»")
            );
            Assert.That(declarationItem.GetProperty("content").GetString(), Is.EqualTo(signature));
            Assert.That(referenceItem.GetProperty("content").GetString(), Is.EqualTo("«t1»"));
            Assert.That(referenceItem.GetProperty("parts")[0].GetProperty("kind").GetString(), Is.EqualTo("type"));
            Assert.That(
                declarationItem.GetProperty("parts")
                    .EnumerateArray()
                    .Any(
                        static part => part.GetProperty("text").GetString() == "«t1»" &&
                            part.GetProperty("kind").GetString() == "type"
                    ),
                Is.True
            );
        }
    }

    [TestCase("closed 0 []", "{}")]
    [TestCase("open 0 []", "@{}")]
    [TestCase("closed 1 [\"first-name\" t0 required mutable]", "{ \"first-name\": int }")]
    [TestCase("closed 1 [\"if\" t0 optional readonly]", "{ \"if\"$?: int }")]
    [TestCase("closed 1 [\"line\\nbreak\" t0 required mutable]", "{ \"line\\nbreak\": int }")]
    public void MuIrQuickInfoFormatsEmptyObjectsAndPropertyNames(string definition, string content)
    {
        string source = ReadMuIrFixture("v2", "diagnostic-attributes.muir")
            .Replace("closed 1 [\"value\" t0 required mutable]", definition, StringComparison.Ordinal);
        SourceText text = SourceText.From(source);
        MuIrEditorDocument projection = new (source, text);
        int position = source.IndexOf("type t1", StringComparison.Ordinal) + "type ".Length;
        EditorOccurrence declaration = projection.Occurrences.Single(
            occurrence => occurrence.Span.Start == position
        );

        Assert.That(declaration.HoverItems.Single().Content, Is.EqualTo($"Item·Record = {content}"));
    }

    [Test]
    public async Task MuIrEditsDiscardInvalidSemanticsAndRecoverWithLanguageIdRouting()
    {
        const string uri = "file:///test.ir";
        string source = ReadMuIrFixture("v2", "diagnostic-attributes.muir");
        int slot = source.IndexOf("slot %0", StringComparison.Ordinal) + 5;
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            CreateOpenDocumentMessage(uri, source).Replace("\"languageId\":\"mulang\"", "\"languageId\":\"muir\"", StringComparison.Ordinal),
            CreateMuIrRequest(10, "textDocument/hover", source, slot, uri),
            CreateChangeDocumentMessage(uri, 2, "muir 2\nmode program"),
            CreateMuIrRequest(11, "textDocument/hover", source, slot, uri),
            CreateMuIrRequest(12, "textDocument/semanticTokens/full", source, 0, uri),
            CreateMuIrRequest(13, "textDocument/documentSymbol", source, 0, uri),
            CreateMuIrRequest(14, "textDocument/foldingRange", source, 0, uri),
            CreateChangeDocumentMessage(uri, 3, "muir 3"),
            CreateMuIrRequest(15, "textDocument/definition", source, slot, uri),
            CreateMuIrRequest(16, "textDocument/references", source, slot, uri),
            CreateMuIrRequest(17, "textDocument/documentHighlight", source, slot, uri),
            CreateChangeDocumentMessage(uri, 4, source),
            CreateMuIrRequest(18, "textDocument/hover", source, slot, uri),
            """
            {"jsonrpc":"2.0","method":"textDocument/didClose","params":{"textDocument":{"uri":"file:///test.ir"}}}
            """,
            CreateMuIrRequest(19, "textDocument/hover", source, slot, uri),
            CreateOpenDocumentMessage(uri, source).Replace("\"languageId\":\"mulang\"", "\"languageId\":\"muir\"", StringComparison.Ordinal),
            CreateMuIrRequest(20, "textDocument/hover", source, slot, uri),
            """
            {"jsonrpc":"2.0","method":"shutdown","id":99}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(MuIrResponse(output, 10).ValueKind, Is.EqualTo(JsonValueKind.Object));
            Assert.That(MuIrResponse(output, 11).ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(MuIrResponse(output, 12).GetProperty("data").GetArrayLength(), Is.Zero);
            Assert.That(MuIrResponse(output, 13).GetArrayLength(), Is.Zero);
            Assert.That(MuIrResponse(output, 14).GetArrayLength(), Is.Zero);
            Assert.That(MuIrResponse(output, 15).ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(MuIrResponse(output, 16).ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(MuIrResponse(output, 17).ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(MuIrResponse(output, 18).ValueKind, Is.EqualTo(JsonValueKind.Object));
            Assert.That(MuIrResponse(output, 19).ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(MuIrResponse(output, 20).ValueKind, Is.EqualTo(JsonValueKind.Object));
            Assert.That(
                output.Any(
                    static message => message.TryGetProperty("method", out JsonElement method) &&
                        method.GetString() == "textDocument/publishDiagnostics"
                ),
                Is.False
            );
        }
    }

    [Test]
    public async Task MuIrReferencesRemainScopedAndHonorDeclarations()
    {
        string source = ReadMuIrFixture("v1", "complete.muir");
        int entrySlot = source.IndexOf("slot %0", StringComparison.Ordinal) + 5;
        int userSlot = source.LastIndexOf("slot %0", StringComparison.Ordinal) + 5;
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            CreateOpenDocumentMessage("file:///test.muir", source),
            CreateOpenDocumentMessage("file:///other.muir", source),
            CreateMuIrRequest(10, "textDocument/references", source, entrySlot),
            CreateMuIrRequest(11, "textDocument/references", source, userSlot, includeDeclaration: true),
            CreateMuIrRequest(12, "textDocument/references", source, entrySlot, includeDeclaration: true),
            CreateMuIrRequest(13, "textDocument/definition", source, source.IndexOf("\"user.call\"", StringComparison.Ordinal)),
            """
            {"jsonrpc":"2.0","method":"shutdown","id":99}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(MuIrResponse(output, 11).GetArrayLength(), Is.EqualTo(1));
            Assert.That(MuIrResponse(output, 12).GetArrayLength(), Is.EqualTo(MuIrResponse(output, 10).GetArrayLength() + 1));
            Assert.That(
                MuIrResponse(output, 12)
                    .EnumerateArray()
                    .All(
                        static location =>
                            location.GetProperty("uri").GetString() == "file:///test.muir"
                    ),
                Is.True
            );
            Assert.That(
                MuIrResponse(output, 13).GetProperty("range").GetProperty("start").GetRawText(),
                Is.EqualTo(MuIrPosition(source, source.LastIndexOf("\"user.call\"", StringComparison.Ordinal)).GetRawText())
            );
        }
    }

    [Test]
    public async Task MuIrWireTypesUnicodeAndUnknownAttributesKeepExactIdentity()
    {
        string fixture = ReadMuIrFixture("v2", "diagnostic-attributes.muir")
            .Replace("types 2", "types 3", StringComparison.Ordinal)
            .Replace("entry \"$entry\" t0", "type t2 intrinsic int\nentry \"😀\" t2", StringComparison.Ordinal)
            .Replace("attributes 10 {", "attributes 11 {\n  attribute program future { \"%0 t0 bb0\" t2 }\n", StringComparison.Ordinal)
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        string source = $"# 😀 t0 %0\r\n{fixture.Replace("\n", "\r\n", StringComparison.Ordinal)}";
        int equalTypeReference = source.IndexOf("\"😀\" t2", StringComparison.Ordinal) + "\"😀\" ".Length;
        int attribute = source.IndexOf("attribute type t1", StringComparison.Ordinal) + "attribute type ".Length;
        int unknown = source.IndexOf("\"%0 t0 bb0\"", StringComparison.Ordinal) + 2;
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"capabilities":{"textDocument":{"hover":{"contentFormat":["markdown"]},"foldingRange":{"lineFoldingOnly":true}}}}}
            """,
            CreateOpenDocumentMessage("file:///test.muir", source),
            CreateMuIrRequest(10, "textDocument/definition", source, equalTypeReference),
            CreateMuIrRequest(11, "textDocument/hover", source, attribute),
            CreateMuIrRequest(12, "textDocument/hover", source, unknown),
            CreateMuIrRequest(13, "textDocument/documentSymbol", source),
            CreateMuIrRequest(14, "textDocument/foldingRange", source),
            CreateMuIrRequest(15, "textDocument/semanticTokens/full", source),
            """
            {"jsonrpc":"2.0","method":"shutdown","id":99}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                MuIrResponse(output, 10).GetProperty("range").GetProperty("start").GetRawText(),
                Is.EqualTo(MuIrPosition(source, source.IndexOf("type t2", StringComparison.Ordinal) + 5).GetRawText())
            );
            Assert.That(MuIrResponse(output, 11).GetProperty("contents").GetProperty("value").GetString(), Is.EqualTo("*(type)* Item·Record"));
            Assert.That(MuIrResponse(output, 12).ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(MuIrResponse(output, 13).EnumerateArray().Count(static symbol => symbol.GetProperty("kind").GetInt32() == 5), Is.EqualTo(3));
            Assert.That(MuIrResponse(output, 14).GetArrayLength(), Is.GreaterThan(0));
            Assert.That(MuIrResponse(output, 14).EnumerateArray().Any(static fold => fold.TryGetProperty("startCharacter", out _)), Is.False);
            JsonElement data = MuIrResponse(output, 15).GetProperty("data");
            IList<(int Line, int Character, int Length, int Kind)> tokens = new List<(int, int, int, int)>();
            int line = 0;
            int character = 0;

            for (int index = 0; index < data.GetArrayLength(); index += 5)
            {
                int deltaLine = data[index].GetInt32();
                line += deltaLine;
                character = (deltaLine == 0 ? character : 0) + data[index + 1].GetInt32();
                tokens.Add((line, character, data[index + 2].GetInt32(), data[index + 3].GetInt32()));
            }

            JsonElement expected = MuIrPosition(source, equalTypeReference);
            Assert.That(tokens, Does.Contain((expected.GetProperty("line").GetInt32(), expected.GetProperty("character").GetInt32(), 2, 0)));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ReturnsMuLangHierarchicalSymbolsAndStructuralFolding(bool lineOnly)
    {
        const string uri = "file:///test.mu";
        const string source = """
                              type Item {
                                count: int
                              };
                              func run(value: int): void {
                                var text = "😀"; if (true) {
                                  var nested = value;
                                }
                                var data = {
                                  count = 1
                                };
                                var items = [
                                  1,
                                  2
                                ];
                              }
                              """;
        string initialize = JsonSerializer.Serialize(
            new
            {
                jsonrpc = "2.0",
                id = 1,
                method = "initialize",
                @params = new
                {
                    capabilities = new
                    {
                        textDocument = new
                        {
                            documentSymbol = new { hierarchicalDocumentSymbolSupport = true },
                            foldingRange = new { lineFoldingOnly = lineOnly },
                        },
                    },
                },
            }
        );
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            initialize,
            CreateOpenDocumentMessage(uri, source),
            CreateMuIrRequest(10, "textDocument/documentSymbol", source, uri: uri),
            CreateMuIrRequest(11, "textDocument/foldingRange", source, uri: uri),
            """{"jsonrpc":"2.0","method":"shutdown","id":99}""",
            """{"jsonrpc":"2.0","method":"exit"}"""
        );
        JsonElement symbols = MuIrResponse(output, 10);
        JsonElement function = symbols[1];
        JsonElement folds = MuIrResponse(output, 11);
        int nestedOpen = source.IndexOf('{', source.IndexOf("if (true)", StringComparison.Ordinal));
        int nestedClose = source.IndexOf('}', nestedOpen);
        JsonElement openPosition = MuIrPosition(source, nestedOpen);
        JsonElement closePosition = MuIrPosition(source, nestedClose);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(symbols.GetArrayLength(), Is.EqualTo(2));
            Assert.That(symbols[0].GetProperty("kind").GetInt32(), Is.EqualTo(5));
            Assert.That(symbols[0].GetProperty("children")[0].GetProperty("name").GetString(), Is.EqualTo("count"));
            Assert.That(function.GetProperty("kind").GetInt32(), Is.EqualTo(12));
            Assert.That(
                function.GetProperty("children").EnumerateArray().Select(static child => child.GetProperty("name").GetString()),
                Is.EqualTo([ "value", "text", "nested", "data", "items" ])
            );
            Assert.That(
                function.GetProperty("range").GetProperty("start").GetRawText(),
                Is.EqualTo(MuIrPosition(source, source.IndexOf("func ", StringComparison.Ordinal)).GetRawText())
            );
            Assert.That(
                function.GetProperty("selectionRange").GetProperty("start").GetRawText(),
                Is.EqualTo(MuIrPosition(source, source.IndexOf("run(", StringComparison.Ordinal)).GetRawText())
            );
            Assert.That(
                function.GetProperty("children")[2].GetProperty("selectionRange").GetProperty("start").GetRawText(),
                Is.EqualTo(MuIrPosition(source, source.IndexOf("nested =", StringComparison.Ordinal)).GetRawText())
            );
            Assert.That(folds.GetArrayLength(), Is.EqualTo(5));
            JsonElement nested = folds[2];
            Assert.That(nested.GetProperty("startLine").GetInt32(), Is.EqualTo(openPosition.GetProperty("line").GetInt32()));
            Assert.That(nested.GetProperty("endLine").GetInt32(), Is.EqualTo(closePosition.GetProperty("line").GetInt32()));

            if (lineOnly)
            {
                Assert.That(nested.TryGetProperty("startCharacter", out _), Is.False);
            }
            else
            {
                Assert.That(nested.GetProperty("startCharacter").GetInt32(), Is.EqualTo(openPosition.GetProperty("character").GetInt32()));
                Assert.That(nested.GetProperty("endCharacter").GetInt32(), Is.EqualTo(closePosition.GetProperty("character").GetInt32() + 1));
            }
        }
    }

    [Test]
    public async Task MuLangStructureRecoversAcrossEditsAndConfigurationChanges()
    {
        const string uri = "file:///test.mulang";
        const string valid = "func run(value: int): void {\r\n  var local = value;\r\n}";
        const string invalid = "func run(value: int): void {\r\n  var local = ;";
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""",
            CreateOpenDocumentMessage(uri, valid),
            CreateMuIrRequest(10, "textDocument/documentSymbol", valid, uri: uri),
            CreateMuIrRequest(11, "textDocument/foldingRange", valid, uri: uri),
            CreateChangeDocumentMessage(uri, 2, invalid),
            CreateMuIrRequest(12, "textDocument/documentSymbol", invalid, uri: uri),
            CreateMuIrRequest(13, "textDocument/foldingRange", invalid, uri: uri),
            CreateChangeDocumentMessage(uri, 3, valid),
            CreateMuIrRequest(14, "textDocument/foldingRange", valid, uri: uri),
            """{"jsonrpc":"2.0","method":"workspace/didChangeConfiguration","params":{"settings":{"mulang":{"configuration":{"compilationMode":"expression"}}}}}""",
            CreateChangeDocumentMessage(uri, 4, "{\r\n count = 1\r\n}"),
            CreateMuIrRequest(15, "textDocument/documentSymbol", valid, uri: uri),
            CreateMuIrRequest(16, "textDocument/foldingRange", valid, uri: uri),
            """{"jsonrpc":"2.0","method":"workspace/didChangeConfiguration","params":{"settings":{"mulang":{"configuration":{"compilationMode":"program"}}}}}""",
            CreateChangeDocumentMessage(uri, 5, valid),
            CreateMuIrRequest(17, "textDocument/documentSymbol", valid, uri: uri),
            CreateMuIrRequest(18, "textDocument/foldingRange", valid, uri: uri),
            """{"jsonrpc":"2.0","method":"shutdown","id":99}""",
            """{"jsonrpc":"2.0","method":"exit"}"""
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                MuIrResponse(output, 10).EnumerateArray().Select(static symbol => symbol.GetProperty("name").GetString()),
                Is.EqualTo([ "run", "value", "local" ])
            );
            Assert.That(MuIrResponse(output, 10)[1].GetProperty("containerName").GetString(), Is.EqualTo("run"));
            Assert.That(MuIrResponse(output, 11).GetArrayLength(), Is.EqualTo(1));
            Assert.That(
                MuIrResponse(output, 12).EnumerateArray().Select(static symbol => symbol.GetProperty("name").GetString()),
                Is.EqualTo([ "run", "value", "local" ])
            );
            Assert.That(MuIrResponse(output, 13).GetArrayLength(), Is.Zero);
            Assert.That(MuIrResponse(output, 14).GetArrayLength(), Is.EqualTo(1));
            Assert.That(MuIrResponse(output, 15).GetArrayLength(), Is.Zero);
            Assert.That(MuIrResponse(output, 16).GetArrayLength(), Is.EqualTo(1));
            Assert.That(MuIrResponse(output, 17).GetArrayLength(), Is.EqualTo(3));
            Assert.That(MuIrResponse(output, 18).GetArrayLength(), Is.EqualTo(1));
        }
    }

    [TestCase("mulang", false)]
    [TestCase("mulang", true)]
    [TestCase("v1", false)]
    [TestCase("v1", true)]
    [TestCase("v2", false)]
    [TestCase("v2", true)]
    public async Task FoldingIncludesClosingDelimitersAndTwoLineRegions(string language, bool lineOnly)
    {
        string source = language == "mulang"
            ? "var items = [\r\n \"😀\"]; var after = 1;"
            : ReadMuIrFixture(language, "minimal.muir").Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);
        string uri = language == "mulang" ? "file:///test.mu" : "file:///test.muir";
        int closingOffset = language == "mulang"
            ? source.IndexOf(']')
            : source.LastIndexOf('}');
        JsonElement closingPosition = MuIrPosition(source, closingOffset + 1);
        string initialize = JsonSerializer.Serialize(
            new
            {
                jsonrpc = "2.0",
                id = 1,
                method = "initialize",
                @params = new
                {
                    capabilities = new
                    {
                        textDocument = new
                        {
                            foldingRange = new { lineFoldingOnly = lineOnly },
                        },
                    },
                },
            }
        );
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            initialize,
            CreateOpenDocumentMessage(uri, source),
            CreateMuIrRequest(10, "textDocument/foldingRange", source, uri: uri),
            """{"jsonrpc":"2.0","method":"shutdown","id":99}""",
            """{"jsonrpc":"2.0","method":"exit"}"""
        );
        JsonElement folds = MuIrResponse(output, 10);
        JsonElement region = folds.EnumerateArray()
            .Single(
                fold => fold.GetProperty("endLine").GetInt32() == closingPosition.GetProperty("line").GetInt32()
            );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(folds.GetArrayLength(), Is.EqualTo(language == "mulang" ? 1 : language == "v1" ? 2 : 3));

            if (lineOnly)
            {
                Assert.That(region.TryGetProperty("endCharacter", out _), Is.False);
            }
            else
            {
                Assert.That(region.GetProperty("endCharacter").GetInt32(), Is.EqualTo(closingPosition.GetProperty("character").GetInt32()));
            }

            if (language != "v1")
            {
                Assert.That(region.GetProperty("endLine").GetInt32(), Is.EqualTo(region.GetProperty("startLine").GetInt32() + 1));
            }
        }
    }

    private static string ReadMuIrFixture(string version, string name) =>
        File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "MuIrFixtures", version, name));

    [TestCase("exception-regions.muir")]
    [TestCase("recursive-types.muir")]
    public async Task MuIrStructuralDeclarationsResolveWithoutExecutionValidation(string fixture)
    {
        string source = ReadMuIrFixture("v2", fixture);
        SourceText text = SourceText.From(source);
        MuIrEditorDocument projection = new (source, text);
        IReadOnlyList<EditorOccurrence> declarations =
            [ .. projection.Occurrences.Where(static occurrence => occurrence.Role == SemanticOccurrenceRole.Declaration) ];
        IList<string> messages = new List<string>
        {
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""",
            CreateOpenDocumentMessage("file:///test.muir", source),
        };

        for (int index = 0; index < declarations.Count; index++)
        {
            messages.Add(
                CreateMuIrRequest(
                    10 + index,
                    "textDocument/definition",
                    source,
                    text.GetUtf16Offset(declarations[index].Span.Start)
                )
            );
        }

        messages.Add("""{"jsonrpc":"2.0","method":"shutdown","id":99}""");
        messages.Add("""{"jsonrpc":"2.0","method":"exit"}""");
        IReadOnlyList<JsonElement> output = await RunServerAsync([ .. messages ]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(projection.Analysis.ReadResult.Success, Is.True);

            for (int index = 0; index < declarations.Count; index++)
            {
                Assert.That(
                    MuIrResponse(output, 10 + index).GetProperty("range").GetProperty("start").GetRawText(),
                    Is.EqualTo(MuIrPosition(source, text.GetUtf16Offset(declarations[index].Span.Start)).GetRawText())
                );
                Assert.That(declarations[index].HoverItems, Is.Not.Empty);
            }

            if (fixture == "exception-regions.muir")
            {
                Assert.That(
                    projection.Symbols.SelectMany(static symbol => symbol.Children)
                        .Any(
                            static symbol => symbol.Name.StartsWith("er", StringComparison.Ordinal)
                        ),
                    Is.True
                );
            }
            else
            {
                Assert.That(
                    projection.Occurrences.Any(
                        static occurrence =>
                            occurrence.HoverItems.Any(static item => item.Content.Contains("next$?: Node", StringComparison.Ordinal))
                    ),
                    Is.True
                );
            }
        }
    }

    [Test]
    public async Task MuIrUnresolvedCallsAndConfigurationRefreshDoNotPublishDiagnostics()
    {
        string fixture = ReadMuIrFixture("v1", "complete.muir");
        int call = fixture.IndexOf("\"user.call\"", StringComparison.Ordinal);
        string source = fixture[..call] + "\"undefined\"" + fixture[(call + "\"user.call\"".Length)..];
        IReadOnlyList<JsonElement> output = await RunServerAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}
            """,
            CreateOpenDocumentMessage("file:///test.muir", source),
            CreateOpenDocumentMessage("file:///source.mu", "var value = 1;"),
            """
            {"jsonrpc":"2.0","method":"workspace/didChangeConfiguration","params":{"settings":{"mulang":{"compilationMode":"expression"}}}}
            """,
            CreateMuIrRequest(10, "textDocument/hover", source, call),
            CreateMuIrRequest(11, "textDocument/definition", source, call),
            CreateMuIrRequest(12, "textDocument/semanticTokens/full", source),
            """
            {"jsonrpc":"2.0","method":"shutdown","id":99}
            """,
            """
            {"jsonrpc":"2.0","method":"exit"}
            """
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(MuIrResponse(output, 10).ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(MuIrResponse(output, 11).ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(MuIrResponse(output, 12).GetProperty("data").GetArrayLength(), Is.GreaterThan(0));
            Assert.That(
                output.Where(
                        static message => message.TryGetProperty("method", out JsonElement method) &&
                            method.GetString() == "textDocument/publishDiagnostics"
                    )
                    .All(
                        static message =>
                            message.GetProperty("params").GetProperty("uri").GetString() == "file:///source.mu"
                    ),
                Is.True
            );
        }
    }

    private static JsonElement MuIrResponse(IReadOnlyList<JsonElement> output, int id) =>
        output.Single(message => message.TryGetProperty("id", out JsonElement value) && value.GetInt32() == id).GetProperty("result");

    private static JsonElement MuIrPosition(string source, int offset)
    {
        using JsonDocument position = JsonDocument.Parse(
            JsonSerializer.Serialize(
                new
                {
                    line = source[..offset].Count(static character => character == '\n'),
                    character = offset - source.LastIndexOf('\n', Math.Max(0, offset - 1)) - 1,
                }
            )
        );
        return position.RootElement.Clone();
    }

    private static string CreateMuIrRequest(
        int id,
        string method,
        string source,
        int offset = 0,
        string uri = "file:///test.muir",
        bool includeDeclaration = false
    ) => JsonSerializer.Serialize(
        new
        {
            jsonrpc = "2.0",
            id,
            method,
            @params = new
            {
                textDocument = new { uri },
                position = MuIrPosition(source, offset),
                context = new { includeDeclaration },
                _muLang_solutionDocumentUris = Array.Empty<string>(),
            },
        }
    );

    private static Task<IReadOnlyList<JsonElement>> RunServerAsync(
        params string[] messages
    )
    {
        return RunServerAsync(false, messages);
    }

    private static Task<IReadOnlyList<JsonElement>> RunServerAsync(
        bool useVisualStudioClassifications,
        params string[] messages
    )
    {
        return RunServerCoreAsync(
            useVisualStudioClassifications,
            null,
            messages
        );
    }

    private static Task<IReadOnlyList<JsonElement>>
        RunServerWithWorkspaceRootAsync(
            string workspaceRoot,
            params string[] messages
        )
    {
        return RunServerCoreAsync(true, workspaceRoot, messages);
    }

    private static async Task<IReadOnlyList<JsonElement>> RunServerCoreAsync(
        bool useVisualStudioClassifications,
        string? fallbackWorkspaceFolder,
        params string[] messages
    )
    {
        using MemoryStream input = new ();

        foreach (string message in messages)
        {
            await WriteMessageAsync(input, message);
        }

        input.Position = 0;
        using MemoryStream output = new ();
        LanguageServer server = new (
            input,
            output,
            useVisualStudioClassifications,
            fallbackWorkspaceFolder
        );
        int exitCode = await server.RunAsync(CancellationToken.None);
        Assert.That(exitCode, Is.Zero);
        output.Position = 0;
        return await ReadMessagesAsync(output);
    }

    private static async Task<IReadOnlyList<JsonElement>> ReadMessagesAsync(
        Stream output
    )
    {
        IList<JsonElement> results = new List<JsonElement>();

        while (true)
        {
            using JsonDocument? message = await LspMessageReader.ReadAsync(
                output,
                CancellationToken.None
            );

            if (message is null)
            {
                break;
            }

            results.Add(message.RootElement.Clone());
        }

        return [ .. results ];
    }

    private static string CreateOpenDocumentMessage(string uri, string text)
    {
        return JsonSerializer.Serialize(
            new
            {
                jsonrpc = "2.0",
                method = "textDocument/didOpen",
                @params = new
                {
                    textDocument = new
                    {
                        uri,
                        languageId = "mulang",
                        version = 1,
                        text,
                    },
                },
            }
        );
    }

    private static string CreateChangeDocumentMessage(string uri, int version, string text)
    {
        return JsonSerializer.Serialize(
            new
            {
                jsonrpc = "2.0",
                method = "textDocument/didChange",
                @params = new
                {
                    textDocument = new { uri, version },
                    contentChanges = new[] { new { text } },
                },
            }
        );
    }

    private static async Task WriteMessageAsync(Stream stream, string message)
    {
        byte[] payload = Encoding.UTF8.GetBytes(message);
        byte[] header = Encoding.ASCII.GetBytes(
            $"Content-Length: {payload.Length}\r\n\r\n"
        );
        await stream.WriteAsync(header);
        await stream.WriteAsync(payload);
    }
}
