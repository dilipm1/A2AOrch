using A2AOrch.Card;

namespace A2AOrch.Discovery.WellKnown;

/// <summary>
/// Open discovery over the well-known URI (spec §8.2): <c>https://{'{'}base{'}'}/.well-known/agent-card.json</c>.
/// Honors HTTP caching semantics end-to-end (spec §8.6): serves fresh cached entries without
/// network traffic, sends conditional requests (If-None-Match) when revalidating, extends expiry
/// on 304, and never caches servers that did not send Cache-Control max-age.
/// Enumeration (<see cref="ListAsync"/>) is impossible on this mechanism — returns empty.
/// </summary>
public sealed class WellKnownResolver(HttpCardGateway gateway, ICardCache? cardCache = null) : IAgentCardResolver
{
    private readonly HttpCardGateway _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    private readonly ICardCache _cache = cardCache ?? new InMemoryCardCache();

    public async Task<AgentCard?> ResolveAsync(AgentCardRef reference, CancellationToken cancellationToken = default)
    {
        var cardUri = WellKnownCardUri.From(reference.Value);
        var now = DateTimeOffset.UtcNow;

        if (_cache.Peek(cardUri) is { } cached && cached.IsFresh(now))
        {
            return cached.Card; // zero network traffic while Cache-Control max-age holds
        }

        var storedEtag = _cache.Peek(cardUri)?.ETag;
        var fetch = await _gateway.FetchAsync(cardUri, storedEtag, cancellationToken).ConfigureAwait(false);

        if (fetch.NotModified && fetch.Card is null)
        {
            // 304: stored card survives untouched — refresh expiry only (spec §8.6.1 client guidance)
            _cache.Extend(cardUri, now + (fetch.MaxAge ?? DefaultRevalidationLifetime));
            return _cache.Peek(cardUri)?.Card
                   ?? throw new InvalidOperationException(
                       "Server returned 304 but no card is cached — cannot satisfy revalidation.");
        }

        if (fetch.Card is null)
        {
            _cache.Remove(cardUri);
            return null;
        }

        if (fetch.MaxAge is { } lifetime)
        {
            _cache.Store(cardUri, new CachedCard(fetch.Card, fetch.ETag, now + lifetime));
        }
        else
        {
            _cache.Remove(cardUri); // no declared lifetime → serve-through, never cache
        }

        return fetch.Card;
    }

    public Task<IReadOnlyList<AgentCard>> ListAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<AgentCard>>([]);

    /// <summary>Fallback expiry applied on 304 when the refreshed response omits Cache-Control.</summary>
    private static TimeSpan DefaultRevalidationLifetime { get; } = TimeSpan.FromMinutes(1);
}
