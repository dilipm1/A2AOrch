using A2AOrch.Card;
using A2AOrch.Discovery;
using A2AOrch.Discovery.Config;
using A2AOrch.Discovery.WellKnown;
using Xunit;

namespace A2AOrch.Tests;

/// <summary>Direct-configuration discovery (spec §8.2 mechanism 3): inline JSON and pre-configured URLs.</summary>
public class ConfigResolverTests
{
    private static readonly string CardJson = AgentCardCanonicalizer.Serialize(Samples.SampleCard());
    private const string CardUrl = "https://stub.test/agents/echo/.well-known/agent-card.json";

    private static ConfigResolverOptions OptionsWith(ConfiguredCard entry, string name = "echo") =>
        new() { Cards = new Dictionary<string, ConfiguredCard> { [name] = entry } };

    [Fact]
    public async Task Inline_Json_Configuration_Resolves_Directly()
    {
        var resolver = new ConfigResolver(OptionsWith(new ConfiguredCard { Json = CardJson }));

        var card = await resolver.ResolveAsync(new AgentCardRef("echo"));

        Assert.Equal("Echo Agent", card?.Name);
        Assert.Null(card?.Signature); // inline config is content, not transport — no caching/HTTP semantics involved
    }

    [Fact]
    public async Task Url_Configuration_Fetches_Through_Gateway()
    {
        var server = new StubCardServer();
        server.ServeJson(CardUrl, () => CardJson);
        var resolver = new ConfigResolver(OptionsWithUrl, new HttpCardGateway(server));

        var card = await resolver.ResolveAsync(new AgentCardRef("echo"));

        Assert.Equal("Echo Agent", card?.Name);
        Assert.Equal(1, server.RequestCount);
        Assert.Null(server.Requests[0].IfNoneMatch); // unconditional fetch — config has no stored etag state
    }

    [Fact]
    public async Task Unknown_Configured_Name_Returns_Null()
    {
        var resolver = new ConfigResolver(OptionsWith(new ConfiguredCard { Json = CardJson }));

        Assert.Null(await resolver.ResolveAsync(new AgentCardRef("mystery")));
    }

    [Fact]
    public async Task List_Returns_All_Configured_Cards_Ordered()
    {
        var server = new StubCardServer();
        server.ServeJson(CardUrl, () => CardJson);
        var options = new ConfigResolverOptions
        {
            Cards = new Dictionary<string, ConfiguredCard>
            {
                ["zeta"] = new ConfiguredCard { Json = CardJson },
                ["alpha"] = new ConfiguredCard { Url = CardUrl },
            },
        };
        var resolver = new ConfigResolver(options, new HttpCardGateway(server));

        var cards = await resolver.ListAsync();

        Assert.Equal(2, cards.Count);
        Assert.All(cards, card => Assert.Equal("Echo Agent", card.Name));
        Assert.Equal(1, server.RequestCount); // inline json needs no network; url entry does
    }

    private static ConfigResolverOptions OptionsWithUrl => OptionsWith(new ConfiguredCard { Url = CardUrl });
}
