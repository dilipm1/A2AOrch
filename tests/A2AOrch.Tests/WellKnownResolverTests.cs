using A2AOrch.Card;
using A2AOrch.Discovery;
using A2AOrch.Discovery.WellKnown;
using Xunit;

namespace A2AOrch.Tests;

/// <summary>
/// Open-discovery semantics: URL construction, freshness serving, conditional revalidation
/// (spec §8.6), revision replacement, and serve-through for sessions the server declines to cache.
/// </summary>
public class WellKnownResolverTests
{
    private static readonly string CardJson = AgentCardCanonicalizer.Serialize(Samples.SampleCard());
    private static readonly string CardUrl = "https://stub.test/agents/echo/.well-known/agent-card.json";

    private const string EtagV1 = "\"echo-v1\"";
    private const string EtagV2 = "\"echo-v2\"";

    private static AgentCardRef BaseRef => new("https://stub.test/agents/echo");
    private static AgentCardRef CardUrlRef => new(CardUrl);
    private static AgentCardRef TrailingSlashRef => new("https://stub.test/agents/echo/");

    /// <summary>Same card with a revised description — emulates an agent bumping its card.</summary>
    private static string RevisedJson =>
        AgentCardCanonicalizer.Serialize(Samples.RevisedSampleCard());

    [Fact]
    public async Task Builds_WellKnown_Url_From_Base_And_Passes_Complete_Urls_Through()
    {
        var server = new StubCardServer();
        server.ServeJson(CardUrl, () => CardJson);
        var resolver = new WellKnownResolver(new HttpCardGateway(server));

        foreach (var reference in new[] { BaseRef, TrailingSlashRef, CardUrlRef })
        {
            var card = await resolver.ResolveAsync(reference);
            Assert.Equal("Echo Agent", card?.Name);
        }

        Assert.Equal(3, server.RequestCount);
        Assert.All(server.Requests, request => Assert.Equal(CardUrl, request.Url));
    }

    [Fact]
    public async Task Fresh_Cache_Entry_Is_Served_Without_Network_Traffic()
    {
        var server = new StubCardServer();
        server.ServeJson(CardUrl, () => CardJson, EtagV1, "max-age=60");
        var resolver = new WellKnownResolver(new HttpCardGateway(server));

        var first = await resolver.ResolveAsync(BaseRef);
        var second = await resolver.ResolveAsync(BaseRef);

        Assert.Equal("Echo Agent", first?.Name);
        Assert.Same(first, second);          // cached instance reused, not re-parsed
        Assert.Equal(1, server.RequestCount); // max-age not passed → zero network traffic
    }

    [Fact]
    public async Task Stale_Entry_Revalidates_With_IfNoneMatch_And_Extends_On_304()
    {
        var server = new StubCardServer();
        server.ServeJson(CardUrl, () => CardJson, EtagV1, "max-age=60");
        var cache = new InMemoryCardCache();
        var resolver = new WellKnownResolver(new HttpCardGateway(server), cache);

        var original = await resolver.ResolveAsync(BaseRef);
        var cardUri = WellKnownCardUri.From(BaseRef.Value);
        cache.Store(cardUri, new CachedCard(original!, EtagV1, DateTimeOffset.UtcNow.AddSeconds(-1))); // force stale
        server.ServeNotModified(CardUrl);

        var revalidated = await resolver.ResolveAsync(BaseRef);

        Assert.Same(original, revalidated);                        // 304 → stored card reused untouched
        Assert.Equal(2, server.RequestCount);
        Assert.Equal(EtagV1, server.Requests[1].IfNoneMatch);       // conditional GET carried the stored ETag
        Assert.True(cache.Peek(cardUri)!.IsFresh(DateTimeOffset.UtcNow));
        Assert.Equal(original!.Version, cache.Peek(cardUri)!.Card.Version); // there is no external card leak — preserved fingerprint
    }

    [Fact]
    public async Task Changed_Revision_Replaces_Cached_Card_And_Stored_Etag()
    {
        var server = new StubCardServer();
        server.ServeJson(CardUrl, () => CardJson, EtagV1, "max-age=60");
        var cache = new InMemoryCardCache();
        var resolver = new WellKnownResolver(new HttpCardGateway(server), cache);

        var original = await resolver.ResolveAsync(BaseRef);
        var cardUri = WellKnownCardUri.From(BaseRef.Value);
        cache.Store(cardUri, new CachedCard(original!, EtagV1, DateTimeOffset.UtcNow.AddSeconds(-1))); // force stale

        server.ServeJson(CardUrl, () => RevisedJson, EtagV2, "max-age=60");
        var replaced = await resolver.ResolveAsync(BaseRef);

        Assert.Equal("An example agent that echoes messages. (revised)", replaced?.Description);
        Assert.Equal(EtagV2, cache.Peek(cardUri)!.ETag); // ETag advanced together with the body

        // A later revalidation must carry the NEW etag
        cache.Store(cardUri, new CachedCard(replaced!, EtagV2, DateTimeOffset.UtcNow.AddSeconds(-1)));
        server.ServeNotModified(CardUrl);
        await resolver.ResolveAsync(BaseRef);
        Assert.Equal(EtagV2, server.Requests[^1].IfNoneMatch);
    }

    [Fact]
    public async Task Server_Without_CacheLifetime_Is_Served_Through_Uncached()
    {
        var server = new StubCardServer();
        server.ServeJson(CardUrl, () => CardJson); // no Cache-Control
        var cache = new InMemoryCardCache();
        var resolver = new WellKnownResolver(new HttpCardGateway(server), cache);

        await resolver.ResolveAsync(BaseRef);
        await resolver.ResolveAsync(BaseRef);

        Assert.Equal(2, server.RequestCount);                       // never cached locally
        Assert.Null(cache.Peek(WellKnownCardUri.From(BaseRef.Value)));
    }
}
