using ReScribe.Core.Models;

namespace ReScribe.Core.Test.Roslyn;

public sealed class InheritDocPartialAndXmlDocTests
{
    [Fact]
    public void InheritDoc_ValidOverride_OrdinalParamRemap_LocalOverride_AndExternalMetadata()
    {
        const string code = """
            using System;

            namespace Demo;

            /// <summary>Base calculator.</summary>
            public abstract class BaseCalc
            {
                /// <summary>Computes a scaled value.</summary>
                /// <typeparam name="TSource">Input numeric type.</typeparam>
                /// <param name="input">Original input.</param>
                /// <returns>Scaled result.</returns>
                public abstract int Compute<TSource>(TSource input);
            }

            /// <summary>Derived calculator.</summary>
            public sealed class DerivedCalc : BaseCalc, IDisposable
            {
                /// <inheritdoc />
                public override int Compute<TVal>(TVal renamedValue) => 42;

                /// <inheritdoc />
                public void Dispose() { }
            }
            """;

        var members = RoslynTestHelper.CollectFromSource(code);
        var compute = members.Single(m => m.DocId.Contains("DerivedCalc.Compute", StringComparison.Ordinal));
        var dispose = members.Single(m => m.DocId.Contains("DerivedCalc.Dispose", StringComparison.Ordinal));

        // Renamed param & typeparam remapped by ordinal -> zero RS2001!
        Assert.Empty(compute.StructuralFindings);
        // External BCL IDisposable.Dispose -> valid even without side-by-side XML!
        Assert.Empty(dispose.StructuralFindings);
    }

    [Fact]
    public void InheritDoc_AmbiguousInterfaces_UnresolvedTarget_BrokenCref_AndCycle()
    {
        const string code = """
            namespace Demo;

            /// <summary>First interface.</summary>
            public interface IFirst
            {
                /// <summary>Runs from first.</summary>
                void Run();
            }

            /// <summary>Second interface.</summary>
            public interface ISecond
            {
                /// <summary>Runs from second.</summary>
                void Run();
            }

            /// <summary>Undocumented base.</summary>
            public class UndocBase
            {
                public virtual void DoWork() { }
            }

            /// <summary>Implementation with inheritdoc edge cases.</summary>
            public sealed class EdgeImpl : UndocBase, IFirst, ISecond
            {
                /// <inheritdoc />
                public void Run() { }

                /// <inheritdoc />
                public override void DoWork() { }

                /// <inheritdoc cref="DoesNotExist" />
                public void BrokenCref() { }

                /// <inheritdoc cref="CycleB" />
                public void CycleA() { }

                /// <inheritdoc cref="CycleA" />
                public void CycleB() { }
            }
            """;

        var members = RoslynTestHelper.CollectFromSource(code);
        var byName = members.Where(m => m.Symbol.ContainingType?.Name == "EdgeImpl")
            .ToDictionary(m => m.Symbol.Name, m => m);

        Assert.Single(byName["Run"].StructuralFindings, f => f.DiagnosticId == "RS2005");
        Assert.Single(byName["DoWork"].StructuralFindings, f => f.DiagnosticId == "RS2006");
        Assert.Single(byName["BrokenCref"].StructuralFindings, f => f.DiagnosticId == "RS2006");
        Assert.Single(byName["CycleA"].StructuralFindings, f => f.DiagnosticId == "RS2006");
        Assert.Single(byName["CycleB"].StructuralFindings, f => f.DiagnosticId == "RS2006");
    }

