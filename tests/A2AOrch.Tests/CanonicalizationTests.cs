using A2AOrch.Card;
using Xunit;

namespace A2AOrch.Tests;

/// <summary>
/// RFC 8785 (JCS) canonicalization — validated end-to-end against the RFC's own reference
/// test vectors (vendored under TestVectors, source: cyberphone/json-canonicalization testdata).
/// </summary>
public class CanonicalizationTests
{
    private static readonly string TestVectorsRoot =
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "TestVectors");

    public static IEnumerable<object[]> RfcVectorFiles() =>
        Directory.GetFiles(Path.Combine(TestVectorsRoot, "Input"), "*.json")
                 .Select(input => new object[]
                 {
                     input,
                     Path.Combine(TestVectorsRoot, "Output", Path.GetFileName(input)),
                 });

    [Theory]
    [MemberData(nameof(RfcVectorFiles))]
    public void Rfc8785_Reference_Vectors_Are_Reproduced_Exactly(string inputPath, string outputPath)
    {
        var input = File.ReadAllText(inputPath);
        var expected = File.ReadAllText(outputPath).TrimEnd();

        var actual = AgentCardCanonicalizer.CanonicalizeJson(input);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Object_Properties_Are_CodePoint_Sorted()
    {
        var actual = AgentCardCanonicalizer.CanonicalizeJson("""{"b":2,"a":1}""");

        Assert.Equal("""{"a":1,"b":2}""", actual);
    }

    [Fact]
    public void Canonicalize_Is_Idempotent_And_Signature_Agnostic()
    {
        var card = Samples.SampleCard();
        var canonicalBefore = AgentCardCanonicalizer.Canonicalize(card);

        AgentCardSigner.Sign(card, TestKeys.Ec());

        // Removing the signature property is ruled by SerializeForSignature — the signed card
        // must canonicalize to the exact same bytes as the unsigned one.
        Assert.Equal(canonicalBefore, AgentCardCanonicalizer.Canonicalize(card));
        Assert.Equal(canonicalBefore, AgentCardCanonicalizer.CanonicalizeJson(AgentCardCanonicalizer.Canonicalize(card)));
    }
}
