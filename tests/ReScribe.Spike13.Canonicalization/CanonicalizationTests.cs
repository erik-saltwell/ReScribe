using ReScribe.Spike13.Canonicalization.Canonicalizers;
using ReScribe.Spike13.Canonicalization.Corpus;

namespace ReScribe.Spike13.Canonicalization;

public class CanonicalizationTests
{
    public static IEnumerable<object[]> Suite1Cases() =>
        AdversarialCases.Suite1MustMatch.Select(c => new object[] { c });

    public static IEnumerable<object[]> Suite2Cases() =>
        AdversarialCases.Suite2MustDiffer.Select(c => new object[] { c });

    [Theory]
    [MemberData(nameof(Suite1Cases))]
    public void CandidateB_TokenStream_And_CustomXDoc_ZeroFalseCacheMisses(AdversarialCase c)
    {
        var codeCanon = new TokenStreamCodeCanonicalizer(includeOrdinaryComments: false);
        var xmlCanon = new CustomXDocumentXmlCanonicalizer();

        var exA = RoslynMemberExtractor.Extract(c.SourceA, preprocessorSymbols: c.SymbolsA);
        var exB = RoslynMemberExtractor.Extract(c.SourceB, preprocessorSymbols: c.SymbolsB);

        if (c.Domain is CaseDomain.Code or CaseDomain.Both)
        {
            Assert.Equal(codeCanon.ComputeHash(exA), codeCanon.ComputeHash(exB));
        }

        if (c.Domain is CaseDomain.XmlDoc or CaseDomain.Both)
        {
            Assert.Equal(xmlCanon.ComputeHash(exA), xmlCanon.ComputeHash(exB));
        }
    }

    [Theory]
    [MemberData(nameof(Suite2Cases))]
    public void CandidateB_TokenStream_And_CustomXDoc_ZeroFalseCacheHits(AdversarialCase c)
    {
        var codeCanon = new TokenStreamCodeCanonicalizer(includeOrdinaryComments: false);
        var xmlCanon = new CustomXDocumentXmlCanonicalizer();

        var exA = RoslynMemberExtractor.Extract(c.SourceA, preprocessorSymbols: c.SymbolsA);
        var exB = RoslynMemberExtractor.Extract(c.SourceB, preprocessorSymbols: c.SymbolsB);

        if (c.Domain is CaseDomain.Code or CaseDomain.Both)
        {
            Assert.NotEqual(codeCanon.ComputeHash(exA), codeCanon.ComputeHash(exB));
        }

        if (c.Domain is CaseDomain.XmlDoc or CaseDomain.Both)
        {
            Assert.NotEqual(xmlCanon.ComputeHash(exA), xmlCanon.ComputeHash(exB));
        }
    }

    [Fact]
    public void CandidateB_InterpolatedMultiLineRawString_IndentShiftProducesSameHash()
    {
        var codeCanon = new TokenStreamCodeCanonicalizer();
        var ex4 = RoslynMemberExtractor.Extract(""""
            public class C
            {
                public string S(int x) => $$"""
                    val={{x}}
                    end
                    """;
            }
            """");
        var ex8 = RoslynMemberExtractor.Extract(""""
            public class C
            {
                    public string S(int x) => $$"""
                        val={{x}}
                        end
                        """;
            }
            """");

        Assert.Equal(codeCanon.ComputeHash(ex4), codeCanon.ComputeHash(ex8));
    }

    [Fact]
    public void CandidateB_DocCommentEdit_DoesNotChangeAffirmationCodeHash()
    {
        var codeCanon = new TokenStreamCodeCanonicalizer();
        var xmlCanon = new CustomXDocumentXmlCanonicalizer();

        var exA = RoslynMemberExtractor.Extract("""
            public class C
            {
                /// <summary>Version A.</summary>
                public int Run(int x) => x + 1;
            }
            """);
        var exB = RoslynMemberExtractor.Extract("""
            public class C
            {
                /// <summary>Version B with completely different prose.</summary>
                public int Run(int x) => x + 1;
            }
            """);

        Assert.Equal(codeCanon.ComputeHash(exA), codeCanon.ComputeHash(exB));
        Assert.NotEqual(xmlCanon.ComputeHash(exA), xmlCanon.ComputeHash(exB));
    }

    [Fact]
    public void RealisticCorpus_Contains100Members()
    {
        var members = RealisticMemberCorpus.Build100Members();
        Assert.Equal(100, members.Count);
    }
}
