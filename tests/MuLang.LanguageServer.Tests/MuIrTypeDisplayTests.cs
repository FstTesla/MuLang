using MuLang.Compiler;
using MuLang.Core;
using MuLang.Core.Environment;
using MuLang.Core.Text;
using MuLang.IR.Serialization;

namespace MuLang.LanguageServer.Tests;

public sealed class MuIrTypeDisplayTests
{
    [Test]
    public void DistinguishesReadOnlyLocalSlotsFromDefaultReadOnlyCatchSlots()
    {
        CompilationResult compilation = MuLangCompiler.Compile(
            """
            var value$ = 1;
            try {
                throw { code = "failure", message = "Failure." };
            } catch (failure) {
                var copy = value;
            }
            """,
            new EnvironmentBuilder().Build(),
            CompilationMode.Program
        );
        Assert.That(compilation.IsSuccessful, Is.True);
        string source = MuIrWriter.WriteToString(compilation.Program!);
        MuIrEditorDocument document = new (source, SourceText.From(source));
        IEnumerable<string> signatures = document.Occurrences
            .SelectMany(static occurrence => occurrence.HoverItems)
            .Select(static item => item.Content);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(signatures, Does.Contain("value$: int"));
            Assert.That(signatures, Does.Contain("failure: error"));
            Assert.That(signatures, Does.Not.Contain("failure$: error"));
        }
    }

    [TestCase("type t0 intrinsic int", 0, "", "int", "int")]
    [TestCase("type t0 intrinsic int\ntype t1 nullable t0", 1, "", "int?", "int?")]
    [TestCase("type t0 intrinsic int\ntype t1 array readonly t0", 1, "", "int[]$", "int[]$")]
    [TestCase("type t0 object closed 0 []", 0, "", "{}", "{}")]
    [TestCase("type t0 intrinsic int\ntype t1 object open 1 [\"value\" t0 optional readonly]", 1, "", "@{ value$?: int }", "@{ value$?: int }")]
    [TestCase("type t0 intrinsic int\ntype t1 object closed 1 [\"value\" t0 required mutable]\ntype t2 object closed 1 [\"child\" t1 required mutable]", 2, "", "{ child: { value: int } }", "{ child: { value: int } }")]
    [TestCase("type t0 object closed 0 []", 0, "attribute type t0 source-type-names { 2 [\"First\", \"Second\"] }", "First·Second = {}", "First·Second")]
    [TestCase("type t0 object closed 1 [\"next\" t0 optional readonly]", 0, "attribute type t0 source-type-names { 2 [\"First\", \"Second\"] }", "First·Second = { next$?: First·Second }", "First·Second")]
    [TestCase("type t0 object closed 0 []\ntype t1 array readonly t0\ntype t2 nullable t1", 2, "attribute type t0 source-type-names { 2 [\"First\", \"Second\"] }", "First·Second[]$?", "First·Second[]$?")]
    [TestCase("type t0 object closed 1 [\"next\" t0 optional readonly]", 0, "", "t0 = { next$?: «t0» }", "«t0»")]
    [TestCase("type t0 object closed 1 [\"next\" t0 optional readonly]", 0, "attribute type t0 source-type-names { 1 [\"Node\"] }", "Node = { next$?: Node }", "Node")]
    [TestCase("type t0 object closed 1 [\"next\" t1 required mutable]\ntype t1 nullable t0", 0, "", "t0 = { next: «t0»? }", "«t0»")]
    [TestCase("type t0 object closed 1 [\"children\" t1 required mutable]\ntype t1 array readonly t0", 0, "", "t0 = { children: «t0»[]$ }", "«t0»")]
    [TestCase("type t0 object closed 1 [\"next\" t0 optional mutable]\ntype t1 array mutable t0\ntype t2 nullable t1", 2, "", "«t0»[]?", "«t0»[]?")]
    [TestCase("type t0 object closed 1 [\"next\" t0 optional mutable]\ntype t1 object closed 1 [\"head\" t0 required mutable]", 1, "", "{ head: «t0» }", "{ head: «t0» }")]
    [TestCase("type t0 object closed 1 [\"other\" t1 required mutable]\ntype t1 object closed 1 [\"other\" t0 required mutable]", 0, "", "t0 = { other: «t1» }", "«t0»")]
    [TestCase("type t0 object closed 1 [\"other\" t1 required mutable]\ntype t1 object closed 1 [\"other\" t0 required mutable]", 1, "", "t1 = { other: «t0» }", "«t1»")]
    [TestCase("type t0 object closed 1 [\"other\" t1 required mutable]\ntype t1 object closed 1 [\"other\" t0 required mutable]", 0, "attribute type t1 source-type-names { 1 [\"Named\"] }", "t0 = { other: Named }", "«t0»")]
    [TestCase("type t0 object closed 0 []\ntype t1 array readonly t0", 1, "attribute type t0 source-type-names { 1 [\"Named\"] }", "Named[]$", "Named[]$")]
    [TestCase("type t0 object closed 0 []\ntype t1 object closed 1 [\"child\" t0 required mutable]", 1, "attribute type t0 source-type-names { 1 [\"Named\"] }", "{ child: Named }", "{ child: Named }")]
    [TestCase("type t0 object closed 2 [\"left\" t1 required mutable, \"right\" t2 required mutable]\ntype t1 object closed 1 [\"root\" t0 required mutable]\ntype t2 object closed 1 [\"other\" t1 required mutable]", 2, "", "t2 = { other: «t1» }", "«t2»")]
    public void DistinguishesTypeDeclarationsAndUses(
        string definitions,
        int typeId,
        string attributes,
        string declaration,
        string usage
    )
    {
        string source = $$"""
                          muir 2
                          mode program
                          environment "env"
                          profile "profile"
                          types {{definitions.Split('\n').Length}}
                          {{definitions}}

                          entry "$entry" t{{typeId}} bb0 slots 1 blocks 1 lifetime-regions 1 exception-regions 0 {
                            lifetime-region lr0 parent none entry bb0
                            slot %0 local t{{typeId}} mutable region lr0
                            block bb0 region lr0 instructions 0 {
                              term return 0 0 %0
                            }
                          }
                          users 1
                          user "read" t{{typeId}} bb0 slots 1 blocks 1 lifetime-regions 1 exception-regions 0 {
                            lifetime-region lr0 parent none entry bb0
                            slot %0 parameter t{{typeId}} readonly region lr0
                            block bb0 region lr0 instructions 0 {
                              term return 0 0 %0
                            }
                          }
                          attributes {{(attributes.Length == 0 ? 0 : 1)}} {
                            {{attributes}}
                          }
                          end
                          """;
        MuIrEditorDocument projection = new (source, SourceText.From(source));

        Assert.That(projection.Analysis.ReadResult.Success, Is.True);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Hover($"type t{typeId} ", "type ").Content, Is.EqualTo(declaration));
            Assert.That(Hover($"entry \"$entry\" t{typeId}", "entry \"$entry\" ").Content, Is.EqualTo(usage));
            Assert.That(Hover("slot %0 local", "slot ").Content, Is.EqualTo($"%0: {usage}"));
            Assert.That(Hover("slot %0 parameter", "slot ").Content, Is.EqualTo($"%0: {usage}"));
            Assert.That(Hover("user \"read\"", "user ").Content, Is.EqualTo($"\"read\"(%0: {usage}): {usage}"));
            Assert.That(
                Hover($"type t{typeId} ", "type ")
                    .Parts
                    .Where(static part => part.Text.StartsWith('«') || part.Text.EndsWith('»'))
                    .Select(static part => part.Kind),
                Has.All.EqualTo(SemanticHoverPartKind.Type)
            );
        }

        EditorHoverItem Hover(string token, string prefix)
        {
            int position = source.IndexOf(token, StringComparison.Ordinal) + prefix.Length;
            return projection.Occurrences.Single(
                    occurrence => occurrence.Span.Start == position
                )
                .HoverItems
                .Single();
        }
    }

    [Test]
    public void ExpandsSharedAcyclicObjectsOnEachPath()
    {
        const string source = """
                              muir 2
                              mode program
                              environment "env"
                              profile "profile"
                              types 3
                              type t0 intrinsic int
                              type t1 object closed 1 ["value" t0 required mutable]
                              type t2 object closed 2 ["left" t1 required mutable, "right" t1 required mutable]
                              entry "$entry" t2 bb0 slots 0 blocks 1 lifetime-regions 1 exception-regions 0 {
                                lifetime-region lr0 parent none entry bb0
                                block bb0 region lr0 instructions 0 {
                                  term return 0 0 none
                                }
                              }
                              users 0
                              attributes 0 {
                              }
                              end
                              """;
        MuIrEditorDocument projection = new (source, SourceText.From(source));
        int position = source.IndexOf("type t2", StringComparison.Ordinal) + "type ".Length;

        Assert.That(projection.Analysis.ReadResult.Success, Is.True);
        Assert.That(
            projection.Occurrences.Single(occurrence => occurrence.Span.Start == position).HoverItems.Single().Content,
            Is.EqualTo("{\n  left: { value: int },\n  right: { value: int }\n}")
        );
    }
}