    [Fact]
    public void PartialMembersAndTypes_FollowCompilerPrecedenceAndFlagDuplicatePartialSummary()
    {
        const string fileA = """
            namespace Demo;

            /// <summary>Canonical partial type summary.</summary>
            public partial class Widget
            {
                /// <summary>Defining method doc (superseded by implementing).</summary>
                public partial void BothDoc();

                public partial int PropUndoc { get; }
            }

            /// <summary>First duplicate summary.</summary>
            public partial class DupType
            {
            }
            """;

        const string fileB = """
            namespace Demo;

            public partial class Widget
            {
                /// <summary>Implementing method doc wins.</summary>
                /// <param name="bogus">Obsolete param on winning half.</param>
                public partial void BothDoc() { }

                public partial int PropUndoc => 7;
            }

            /// <summary>Second duplicate summary triggers RS2007.</summary>
            public partial class DupType
            {
            }
            """;

        var members = RoslynTestHelper.CollectFromSources([("FileA.cs", fileA), ("FileB.cs", fileB)]);

        // Widget has only ONE canonical documented part (FileA) -> zero RS2001 on FileB!
        var widgetTypes = members.Where(m => m.Symbol.Name == "Widget").ToList();
        Assert.Single(widgetTypes);
        Assert.Empty(widgetTypes[0].StructuralFindings);

        // BothDoc: implementing half (FileB) is canonical -> its obsolete <param name="bogus"> triggers RS2003!
        var bothDoc = Assert.Single(members, m => m.Symbol.Name == "BothDoc");
        Assert.Equal("FileB.cs", bothDoc.FilePath);
        Assert.Single(bothDoc.StructuralFindings, f => f.DiagnosticId == "RS2003" && f.TargetName == "bogus");

        // PropUndoc: neither half documented -> defining half (FileA) owns RS2001!
        var propUndoc = Assert.Single(members, m => m.Symbol.Name == "PropUndoc");
        Assert.Equal("FileA.cs", propUndoc.FilePath);
        Assert.Single(propUndoc.StructuralFindings, f => f.DiagnosticId == "RS2001");

        // DupType: second summary on FileB emits RS2007!
        var dupFindings = members
            .Where(m => m.Symbol.Name == "DupType")
            .SelectMany(m => m.StructuralFindings)
            .ToList();
        Assert.Single(dupFindings, f => f.DiagnosticId == "RS2007");
    }

    [Fact]
    public void XmlDocInspector_HandlesInclude_CustomTags_ProhibitedRemove_ObsoleteTags_MalformedXml_AndManagedIds()
    {
        const string code = """
            namespace Demo;

            /// <include file="external.xml" path="doc/members/member[@name='T:Demo.Included']/*" />
            public sealed class Included
            {
                /// <summary>Greets a user.</summary>
                /// <param name="name">User name.</param>
                /// <param name="oldParam">Deleted parameter.</param>
                /// <exception cref="System.ArgumentNullException">Thrown when null.</exception>
                /// <remarks>Ignored section preserved verbatim.</remarks>
                /// <response code="200">Custom tag preserved untouched.</response>
                /// <returns>Greeting text.</returns>
                public string Greet(string name) => $"Hi {name}";

                /// <summary>Broken unclosed tag
                public void BrokenXml() { }
            }
            """;

        var cfg = RoslynTestHelper.DefaultConfig(overrides: new Dictionary<DocSection, SectionPolicy>
        {
            [DocSection.Exception] = SectionPolicy.Remove,
            [DocSection.Remarks] = SectionPolicy.Ignore
        });

        var members = RoslynTestHelper.CollectFromSource(code, cfg);
        var included = members.Single(m => m.Symbol.Name == "Included");
        var greet = members.Single(m => m.Symbol.Name == "Greet");
        var broken = members.Single(m => m.Symbol.Name == "BrokenXml");

        // <include> exempts from RS2001.
        Assert.True(included.HasIncludeDirective);
        Assert.Empty(included.StructuralFindings);

        // Greet:
        // - Managed elements E0..E3 ONLY for summary, param(name), param(oldParam), returns
        //   (NOT exception[remove], NOT remarks[ignore], NOT <response>[custom]!).
        Assert.Equal(4, greet.ManagedElements.Count);
        Assert.Equal(["E0", "E1", "E2", "E3"], greet.ManagedElements.Select(e => e.ElementId));
        Assert.Equal(
            [DocSection.Summary, DocSection.Param, DocSection.Param, DocSection.Returns],
            greet.ManagedElements.Select(e => e.Section));

        // Deterministic findings: RS2002 (prohibited exception) + RS2003 (obsolete param oldParam).
        Assert.Single(greet.StructuralFindings, f => f.DiagnosticId == "RS2002" && f.Section == DocSection.Exception);
        Assert.Single(greet.StructuralFindings, f => f.DiagnosticId == "RS2003" && f.TargetName == "oldParam" && f.ElementId == "E2");

        // BrokenXml: RS2004 malformed XML, zero managed elements, no cascading RS2001.
        Assert.True(broken.HasMalformedXml);
        Assert.Empty(broken.ManagedElements);
        var malformed = Assert.Single(broken.StructuralFindings);
        Assert.Equal("RS2004", malformed.DiagnosticId);
    }
}
