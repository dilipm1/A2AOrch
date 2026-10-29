using A2AOrch.Card;
using A2AOrch.Discovery;
using A2AOrch.Discovery.Config;
using Xunit;

namespace A2AOrch.Tests;

/// <summary>
/// Trust decorator over any mechanism (architecture §5.3): signed passes against pinned
/// anchors; unsigned/tampered/wrong-kid fail closed by default.
/// </summary>
public class VerifyingResolverTests
{
    private static readonly JwsKey Anchor = TestKeys.Ec(); // kid pinned in wrapped payloads

    private static string SignedJson() => SignedJsonWith(Samples.SampleCard());

    private static string SignedJsonWith(AgentCard card)
    {
        AgentCardSigner.Sign(card, Anchor);
        return AgentCardCanonicalizer.Serialize(card);
    }

    private const string CardUrl = "https://stub.test/agents/echo/.well-known/agent-card.json";

    private VerifyingResolver Wrap(AgentCardRef key, string json, VerifyingResolverOptions? options = null)
    {
        var inner = new ConfigResolver(
            new ConfigResolverOptions { Cards = new Dictionary<string, ConfiguredCard> { [key.Value] = new ConfiguredCard { Json = json } } });
        return new VerifyingResolver(inner, options ?? new VerifyingResolverOptions { TrustAnchors = [Anchor] });
    }

    [Fact]
    public async Task Anchor_Matching_Signature_Passes_Through()
    {
        var resolver = Wrap(new AgentCardRef("echo"), SignedJson());

        var card = await resolver.ResolveAsync(new AgentCardRef("echo"));

        Assert.NotNull(card);
        Assert.Equal("Echo Agent", card?.Name);
    }

    [Fact]
    public async Task Unsigned_Card_Fails_Closed_By_Default()
    {
        var resolver = Wrap(new AgentCardRef("echo"), AgentCardCanonicalizer.Serialize(Samples.SampleCard()));

        Assert.Null(await resolver.ResolveAsync(new AgentCardRef("echo")));
    }

    [Fact]
    public async Task Unsigned_Card_Passes_When_Composition_Opts_Out()
    {
        var json = AgentCardCanonicalizer.Serialize(Samples.SampleCard());
        var resolver = Wrap(new AgentCardRef("echo"), json,
            new VerifyingResolverOptions { TrustAnchors = [Anchor], RejectUnsigned = false });

        var card = await resolver.ResolveAsync(new AgentCardRef("echo"));
        Assert.NotNull(card);
    }

    [Fact]
    public async Task Tampered_Card_Is_Excluded()
    {
        // true signature (of the clean card) replayed onto mutated content
        var clean = Samples.SampleCard();
        var tampered = Samples.TamperedCard();
        AgentCardSigner.Sign(clean, Anchor);
        tampered.Signature = clean.Signature;

        var resolver = Wrap(new AgentCardRef("echo"), AgentCardCanonicalizer.Serialize(tampered));

        Assert.Null(await resolver.ResolveAsync(new AgentCardRef("echo")));
    }

    [Fact]
    public async Task Unknown_Kid_Is_Excluded_Even_If_Elsewhere_Signature_Is_Wellformed()
    {
        var card = Samples.SampleCard();
        AgentCardSigner.Sign(card, TestKeys.Ec()); // fresh key → kid differs from the pinned Anchor
        var json = AgentCardCanonicalizer.Serialize(card);

        var resolver = Wrap(new AgentCardRef("echo"), json);

        Assert.Null(await resolver.ResolveAsync(new AgentCardRef("echo")));
    }

    [Fact]
    public async Task List_Filters_Out_Excluded_Candidates()
    {
        var options = new ConfigResolverOptions
        {
            Cards = new Dictionary<string, ConfiguredCard>
            {
                ["signed"] = new ConfiguredCard { Json = SignedJson() },
                ["unsigned"] = new ConfiguredCard { Json = AgentCardCanonicalizer.Serialize(Samples.SampleCard()) },
            },
        };
        var resolver = new VerifyingResolver(new ConfigResolver(options), new VerifyingResolverOptions { TrustAnchors = [Anchor] });

        var passing = await resolver.ListAsync();

        Assert.Single(passing);
        Assert.Equal("Echo Agent", passing[0].Name);
    }
}
