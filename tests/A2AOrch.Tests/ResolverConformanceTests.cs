using A2AOrch.Card;
using A2AOrch.Core;
using A2AOrch.Discovery;
using A2AOrch.Discovery.Config;
using A2AOrch.Discovery.WellKnown;
using Xunit;

namespace A2AOrch.Tests;

/// <summary>
/// P1 conformance proof (architecture §5/§12): one card presented by different mechanisms
/// (inline config, configured URL, well-known URI, local CapabilityRegistry) must be
/// indistinguishable at the boundary — same content, identical canonical bytes.
/// </summary>
public class ResolverConformanceTests
{
    private static readonly string CardJson = AgentCardCanonicalizer.Serialize(Samples.SampleCard());
    private const string CardUrl = "https://stub.test/agents/echo/.well-known/agent-card.json";

    [Fact]
    public async Task Same_Card_Across_Mechanisms_Is_Byte_Identical_At_The_Boundary()
    {
        var server = new StubCardServer();
        server.ServeJson(CardUrl, () => CardJson);

        var inline = await new ConfigResolver(new ConfigResolverOptions
        {
            Cards = new Dictionary<string, ConfiguredCard> { ["echo-inline"] = new ConfiguredCard { Json = CardJson } },
        }).ResolveAsync(new AgentCardRef("echo-inline"));

        var configuredUrl = await new ConfigResolver(new ConfigResolverOptions
        {
            Cards = new Dictionary<string, ConfiguredCard> { ["echo-url"] = new ConfiguredCard { Url = CardUrl } },
        }, new HttpCardGateway(server)).ResolveAsync(new AgentCardRef("echo-url"));

        var wellKnown = await new WellKnownResolver(new HttpCardGateway(server))
            .ResolveAsync(new AgentCardRef(CardUrl));

        var registry = new CapabilityRegistry();
        registry.Upsert("echo-registry", inline!);
        var viaRegistry = await registry.ResolveAsync(new AgentCardRef("echo-registry"));

        Assert.NotNull(inline);
        Assert.NotNull(configuredUrl);
        Assert.NotNull(wellKnown);
        Assert.NotNull(viaRegistry);

        var canonical = AgentCardCanonicalizer.Canonicalize(inline!);
        Assert.Equal(canonical, AgentCardCanonicalizer.Canonicalize(configuredUrl!));
        Assert.Equal(canonical, AgentCardCanonicalizer.Canonicalize(wellKnown!));
        Assert.Equal(canonical, AgentCardCanonicalizer.Canonicalize(viaRegistry!));
    }
}
