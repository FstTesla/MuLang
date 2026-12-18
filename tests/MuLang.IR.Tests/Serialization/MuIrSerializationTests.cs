using MuLang.Core;
using MuLang.Core.Diagnostics;
using MuLang.Core.Environment;
using MuLang.Core.Text;
using MuLang.Core.Types;
using MuLang.IR.Serialization;
using System.Globalization;
using System.Text;

namespace MuLang.IR.Tests.Serialization;

public sealed class MuIrSerializationTests
{
    [Test]
    public void StoreGlobalRoundTripsWithReadSourceOccurrence()
    {
        IrInstruction.StoreGlobal instruction = new (
            new TextSpan(2, 3),
            "global.escaped\"😀",
            0
        );
        string text = MuIrWriter.WriteToString(CreateInstructionProgram(instruction));
        MuIrAnalysisResult result = MuIrReader.Analyze(text);
        int start = text.IndexOf("ins store-global ", StringComparison.Ordinal);
        int end = text.IndexOf('\n', start);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ReadResult.Success, Is.True);
            Assert.That(result.Document!.FormatVersion, Is.EqualTo(3));
            Assert.That(result.ReadResult.Program!.Blocks[0].Instructions.Single(), Is.EqualTo(instruction));
            Assert.That(MuIrWriter.WriteToString(result.ReadResult.Program), Is.EqualTo(text));
            Assert.That(
                result.Document.Occurrences.Where(
                        occurrence =>
                            occurrence.Kind == MuIrSymbolKind.Slot &&
                            occurrence.SelectionRange.Offset >= start &&
                            occurrence.SelectionRange.Offset < end
                    )
                    .Select(static occurrence => occurrence.Role),
                Is.EqualTo([ MuIrOccurrenceRole.Read ])
            );
        }
    }

    [TestCase("v1")]
    [TestCase("v2")]
    public void LegacyFormatsRejectStoreGlobalAndMutableParameters(string version)
    {
        string text = File.ReadAllText(
            Path.Combine(TestContext.CurrentContext.TestDirectory, "Serialization", "Fixtures", version, "minimal.muir")
        );
        string store = text.Replace(
            "constant 0 1 %0 t0 int 42",
            "store-global 0 1 \"global.value\" %0",
            StringComparison.Ordinal
        );
        string parameter = text.Replace(
            "slot %0 temporary",
            "slot %0 parameter",
            StringComparison.Ordinal
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                MuIrReader.Read(store).Diagnostics.Single().Code,
                Is.EqualTo(MuIrDiagnosticCodes.InvalidInstruction)
            );
            Assert.That(
                MuIrReader.Read(parameter).Diagnostics.Single().Code,
                Is.EqualTo(MuIrDiagnosticCodes.InvalidInstruction)
            );
        }
    }

    [TestCase("v1")]
    [TestCase("v2")]
    public void LegacyFormatsConvertUnaryIdentityToCopy(string version)
    {
        string text = File.ReadAllText(
                Path.Combine(TestContext.CurrentContext.TestDirectory, "Serialization", "Fixtures", version, "minimal.muir")
            )
            .Replace(
                "    term return 0 1 %0",
                "    ins unary 0 1 %0 identity %0\n    term return 0 1 %0",
                StringComparison.Ordinal
            )
            .Replace("instructions 1 {", "instructions 2 {", StringComparison.Ordinal);
        MuIrReadResult result = MuIrReader.Read(text);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Success, Is.True);
            Assert.That(
                result.Program!.Blocks[0].Instructions.Last(),
                Is.EqualTo(new IrInstruction.Copy(new TextSpan(0, 1), 0, 0))
            );
        }
    }

    [TestCase("v2", "ins get-item 0 1 %0 %0 \"value\"")]
    [TestCase("v2", "ins length 0 1 %0 %0")]
    [TestCase("v3", "ins get-property 0 1 %0 %0 \"value\" false false")]
    [TestCase("v3", "ins remove-element-property 0 1 %0 %0")]
    [TestCase("v3", "ins unary 0 1 %0 identity %0")]
    public void FormatsRejectInstructionsOfOtherVersions(string version, string instruction)
    {
        string text = File.ReadAllText(
                Path.Combine(TestContext.CurrentContext.TestDirectory, "Serialization", "Fixtures", version, "minimal.muir")
            )
            .Replace("ins constant 0 1 %0 t0 int 42", instruction, StringComparison.Ordinal);

        Assert.That(
            MuIrReader.Read(text).Diagnostics.Single().Code,
            Is.EqualTo(MuIrDiagnosticCodes.InvalidInstruction)
        );
    }

    [TestCase("v1", "get-element 22 1 %0 %5 %0 true true")]
    [TestCase("v2", "get-element 22 1 %0 %6 %4 false true")]
    [TestCase("v1", "set-element 23 1 %6 %4 %0 false")]
    [TestCase("v2", "set-element 23 1 %5 %0 %0 true")]
    public void RejectsLegacyObjectAccessFlagInconsistentWithTarget(string version, string instruction)
    {
        string text = File.ReadAllText(
                Path.Combine(TestContext.CurrentContext.TestDirectory, "Serialization", "Fixtures", version, "complete.muir")
            )
            .Replace("get-element 22 1 %0 %5 %0 false true", instruction, StringComparison.Ordinal);
        MuIrReadResult result = MuIrReader.Read(text);

        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo(MuIrDiagnosticCodes.InvalidInstruction));
    }

    [TestCase(28, 25)]
    [TestCase(29, 24)]
    public void LegacyExpansionRespectsSlotAndBlockLimits(int slots, int blocks)
    {
        string text = File.ReadAllText(
            Path.Combine(TestContext.CurrentContext.TestDirectory, "Serialization", "Fixtures", "v2", "optional-access.muir")
        );
        MuIrReaderOptions options = new (maximumSlotsPerFunction: slots, maximumBlocksPerFunction: blocks);
        MuIrReadResult result = MuIrReader.Read(text, options);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Program, Is.Null);
            Assert.That(result.Diagnostics.Single().Code, Is.EqualTo(MuIrDiagnosticCodes.LimitExceeded));
        }
    }

    [Test]
    public void LegacyExpansionPreservesOnlyOriginalDocumentOccurrences()
    {
        string text = File.ReadAllText(
            Path.Combine(TestContext.CurrentContext.TestDirectory, "Serialization", "Fixtures", "v2", "optional-access.muir")
        );
        MuIrAnalysisResult analysis = MuIrReader.Analyze(text);
        IrFunction function = analysis.ReadResult.Program!.UserFunctions.Single();
        MuIrDocument document = analysis.Document!;
        MuIrOccurrence[] occurrences =
        [
            .. document.Occurrences.Where(occurrence => occurrence.FunctionId == function.Id),
        ];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(document.FormatVersion, Is.EqualTo(2));
            Assert.That(function.Slots.Count, Is.GreaterThan(14));
            Assert.That(function.Blocks.Count, Is.GreaterThan(3));
            Assert.That(OriginalIds(MuIrSymbolKind.Slot), Is.EquivalentTo(Enumerable.Range(0, 14)));
            Assert.That(OriginalIds(MuIrSymbolKind.Block), Is.EquivalentTo(Enumerable.Range(0, 3)));
        }

        IEnumerable<int> OriginalIds(MuIrSymbolKind kind) => occurrences
            .Where(occurrence => occurrence.Kind == kind)
            .Select(static occurrence => int.Parse(occurrence.Id, CultureInfo.InvariantCulture))
            .Distinct();
    }

    [Test]
    public void LegacyOptionalAccessesBecomeValidExplicitControlFlow()
    {
        string text = File.ReadAllText(
            Path.Combine(TestContext.CurrentContext.TestDirectory, "Serialization", "Fixtures", "v2", "optional-access.muir")
        );
        MuIrReaderOptions options = new (maximumSlotsPerFunction: 29, maximumBlocksPerFunction: 25);
        MuIrReadResult result = MuIrReader.Read(text, options);
        IrFunction function = result.Program!.UserFunctions.Single();
        EnvironmentSchema environment = new EnvironmentBuilder().Build(LanguageVersion.Version1_2);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                IrValidator.Validate(result.Program, environment)
                    .Where(static diagnostic => diagnostic.Code != IrDiagnosticCodes.EnvironmentMismatch),
                Is.Empty
            );
            Assert.That(
                function.ExceptionRegions.Single().Protected.Blocks,
                Is.EquivalentTo(function.Blocks.Select(static block => block.Id).Except([ 1, 2 ]))
            );
            Assert.That(
                function.Blocks.SelectMany(static block => block.Instructions).OfType<IrInstruction.Copy>().Single(),
                Is.EqualTo(new IrInstruction.Copy(new TextSpan(8, 1), 12, 26))
            );
        }
    }

    [Test]
    public void MutableUserParameterRoundTripsInVersionThree()
    {
        IrProgram original = CreateMinimalProgram();
        IrFunction user = original.EntryFunction with
        {
            Id = "user.mutable",
            Slots = [ original.Slots[0] with { Kind = IrSlotKind.Parameter } ],
        };
        IrProgram program = original with { UserFunctions = [ user ] };
        string text = MuIrWriter.WriteToString(program);
        MuIrReadResult result = MuIrReader.Read(text);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Success, Is.True);
            Assert.That(result.Program!.UserFunctions.Single().Slots.Single().Mutability, Is.EqualTo(IrSlotMutability.Mutable));
            Assert.That(MuIrWriter.WriteToString(result.Program), Is.EqualTo(text));
        }
    }

    [TestCaseSource(nameof(FixtureFileNames))]
    public void SharedAnalysisPreservesReaderOutputAndDocumentRanges(string fileName)
    {
        string text = File.ReadAllText(
            Path.Combine(
                TestContext.CurrentContext.TestDirectory, "Serialization", "Fixtures", fileName
            )
        );
        MuIrAnalysisResult analysis = MuIrReader.Analyze(text);
        MuIrDocument document = analysis.Document!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(analysis.ReadResult.Success, Is.True);
            Assert.That(
                MuIrWriter.WriteToString(analysis.ReadResult.Program!),
                Is.EqualTo(
                    MuIrWriter.WriteToString(MuIrReader.Read(text).Program!)
                )
            );
            Assert.That(
                document.Types.Count,
                Is.EqualTo(
                    document.Occurrences.Count(
                        static occurrence => occurrence is { Kind: MuIrSymbolKind.Type, Role: MuIrOccurrenceRole.Declaration }
                    )
                )
            );
            Assert.That(document.Tokens.Last().Value, Is.EqualTo("end"));

            foreach ((_, _, _, MuIrOccurrenceRole role, MuIrRange selectionRange, MuIrRange range) in document.Occurrences)
            {
                string token = text.Substring(selectionRange.Offset, selectionRange.Length);
                Assert.That(token, Is.Not.Empty);
                Assert.That(document.Tokens.Any(candidate => candidate.Range == selectionRange), Is.True);

                if (role == MuIrOccurrenceRole.Declaration)
                {
                    Assert.That(range.Offset, Is.LessThanOrEqualTo(selectionRange.Offset));
                    Assert.That(range.Offset + range.Length, Is.GreaterThanOrEqualTo(selectionRange.Offset + selectionRange.Length));
                }
            }
        }
    }

    [Test]
    public void SharedAnalysisKeepsEscapedIdentifiersAndUnknownPayloadsSeparate()
    {
        string fixture = File.ReadAllText(
                Path.Combine(
                    TestContext.CurrentContext.TestDirectory, "Serialization", "Fixtures", "v2", "diagnostic-attributes.muir"
                )
            )
            .Replace("\"$entry\"", "\"main\\u{1F600}\\\"\"", StringComparison.Ordinal)
            .Replace("attributes 10 {", "attributes 11 {\n  attribute program future { \"%0\" t0 [bb0] }\n", StringComparison.Ordinal);
        string text = $"# %0 t0 bb0 😀\r\n{fixture.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal)}";
        MuIrAnalysisResult result = MuIrReader.Analyze(text);
        MuIrOccurrence function = result.Document!.Occurrences.Single(
            static occurrence => occurrence is { Kind: MuIrSymbolKind.Function, Role: MuIrOccurrenceRole.Declaration }
        );
        int payloadStart = text.IndexOf("\"%0\" t0", StringComparison.Ordinal);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ReadResult.Success, Is.True);
            Assert.That(function.Id, Is.EqualTo("main😀\""));
            Assert.That(text.Substring(function.SelectionRange.Offset, function.SelectionRange.Length), Is.EqualTo("\"main\\u{1F600}\\\"\""));
            Assert.That(
                result.Document.Occurrences.Any(
                    occurrence =>
                        occurrence.SelectionRange.Offset >= payloadStart &&
                        occurrence.SelectionRange.Offset < payloadStart + "\"%0\" t0 [bb0]".Length
                ),
                Is.False
            );
            Assert.That(result.Document.StructuralRanges, Is.Not.Empty);
        }
    }

    [TestCase("muir 3")]
    [TestCase("muir 2\nmode program")]
    public void SharedAnalysisDiscardsPartialSyntaxOnFailure(string text)
    {
        MuIrAnalysisResult result = MuIrReader.Analyze(text);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Document, Is.Null);
            Assert.That(result.ReadResult.Success, Is.False);
            Assert.That(
                result.ReadResult.Diagnostics.Select(static diagnostic => (diagnostic.Code, diagnostic.Offset, diagnostic.Length, diagnostic.Line, diagnostic.Column, diagnostic.Message)),
                Is.EqualTo(MuIrReader.Read(text).Diagnostics.Select(static diagnostic => (diagnostic.Code, diagnostic.Offset, diagnostic.Length, diagnostic.Line, diagnostic.Column, diagnostic.Message)))
            );
        }
    }

    [TestCase("v1/complete.muir", "copy", new[] { MuIrOccurrenceRole.Write, MuIrOccurrenceRole.Read })]
    [TestCase("v1/complete.muir", "set-property", new[] { MuIrOccurrenceRole.Read, MuIrOccurrenceRole.Read })]
    [TestCase("v1/complete.muir", "remove-property", new[] { MuIrOccurrenceRole.Read })]
    [TestCase("v1/complete.muir", "get-element", new[] { MuIrOccurrenceRole.Write, MuIrOccurrenceRole.Read, MuIrOccurrenceRole.Read })]
    [TestCase("v1/complete.muir", "set-element", new[] { MuIrOccurrenceRole.Read, MuIrOccurrenceRole.Read, MuIrOccurrenceRole.Read })]
    [TestCase("v1/complete.muir", "remove-element-property", new[] { MuIrOccurrenceRole.Read, MuIrOccurrenceRole.Read })]
    [TestCase("v1/complete.muir", "provider-call", new[] { MuIrOccurrenceRole.Write, MuIrOccurrenceRole.Read })]
    [TestCase("v1/complete.muir", "user-call", new[] { MuIrOccurrenceRole.Read })]
    [TestCase("v3/complete.muir", "has-item", new[] { MuIrOccurrenceRole.Write, MuIrOccurrenceRole.Read, MuIrOccurrenceRole.Read })]
    [TestCase("v3/complete.muir", "get-item", new[] { MuIrOccurrenceRole.Write, MuIrOccurrenceRole.Read })]
    [TestCase("v3/complete.muir", "set-item", new[] { MuIrOccurrenceRole.Read, MuIrOccurrenceRole.Read })]
    [TestCase("v3/complete.muir", "remove-item", new[] { MuIrOccurrenceRole.Read })]
    [TestCase("v3/optional-access.muir", "length", new[] { MuIrOccurrenceRole.Write, MuIrOccurrenceRole.Read })]
    public void SharedAnalysisDistinguishesInstructionSlotRoles(
        string fixture,
        string opcode,
        MuIrOccurrenceRole[] roles
    )
    {
        string source = File.ReadAllText(
            Path.Combine(
                TestContext.CurrentContext.TestDirectory, "Serialization", "Fixtures", fixture
            )
        );
        MuIrDocument document = MuIrReader.Analyze(source).Document!;
        int start = source.IndexOf($"ins {opcode} ", StringComparison.Ordinal);
        int end = source.IndexOf('\n', start);

        Assert.That(
            document.Occurrences.Where(
                    occurrence =>
                        occurrence.Kind == MuIrSymbolKind.Slot &&
                        occurrence.SelectionRange.Offset >= start &&
                        occurrence.SelectionRange.Offset < end
                )
                .Select(static occurrence => occurrence.Role),
            Is.EqualTo(roles)
        );
    }

    [Test]
    public void CompleteProgramRoundTripsCanonically()
    {
        IrProgram program = CreateCompleteProgram();

        string text = MuIrWriter.WriteToString(program);
        MuIrReadResult result = MuIrReader.Read(text);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Success, Is.True);
            Assert.That(result.Diagnostics, Is.Empty);
            Assert.That(result.Program, Is.Not.Null);
            Assert.That(MuIrWriter.WriteToString(result.Program!), Is.EqualTo(text));
            Assert.That(text, Does.StartWith("muir 3\n"));
            Assert.That(text, Does.Contain("optional readonly"));
            Assert.That(text, Does.EndWith("end\n"));
            Assert.That(text, Does.Not.Contain("\r"));
        }

        IReadOnlyCollection<IrInstruction> instructions =
            result.Program!.EntryFunction.Blocks[0].Instructions;

        Assert.That(
            instructions.Select(static instruction => instruction.GetType()),
            Is.EquivalentTo(
                CreateCompleteProgram().EntryFunction.Blocks[0].Instructions
                    .Select(static instruction => instruction.GetType())
            )
        );

        double negativeZero = (double)instructions
            .OfType<IrInstruction.Constant>()
            .Single(
                static value =>
                    value.Value is double number &&
                    BitConverter.DoubleToInt64Bits(number) == long.MinValue
            )
            .Value!;
        Assert.That(BitConverter.DoubleToInt64Bits(negativeZero), Is.EqualTo(long.MinValue));
    }

    private static IEnumerable<string> FixtureFileNames() =>
        Directory.EnumerateFiles(
                Path.Combine(TestContext.CurrentContext.TestDirectory, "Serialization", "Fixtures"),
                "*.muir",
                SearchOption.AllDirectories
            )
            .Select(
                static path => Path.GetRelativePath(
                    Path.Combine(TestContext.CurrentContext.TestDirectory, "Serialization", "Fixtures"),
                    path
                )
            )
            .Order(StringComparer.Ordinal);

    [TestCaseSource(nameof(FixtureFileNames))]
    public void CanonicalFixtureRemainsStable(string fileName)
    {
        string path = Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "Serialization",
            "Fixtures",
            fileName
        );
        string text = File.ReadAllText(path)
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        string expected = File.ReadAllText(
                Path.Combine(
                    TestContext.CurrentContext.TestDirectory,
                    "Serialization",
                    "Fixtures",
                    "v3",
                    Path.GetFileName(fileName)
                )
            )
            .Replace("\r\n", "\n", StringComparison.Ordinal);

        MuIrReadResult result = MuIrReader.Read(text);

        Assert.That(result.Success, Is.True);
        Assert.That(MuIrWriter.WriteToString(result.Program!), Is.EqualTo(expected));
    }

    [Test]
    public void ReaderAcceptsCommentsBlankLinesAndCrLf()
    {
        string canonical = MuIrWriter.WriteToString(CreateMinimalProgram());
        string decorated = $"# MuIR fixture\r\n\r\n{canonical.Replace("\n", "\r\n")}# end\r\n";

        MuIrReadResult result = MuIrReader.Read(decorated);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Success, Is.True);
            Assert.That(
                MuIrWriter.WriteToString(result.Program!),
                Is.EqualTo(canonical)
            );
        }
    }

    [Test]
    public void StreamWriterUsesUtf8WithoutBomAndHonorsLeaveOpen()
    {
        using MemoryStream stream = new ();

        MuIrWriter.Write(CreateMinimalProgram(), stream);

        byte[] bytes = stream.ToArray();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(stream.CanWrite, Is.True);
            Assert.That(bytes, Is.Not.Empty);
            Assert.That(bytes.Take(3), Is.Not.EqualTo(new byte[] { 0xEF, 0xBB, 0xBF }));
            Assert.That(Encoding.UTF8.GetString(bytes), Does.StartWith("muir 3\n"));
        }
    }

    [Test]
    public void WriterOptionOverloadsUseTheSpecifiedOptions()
    {
        MuIrWriterOptions options = new ()
        {
            WriteAttributes = false,
        };
        using StringWriter textWriter = new (CultureInfo.InvariantCulture);
        using MemoryStream stream = new ();

        MuIrWriter.Write(CreateMinimalProgram(), textWriter, options);
        MuIrWriter.Write(CreateMinimalProgram(), stream, options);

        string expected = MuIrWriter.WriteToString(
            CreateMinimalProgram(),
            options
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(textWriter.ToString(), Is.EqualTo(expected));
            Assert.That(
                Encoding.UTF8.GetString(stream.ToArray()),
                Is.EqualTo(expected)
            );
        }
    }

    [Test]
    public void StreamReaderReportsInvalidUtf8AndHonorsLeaveOpen()
    {
        using MemoryStream stream = new ([ 0xC3, 0x28 ]);

        MuIrReadResult result = MuIrReader.Read(stream);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Success, Is.False);
            Assert.That(result.Program, Is.Null);
            Assert.That(result.Diagnostics.Single().Code, Is.EqualTo(MuIrDiagnosticCodes.InvalidUtf8));
            Assert.That(stream.CanRead, Is.True);
        }
    }

    [TestCase("nope 1", MuIrDiagnosticCodes.InvalidMagic)]
    [TestCase("muir 4", MuIrDiagnosticCodes.UnsupportedVersion)]
    [TestCase(
        "muir 1 mode expression environment \"e\" profile \"p\" types 0 entry",
        MuIrDiagnosticCodes.UnexpectedToken
    )]
    [TestCase(
        "muir 1 mode expression environment \"e\" profile \"p\" types 0 " +
        "entry \"f\" t0 bb0 slots 0 blocks 0 { } users 0 end",
        MuIrDiagnosticCodes.UndefinedReference
    )]
    public void ReaderRejectsMalformedDocuments(string text, string expectedCode)
    {
        MuIrReadResult result = MuIrReader.Read(text);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Success, Is.False);
            Assert.That(result.Program, Is.Null);
            Assert.That(result.Diagnostics, Has.Count.EqualTo(1));
            Assert.That(result.Diagnostics[0].Code, Is.EqualTo(expectedCode));
            Assert.That(result.Diagnostics[0].Severity, Is.EqualTo(DiagnosticSeverity.Error));
            Assert.That(result.Diagnostics[0].Line, Is.GreaterThanOrEqualTo(1));
            Assert.That(result.Diagnostics[0].Column, Is.GreaterThanOrEqualTo(1));
        }
    }

    [Test]
    public void ReaderRejectsTrailingContent()
    {
        MuIrReadResult result = MuIrReader.Read(
            $"{MuIrWriter.WriteToString(CreateMinimalProgram())}extra"
        );

        Assert.That(
            result.Diagnostics.Single().Code,
            Is.EqualTo(MuIrDiagnosticCodes.TrailingContent)
        );
    }

    [Test]
    public void PrimitiveTypeRequiresMuIrVersionTwo()
    {
        string text = MuIrWriter.WriteToString(
            CreateMinimalProgram(TypeSymbols.Primitive, true)
        );
        MuIrReadResult current = MuIrReader.Read(text);
        MuIrReadResult legacy = MuIrReader.Read(
            text.Replace("muir 3\n", "muir 1\n", StringComparison.Ordinal)
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(text, Does.Contain("intrinsic primitive"));
            Assert.That(current.Success, Is.True);
            Assert.That(
                current.Program!.EntryFunction.ReturnType,
                Is.SameAs(TypeSymbols.Primitive)
            );
            Assert.That(legacy.Success, Is.False);
            Assert.That(
                legacy.Diagnostics.Single().Code,
                Is.EqualTo(MuIrDiagnosticCodes.InvalidType)
            );
        }
    }

    [Test]
    public void ReaderEnforcesDocumentAndCollectionLimits()
    {
        string text = MuIrWriter.WriteToString(CreateMinimalProgram());
        MuIrReadResult documentResult = MuIrReader.Read(
            text,
            new MuIrReaderOptions(maximumDocumentLength: text.Length - 1)
        );
        MuIrReadResult typeResult = MuIrReader.Read(
            text,
            new MuIrReaderOptions(maximumTypes: 1, maximumFunctions: 1)
        );

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                documentResult.Diagnostics.Single().Code,
                Is.EqualTo(MuIrDiagnosticCodes.LimitExceeded)
            );
            Assert.That(typeResult.Success, Is.True);
        }
    }

    [Test]
    public void ReaderEnforcesEveryStructuralLimit()
    {
        string text = MuIrWriter.WriteToString(CreateCompleteProgram());
        IReadOnlyList<MuIrReaderOptions> limits =
        [
            new (maximumStringLength: 2),
            new (maximumTokenLength: 3),
            new (maximumTypeNestingDepth: 1),
            new (maximumTypes: 1),
            new (maximumFunctions: 1),
            new (maximumSlotsPerFunction: 1),
            new (maximumBlocksPerFunction: 1),
            new (maximumInstructionsPerBlock: 1),
            new (maximumListElements: 1),
        ];

        Assert.That(
            limits.Select(options => MuIrReader.Read(text, options))
                .Select(static result => result.Diagnostics.Single().Code),
            Is.All.EqualTo(MuIrDiagnosticCodes.LimitExceeded)
        );
    }

    [TestCase("constant", "unknown-op", MuIrDiagnosticCodes.InvalidInstruction)]
    [TestCase("0 1 %0", "2147483647 1 %0", MuIrDiagnosticCodes.InvalidSpan)]
    [TestCase("int 42", "int 9223372036854775808", MuIrDiagnosticCodes.NumericOverflow)]
    [TestCase("\"env\"", "\"\\q\"", MuIrDiagnosticCodes.InvalidEscape)]
    public void ReaderReportsSpecificMalformedConstructs(
        string oldValue,
        string newValue,
        string expectedCode
    )
    {
        string text = MuIrWriter.WriteToString(CreateMinimalProgram())
            .Replace(oldValue, newValue, StringComparison.Ordinal);

        MuIrReadResult result = MuIrReader.Read(text);

        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo(expectedCode));
    }

    [Test]
    public void WriterRejectsNonPortableValuesAndErrorTypes()
    {
        IrProgram unsupportedValue = CreateMinimalProgram(
            TypeSymbols.Unknown,
            new object()
        );
        IrProgram errorType = CreateMinimalProgram(TypeSymbols.ErrorRecovery, null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                () => MuIrWriter.WriteToString(unsupportedValue),
                Throws.TypeOf<MuIrSerializationException>()
            );
            Assert.That(
                () => MuIrWriter.WriteToString(errorType),
                Throws.TypeOf<MuIrSerializationException>()
            );
        }
    }

    [Test]
    public void ReaderOptionsRequirePositiveLimits()
    {
        Assert.That(
            static () => new MuIrReaderOptions(maximumTypes: 0),
            Throws.TypeOf<ArgumentOutOfRangeException>()
        );
        Assert.That(
            static () => new MuIrReaderOptions
            {
                MaximumLifetimeRegionsPerFunction = 0,
            },
            Throws.TypeOf<ArgumentOutOfRangeException>()
        );
        Assert.That(
            static () => new MuIrReaderOptions
            {
                MaximumExceptionRegionsPerFunction = 0,
            },
            Throws.TypeOf<ArgumentOutOfRangeException>()
        );
    }

    [Test]
    public void EquivalentCompositeInstancesShareCanonicalTypeEntries()
    {
        ArrayTypeSymbol shared = TypeSymbols.Array(TypeSymbols.Int);
        IrProgram sharedProgram = CreateTypeOnlyProgram([ shared, shared ]);
        IrProgram distinctProgram = CreateTypeOnlyProgram(
            [
                TypeSymbols.Array(TypeSymbols.Int),
                TypeSymbols.Array(TypeSymbols.Int),
            ]
        );

        Assert.That(
            MuIrWriter.WriteToString(distinctProgram),
            Is.EqualTo(MuIrWriter.WriteToString(sharedProgram))
        );
    }

    [Test]
    public void PropertyOrderDoesNotAffectCanonicalOutput()
    {
        ObjectTypeSymbol first = ObjectTypeSymbol.CreateAnonymous(
            false,
            [
                new ObjectPropertySymbol("zeta", TypeSymbols.String),
                new ObjectPropertySymbol("alpha", TypeSymbols.Int),
            ]
        );
        ObjectTypeSymbol second = ObjectTypeSymbol.CreateAnonymous(
            false,
            [
                new ObjectPropertySymbol("alpha", TypeSymbols.Int),
                new ObjectPropertySymbol("zeta", TypeSymbols.String),
            ]
        );

        Assert.That(
            MuIrWriter.WriteToString(CreateTypeOnlyProgram([ first ])),
            Is.EqualTo(MuIrWriter.WriteToString(CreateTypeOnlyProgram([ second ])))
        );
    }

    [Test]
    public void ProviderObjectIdentityDoesNotAffectCanonicalOutput()
    {
        ObjectTypeSymbol first = new (
            "provider.first",
            "First",
            false,
            [ new ObjectPropertySymbol("value", TypeSymbols.Int) ]
        );
        ObjectTypeSymbol second = new (
            "provider.second",
            "Second",
            false,
            [ new ObjectPropertySymbol("value", TypeSymbols.Int) ]
        );

        Assert.That(
            MuIrWriter.WriteToString(CreateTypeOnlyProgram([ first ])),
            Is.EqualTo(MuIrWriter.WriteToString(CreateTypeOnlyProgram([ second ])))
        );
    }

    [Test]
    public void SelfRecursiveObjectRoundTripsWithForwardReference()
    {
        ObjectTypeGraphBuilder builder = new ();
        ObjectTypeGraphReference node = builder.DeclareAnonymous("node", false);
        builder.AddProperty(node, "next", builder.Nullable(node));
        ObjectTypeSymbol type = (ObjectTypeSymbol)builder.Build()[node];
        string text = MuIrWriter.WriteToString(CreateTypeOnlyProgram([ type ]));

        MuIrReadResult result = MuIrReader.Read(text);
        ObjectTypeSymbol reconstructed = (ObjectTypeSymbol)result.Program!.Slots[0].Type;
        NullableTypeSymbol next =
            (NullableTypeSymbol)reconstructed.Properties.Single().Type;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Success, Is.True);
            Assert.That(reconstructed.Id, Is.Null);
            Assert.That(next.UnderlyingType, Is.SameAs(reconstructed));
            Assert.That(MuIrWriter.WriteToString(result.Program), Is.EqualTo(text));
        }
    }

    [Test]
    public void MutuallyRecursiveObjectsRoundTripCanonically()
    {
        ObjectTypeGraphBuilder builder = new ();
        ObjectTypeGraphReference first = builder.DeclareNamed(
            "first",
            "type.first",
            "First",
            false
        );
        ObjectTypeGraphReference second = builder.DeclareNamed(
            "second",
            "type.second",
            "Second",
            false
        );
        builder.AddProperty(first, "second", second);
        builder.AddProperty(second, "first", first);
        IReadOnlyDictionary<ObjectTypeGraphReference, TypeSymbol> graph =
            builder.Build();
        string text = MuIrWriter.WriteToString(
            CreateTypeOnlyProgram([ graph[first], graph[second] ])
        );

        MuIrReadResult result = MuIrReader.Read(text);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Success, Is.True);
            Assert.That(MuIrWriter.WriteToString(result.Program!), Is.EqualTo(text));
            Assert.That(
                TypeRelations.AreEquivalent(
                    graph[first],
                    result.Program!.Slots[0].Type
                ),
                Is.True
            );
        }
    }

    [Test]
    public void BisimilarRecursiveCycleExpansionsSerializeIdentically()
    {
        ObjectTypeSymbol selfRecursive = CreateRecursiveCycle(1);
        ObjectTypeSymbol twoNodeCycle = CreateRecursiveCycle(2);

        Assert.That(
            MuIrWriter.WriteToString(CreateTypeOnlyProgram([ twoNodeCycle ])),
            Is.EqualTo(
                MuIrWriter.WriteToString(CreateTypeOnlyProgram([ selfRecursive ]))
            )
        );
    }

    [Test]
    public void ReadOnlyLocalMutabilityRoundTrips()
    {
        IrProgram original = CreateMinimalProgram();
        IrSlot source = original.EntryFunction.Slots[0];
        IrSlot readOnly = new (
            source.Id,
            IrSlotKind.Local,
            source.Type,
            IrSlotMutability.ReadOnly,
            source.LifetimeRegion
        );
        IrProgram program = original with
        {
            EntryFunction = original.EntryFunction with
            {
                Slots = [ readOnly ],
            },
        };

        MuIrReadResult result = MuIrReader.Read(MuIrWriter.WriteToString(program));

        Assert.That(
            result.Program!.Slots.Single().Mutability,
            Is.EqualTo(IrSlotMutability.ReadOnly)
        );
    }

    [Test]
    public void NestedLifetimeRegionsRoundTripCanonically()
    {
        IrFunction entry = new (
            "$entry",
            TypeSymbols.Void,
            0,
            [
                new IrSlot(
                    0,
                    IrSlotKind.Local,
                    TypeSymbols.Int,
                    IrSlotMutability.ReadOnly,
                    1
                ),
            ],
            [
                new IrBasicBlock(
                    0,
                    [ ],
                    new IrTerminator.Jump(default, 1),
                    0
                ),
                new IrBasicBlock(
                    1,
                    [
                        new IrInstruction.Constant(
                            default,
                            0,
                            TypeSymbols.Int,
                            1L
                        ),
                    ],
                    new IrTerminator.Jump(default, 2),
                    1
                ),
                new IrBasicBlock(
                    2,
                    [ ],
                    new IrTerminator.Return(default, null),
                    0
                ),
            ],
            [
                new IrLifetimeRegion(0, null, 0),
                new IrLifetimeRegion(1, 0, 1),
            ],
            [ ]
        );
        IrProgram program = new (
            new EnvironmentFingerprint("env"),
            CompilationMode.Program,
            new LanguageProfileFingerprint("profile"),
            entry,
            [ ]
        );

        string text = MuIrWriter.WriteToString(program);
        MuIrReadResult result = MuIrReader.Read(text);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Success, Is.True);
            Assert.That(result.Program!.EntryFunction.LifetimeRegions, Has.Count.EqualTo(2));
            Assert.That(result.Program.EntryFunction.Slots[0].LifetimeRegion, Is.EqualTo(1));
            Assert.That(MuIrWriter.WriteToString(result.Program), Is.EqualTo(text));
        }
    }

    [Test]
    public void ReaderRejectsEarlierPrereleaseVersionTwoGrammar()
    {
        const string text =
            "muir 2 mode expression environment \"env\" profile \"profile\" " +
            "types 1 type t0 intrinsic void " +
            "entry \"$entry\" t0 bb0 slots 0 blocks 1 { " +
            "block bb0 instructions 0 { term return 0 0 none } } users 0 end";

        MuIrReadResult result = MuIrReader.Read(text);

        Assert.That(result.Success, Is.False);
    }

    [Test]
    public void ExceptionRegionsAndTerminatorsRoundTripCanonically()
    {
        IrFunction entry = new (
            "$entry",
            TypeSymbols.Void,
            0,
            [
                new IrSlot(
                    0,
                    IrSlotKind.Local,
                    TypeSymbols.ErrorValue,
                    IrSlotMutability.ReadOnly,
                    1
                ),
            ],
            [
                new IrBasicBlock(
                    0,
                    [ ],
                    new IrTerminator.Jump(default, 2),
                    0
                ),
                new IrBasicBlock(
                    1,
                    [ ],
                    new IrTerminator.Throw(default, 0),
                    1
                ),
                new IrBasicBlock(
                    2,
                    [ ],
                    new IrTerminator.Resume(default),
                    0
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
                    new IrExceptionHandler(1, [ 1 ], 0),
                    new IrExceptionCleanup(2, [ 2 ])
                ),
            ]
        );
        IrProgram program = new (
            new EnvironmentFingerprint("env"),
            CompilationMode.Program,
            new LanguageProfileFingerprint("profile"),
            entry,
            [ ]
        );

        string text = MuIrWriter.WriteToString(program);
        MuIrReadResult result = MuIrReader.Read(text);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Success, Is.True);
            Assert.That(result.Program!.EntryFunction.ExceptionRegions, Has.Count.EqualTo(1));
            Assert.That(
                result.Program.EntryFunction.Blocks[1].Terminator,
                Is.TypeOf<IrTerminator.Throw>()
            );
            Assert.That(
                result.Program.EntryFunction.Blocks[2].Terminator,
                Is.TypeOf<IrTerminator.Resume>()
            );
            Assert.That(MuIrWriter.WriteToString(result.Program), Is.EqualTo(text));
        }
    }

    [TestCase(IrUnaryOperator.Negate, "negate")]
    [TestCase(IrUnaryOperator.LogicalNot, "logical-not")]
    [TestCase(IrUnaryOperator.BitwiseNot, "bitwise-not")]
    public void UnaryOperatorTokensRoundTrip(
        IrUnaryOperator value,
        string token
    )
    {
        IrInstruction.Unary instruction = new (
            default,
            0,
            value,
            0
        );

        AssertInstructionToken(instruction, token);
    }

    [TestCase(IrBinaryOperator.Add, "add")]
    [TestCase(IrBinaryOperator.Subtract, "subtract")]
    [TestCase(IrBinaryOperator.Multiply, "multiply")]
    [TestCase(IrBinaryOperator.Divide, "divide")]
    [TestCase(IrBinaryOperator.Remainder, "remainder")]
    [TestCase(IrBinaryOperator.LeftShift, "left-shift")]
    [TestCase(IrBinaryOperator.RightShift, "right-shift")]
    [TestCase(IrBinaryOperator.LessThan, "less-than")]
    [TestCase(IrBinaryOperator.LessThanOrEqual, "less-than-or-equal")]
    [TestCase(IrBinaryOperator.GreaterThan, "greater-than")]
    [TestCase(IrBinaryOperator.GreaterThanOrEqual, "greater-than-or-equal")]
    [TestCase(IrBinaryOperator.StructuralEqual, "structural-equal")]
    [TestCase(IrBinaryOperator.StructuralNotEqual, "structural-not-equal")]
    [TestCase(IrBinaryOperator.IdentityEqual, "identity-equal")]
    [TestCase(IrBinaryOperator.IdentityNotEqual, "identity-not-equal")]
    [TestCase(IrBinaryOperator.BitwiseAnd, "bitwise-and")]
    [TestCase(IrBinaryOperator.BitwiseXor, "bitwise-xor")]
    [TestCase(IrBinaryOperator.BitwiseOr, "bitwise-or")]
    public void BinaryOperatorTokensRoundTrip(
        IrBinaryOperator value,
        string token
    )
    {
        IrInstruction.Binary instruction = new (
            default,
            0,
            value,
            0,
            0
        );

        AssertInstructionToken(instruction, token);
    }

    [TestCase(IrConversionKind.ValueConversion, "value")]
    [TestCase(IrConversionKind.CheckedCast, "checked")]
    public void ConversionKindTokensRoundTrip(
        IrConversionKind value,
        string token
    )
    {
        IrInstruction.Convert instruction = new (
            default,
            0,
            0,
            TypeSymbols.Int,
            value
        );

        AssertInstructionToken(instruction, token);
    }

    private static void AssertInstructionToken(
        IrInstruction instruction,
        string token
    )
    {
        IrProgram program = CreateInstructionProgram(instruction);
        string text = MuIrWriter.WriteToString(program);
        MuIrReadResult result = MuIrReader.Read(text);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(text, Does.Contain($" {token}"));
            Assert.That(result.Success, Is.True);
            Assert.That(MuIrWriter.WriteToString(result.Program!), Is.EqualTo(text));
        }
    }

    private static IrProgram CreateCompleteProgram()
    {
        NullableTypeSymbol nullableInt = TypeSymbols.Nullable(TypeSymbols.Int);
        ArrayTypeSymbol mutableArray = TypeSymbols.Array(TypeSymbols.Int);
        ArrayTypeSymbol readOnlyArray = TypeSymbols.ReadOnlyArray(TypeSymbols.Number);
        ObjectTypeSymbol namedObject = new (
            "provider.sample",
            "Sample",
            true,
            [
                new ObjectPropertySymbol("value", TypeSymbols.Int),
                new ObjectPropertySymbol(
                    "label",
                    TypeSymbols.String,
                    true,
                    true
                ),
            ]
        );
        ObjectTypeSymbol anonymousObject = ObjectTypeSymbol.CreateAnonymous(
            false,
            [ new ObjectPropertySymbol("items", readOnlyArray) ]
        );
        IReadOnlyList<IrSlot> slots =
        [
            CreateRootSlot(0, IrSlotKind.Local, TypeSymbols.Int),
            CreateRootSlot(1, IrSlotKind.Local, TypeSymbols.Bool),
            CreateRootSlot(2, IrSlotKind.Temporary, nullableInt),
            CreateRootSlot(3, IrSlotKind.Temporary, TypeSymbols.Float),
            CreateRootSlot(4, IrSlotKind.Temporary, TypeSymbols.String),
            CreateRootSlot(5, IrSlotKind.Temporary, mutableArray),
            CreateRootSlot(6, IrSlotKind.Temporary, namedObject),
            CreateRootSlot(7, IrSlotKind.Temporary, anonymousObject),
            CreateRootSlot(8, IrSlotKind.Temporary, TypeSymbols.Unknown),
            CreateRootSlot(9, IrSlotKind.Temporary, TypeSymbols.Number),
            CreateRootSlot(10, IrSlotKind.Temporary, TypeSymbols.Object),
        ];
        IReadOnlyCollection<IrInstruction> instructions =
        [
            new IrInstruction.Constant(new TextSpan(0, 1), 1, TypeSymbols.Bool, true),
            new IrInstruction.Constant(new TextSpan(1, 1), 0, TypeSymbols.Int, 42L),
            new IrInstruction.Constant(new TextSpan(2, 1), 2, nullableInt, null),
            new IrInstruction.Constant(new TextSpan(3, 1), 3, TypeSymbols.Float, -0.0),
            new IrInstruction.Constant(new TextSpan(4, 1), 3, TypeSymbols.Float, double.NaN),
            new IrInstruction.Constant(new TextSpan(5, 1), 3, TypeSymbols.Float, double.PositiveInfinity),
            new IrInstruction.Constant(new TextSpan(6, 1), 3, TypeSymbols.Float, double.NegativeInfinity),
            new IrInstruction.Constant(new TextSpan(7, 1), 3, TypeSymbols.Float, 1.2345678901234567),
            new IrInstruction.Constant(new TextSpan(8, 1), 4, TypeSymbols.String, "a\n\"b\"\u0001"),
            new IrInstruction.Copy(new TextSpan(8, 1), 9, 0),
            new IrInstruction.LoadGlobal(new TextSpan(9, 1), 0, "global.value"),
            new IrInstruction.StoreGlobal(new TextSpan(9, 1), "global.value", 0),
            new IrInstruction.Unary(new TextSpan(10, 1), 9, IrUnaryOperator.Negate, 0),
            new IrInstruction.Binary(new TextSpan(11, 1), 9, IrBinaryOperator.Add, 0, 0),
            new IrInstruction.Convert(new TextSpan(12, 1), 9, 0, TypeSymbols.Number, IrConversionKind.ValueConversion),
            new IrInstruction.Truthiness(new TextSpan(13, 1), 1, 8),
            new IrInstruction.TypeTest(new TextSpan(14, 1), 1, 8, namedObject),
            new IrInstruction.IsNull(new TextSpan(15, 1), 1, 2),
            new IrInstruction.HasItem(new TextSpan(16, 1), 1, 6, new IrItemKey.Computed(4)),
            new IrInstruction.HasItem(new TextSpan(16, 1), 1, 6, new IrItemKey.Named("label")),
            new IrInstruction.Length(new TextSpan(16, 1), 0, 4),
            new IrInstruction.CreateArray(new TextSpan(17, 1), 5, mutableArray, [ 0 ]),
            new IrInstruction.CreateObject(
                new TextSpan(18, 1),
                6,
                namedObject,
                [ new IrInstruction.ObjectPropertyValue("value", 0) ]
            ),
            new IrInstruction.GetItem(new TextSpan(19, 1), 0, 6, new IrItemKey.Named("value")),
            new IrInstruction.SetItem(new TextSpan(20, 1), 6, new IrItemKey.Named("value"), 0),
            new IrInstruction.RemoveItem(new TextSpan(21, 1), 6, new IrItemKey.Named("value")),
            new IrInstruction.GetItem(new TextSpan(22, 1), 0, 5, new IrItemKey.Computed(0)),
            new IrInstruction.SetItem(new TextSpan(23, 1), 5, new IrItemKey.Computed(0), 0),
            new IrInstruction.RemoveItem(new TextSpan(24, 1), 6, new IrItemKey.Computed(4)),
            new IrInstruction.ProviderCall(new TextSpan(25, 1), 0, "provider.call", TypeSymbols.Int, [ 0 ]),
            new IrInstruction.UserCall(new TextSpan(26, 1), null, "user.call", TypeSymbols.Void, [ 0 ]),
        ];
        IrFunction entry = CreateRootFunction(
            "$entry",
            TypeSymbols.Int,
            0,
            slots,
            [
                CreateRootBlock(
                    0,
                    instructions,
                    new IrTerminator.Branch(new TextSpan(27, 1), 1, 1, 2)
                ),
                CreateRootBlock(
                    1,
                    [ ],
                    new IrTerminator.Jump(new TextSpan(28, 1), 2)
                ),
                CreateRootBlock(
                    2,
                    [ ],
                    new IrTerminator.Return(new TextSpan(29, 1), 0)
                ),
            ]
        );
        IrFunction user = CreateRootFunction(
            "user.call",
            TypeSymbols.Void,
            0,
            [
                CreateRootSlot(
                    0,
                    IrSlotKind.Parameter,
                    TypeSymbols.Int
                ),
            ],
            [
                CreateRootBlock(
                    0,
                    [ ],
                    new IrTerminator.Return(new TextSpan(30, 0), null)
                ),
            ]
        );

        return new IrProgram(
            new EnvironmentFingerprint("env"),
            CompilationMode.Program,
            new LanguageProfileFingerprint("profile"),
            entry,
            [ user ]
        );
    }

    private static IrProgram CreateMinimalProgram()
    {
        return CreateMinimalProgram(TypeSymbols.Int, 42L);
    }

    private static IrProgram CreateMinimalProgram(
        TypeSymbol type,
        object? value
    )
    {
        IrFunction entry = CreateRootFunction(
            "$entry",
            type,
            0,
            [ CreateRootSlot(0, IrSlotKind.Temporary, type) ],
            [
                CreateRootBlock(
                    0,
                    [
                        new IrInstruction.Constant(
                            new TextSpan(0, 1),
                            0,
                            type,
                            value
                        ),
                    ],
                    new IrTerminator.Return(new TextSpan(0, 1), 0)
                ),
            ]
        );

        return new IrProgram(
            new EnvironmentFingerprint("env"),
            CompilationMode.Expression,
            new LanguageProfileFingerprint("profile"),
            entry,
            [ ]
        );
    }

    private static IrProgram CreateInstructionProgram(IrInstruction instruction)
    {
        IrFunction entry = CreateRootFunction(
            "$entry",
            TypeSymbols.Int,
            0,
            [ CreateRootSlot(0, IrSlotKind.Temporary, TypeSymbols.Int) ],
            [
                CreateRootBlock(
                    0,
                    [ instruction ],
                    new IrTerminator.Return(default, 0)
                ),
            ]
        );

        return new IrProgram(
            new EnvironmentFingerprint("env"),
            CompilationMode.Expression,
            new LanguageProfileFingerprint("profile"),
            entry,
            [ ]
        );
    }

    private static IrProgram CreateTypeOnlyProgram(
        IReadOnlyList<TypeSymbol> slotTypes
    )
    {
        IrFunction entry = CreateRootFunction(
            "$entry",
            TypeSymbols.Void,
            0,
            [
                .. slotTypes.Select(
                    static (type, id) => CreateRootSlot(
                        id,
                        IrSlotKind.Temporary,
                        type
                    )
                ),
            ],
            [
                CreateRootBlock(
                    0,
                    [ ],
                    new IrTerminator.Return(default, null)
                ),
            ]
        );

        return new IrProgram(
            new EnvironmentFingerprint("env"),
            CompilationMode.Program,
            new LanguageProfileFingerprint("profile"),
            entry,
            [ ]
        );
    }

    private static ObjectTypeSymbol CreateRecursiveCycle(int length)
    {
        ObjectTypeGraphBuilder builder = new ();
        IReadOnlyList<ObjectTypeGraphReference> nodes =
        [
            .. Enumerable.Range(0, length)
                .Select(index => builder.DeclareAnonymous($"node{index}", false)),
        ];

        for (int index = 0; index < nodes.Count; index++)
        {
            builder.AddProperty(
                nodes[index],
                "next",
                nodes[(index + 1) % nodes.Count]
            );
        }

        return (ObjectTypeSymbol)builder.Build()[nodes[0]];
    }

    private static IrSlot CreateRootSlot(
        int id,
        IrSlotKind kind,
        TypeSymbol type
    ) =>
        new (
            id,
            kind,
            type,
            kind == IrSlotKind.Parameter
                ? IrSlotMutability.ReadOnly
                : IrSlotMutability.Mutable,
            0
        );

    private static IrBasicBlock CreateRootBlock(
        int id,
        IReadOnlyCollection<IrInstruction> instructions,
        IrTerminator terminator
    ) =>
        new (id, instructions, terminator, 0);

    private static IrFunction CreateRootFunction(
        string id,
        TypeSymbol returnType,
        int entryBlock,
        IReadOnlyList<IrSlot> slots,
        IReadOnlyList<IrBasicBlock> blocks
    ) =>
        new (
            id,
            returnType,
            entryBlock,
            slots,
            blocks,
            [ new IrLifetimeRegion(0, null, entryBlock) ],
            [ ]
        );
}
