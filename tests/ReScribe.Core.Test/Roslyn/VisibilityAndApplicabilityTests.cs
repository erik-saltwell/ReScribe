using ReScribe.Core.Models;

namespace ReScribe.Core.Test.Roslyn;

public sealed class VisibilityAndApplicabilityTests
{
    [Fact]
    public void EffectiveVisibility_HandlesNestedChainsFileTypesAndExplicitInterfaces()
    {
        const string code = """
            namespace Demo;

            public interface IPublicApi
            {
                void PublicContract();
            }

            internal interface IInternalApi
            {
                void InternalContract();
            }

            public class PublicHost : IPublicApi, IInternalApi
            {
                public void PublicMethod() { }
                protected void ProtectedMethod() { }
                protected internal void ProtectedInternalMethod() { }
                internal void InternalMethod() { }
                private protected void PrivateProtectedMethod() { }
                private void PrivateMethod() { }

                void IPublicApi.PublicContract() { }
                void IInternalApi.InternalContract() { }

                private class PrivateNested
                {
                    public void PublicInsidePrivate() { }
                }
            }

            internal class InternalHost : IPublicApi
            {
                public void PublicInsideInternal() { }
                protected void ProtectedInsideInternal() { }
                void IPublicApi.PublicContract() { }
            }

            file class FileScopedHost
            {
                public void PublicInsideFile() { }
            }
            """;

        // 1. min_visibility = public
        var publicMembers = RoslynTestHelper.CollectFromSource(code, RoslynTestHelper.DefaultConfig(minVisibility: VisibilityLevel.Public));
        var publicNames = publicMembers.Select(m => m.Symbol.Name).ToHashSet(StringComparer.Ordinal);

        Assert.Contains("PublicHost", publicNames);
        Assert.Contains("PublicMethod", publicNames);
        Assert.Contains("ProtectedMethod", publicNames);
        Assert.Contains("ProtectedInternalMethod", publicNames);
        // Explicit implementation of IPublicApi inherits Public visibility even on InternalHost!
        Assert.Equal(2, publicMembers.Count(m => m.Symbol.Name == "Demo.IPublicApi.PublicContract"));

        Assert.DoesNotContain("InternalMethod", publicNames);
        Assert.DoesNotContain("PrivateProtectedMethod", publicNames);
        Assert.DoesNotContain("PrivateMethod", publicNames);
        Assert.DoesNotContain("Demo.IInternalApi.InternalContract", publicNames);
        Assert.DoesNotContain("PublicInsideInternal", publicNames);
        Assert.DoesNotContain("ProtectedInsideInternal", publicNames);
        Assert.DoesNotContain("PublicInsidePrivate", publicNames);
        Assert.DoesNotContain("FileScopedHost", publicNames);
        Assert.DoesNotContain("PublicInsideFile", publicNames);

        // 2. min_visibility = internal (default)
        var internalMembers = RoslynTestHelper.CollectFromSource(code, RoslynTestHelper.DefaultConfig(minVisibility: VisibilityLevel.Internal));
        var internalNames = internalMembers.Select(m => m.Symbol.Name).ToHashSet(StringComparer.Ordinal);

        Assert.Contains("InternalMethod", internalNames);
        Assert.Contains("PrivateProtectedMethod", internalNames);
        Assert.Contains("Demo.IInternalApi.InternalContract", internalNames);
        Assert.Contains("PublicInsideInternal", internalNames);
        Assert.Contains("ProtectedInsideInternal", internalNames);

        Assert.DoesNotContain("PrivateMethod", internalNames);
        Assert.DoesNotContain("PublicInsidePrivate", internalNames);
        Assert.DoesNotContain("FileScopedHost", internalNames);
        Assert.DoesNotContain("PublicInsideFile", internalNames);

        // 3. min_visibility = private
        var privateMembers = RoslynTestHelper.CollectFromSource(code, RoslynTestHelper.DefaultConfig(minVisibility: VisibilityLevel.Private));
        var privateNames = privateMembers.Select(m => m.Symbol.Name).ToHashSet(StringComparer.Ordinal);

        Assert.Contains("PrivateMethod", privateNames);
        Assert.Contains("PublicInsidePrivate", privateNames);
        Assert.Contains("FileScopedHost", privateNames);
        Assert.Contains("PublicInsideFile", privateNames);
    }

    [Fact]
    public void Applicability_HandlesBareTaskValueTask_Records_PrimaryConstructors_Indexers_AndDelegates()
    {
        const string code = """
            using System.Threading.Tasks;

            namespace Demo;

            /// <summary>Primary constructor type.</summary>
            /// <typeparam name="T">Item type.</typeparam>
            /// <param name="seed">Initial seed.</param>
            public sealed class PrimaryBox<T>(int seed)
            {
                /// <summary>Stored seed.</summary>
                public int Seed { get; } = seed;

                /// <summary>Indexer access.</summary>
                /// <param name="index">Zero-based index.</param>
                public T this[int index] => default!;

                /// <summary>Async fire-and-wait.</summary>
                public Task RunAsync() => Task.CompletedTask;

                /// <summary>ValueTask fire-and-wait.</summary>
                public ValueTask PingAsync() => ValueTask.CompletedTask;

                /// <summary>Bare Task with existing returns is allowed (not RS2003).</summary>
                /// <returns>A task representing completion.</returns>
                public Task RunWithReturnsAsync() => Task.CompletedTask;

                /// <summary>Generic Task requires returns.</summary>
                public Task<int> ComputeAsync() => Task.FromResult(seed);

                /// <summary>Generic ValueTask requires returns.</summary>
                public ValueTask<string> ReadAsync() => ValueTask.FromResult("");

                /// <summary>Void method with returns is RS2003.</summary>
                /// <returns>Invalid.</returns>
                public void BadVoid() { }
            }

            /// <summary>Positional record.</summary>
            /// <param name="Name">Display name.</param>
            public sealed record NamedItem(string Name);

            /// <summary>Generic delegate.</summary>
            /// <typeparam name="TIn">Input.</typeparam>
            /// <param name="input">Value.</param>
            public delegate int Transformer<TIn>(TIn input);
            """;

        var members = RoslynTestHelper.CollectFromSource(code);
        var byName = members.ToDictionary(m => m.Symbol.Name, m => m);

        Assert.Empty(byName["PrimaryBox"].StructuralFindings);
        Assert.Empty(byName["Seed"].StructuralFindings); // value defaults to optional
        Assert.Empty(byName["this[]"].StructuralFindings);
        Assert.Empty(byName["RunAsync"].StructuralFindings); // bare Task doesn't require <returns>
        Assert.Empty(byName["PingAsync"].StructuralFindings); // bare ValueTask doesn't require <returns>
        Assert.Empty(byName["RunWithReturnsAsync"].StructuralFindings); // existing <returns> on bare Task allowed
        Assert.Empty(byName["NamedItem"].StructuralFindings);

        // Task<T> and ValueTask<T> require <returns> -> RS2001
        Assert.Single(byName["ComputeAsync"].StructuralFindings, f => f.DiagnosticId == "RS2001" && f.Section == DocSection.Returns);
        Assert.Single(byName["ReadAsync"].StructuralFindings, f => f.DiagnosticId == "RS2001" && f.Section == DocSection.Returns);

        // void with <returns> -> RS2003
        Assert.Single(byName["BadVoid"].StructuralFindings, f => f.DiagnosticId == "RS2003" && f.Section == DocSection.Returns);

        // Non-void delegate missing <returns> -> RS2001
        Assert.Single(byName["Transformer"].StructuralFindings, f => f.DiagnosticId == "RS2001" && f.Section == DocSection.Returns);
    }

    [Fact]
    public void Applicability_PropertyValueRequiredPolicy_EnforcesValueAndFlagsValueOnMethod()
    {
        const string code = """
            namespace Demo;

            /// <summary>Host.</summary>
            public class Host
            {
                /// <summary>Count property.</summary>
                public int Count { get; set; }

                /// <summary>Invalid value on method.</summary>
                /// <value>Wrong tag.</value>
                public void Reset() { }
            }
            """;

        var cfg = RoslynTestHelper.DefaultConfig(overrides: new Dictionary<DocSection, SectionPolicy>
        {
            [DocSection.Value] = SectionPolicy.Required
        });

        var members = RoslynTestHelper.CollectFromSource(code, cfg);
        var count = members.Single(m => m.Symbol.Name == "Count");
        var reset = members.Single(m => m.Symbol.Name == "Reset");

        Assert.Single(count.StructuralFindings, f => f.DiagnosticId == "RS2001" && f.Section == DocSection.Value);
        Assert.Single(reset.StructuralFindings, f => f.DiagnosticId == "RS2003" && f.Section == DocSection.Value);
    }
}
