using System.Collections.Concurrent;
using A2AOrch.Card;

namespace A2AOrch.Discovery.WellKnown;

/// <summary>A previously fetched card plus its revalidation state (spec §8.6.2 client guidance).</summary>
public sealed record CachedCard(
    AgentCard Card,
    string? ETag,
    DateTimeOffset ExpiresAt)
{
    public bool IsFresh(DateTimeOffset now) => now < ExpiresAt;
}

/// <summary>
/// Storage for fetched cards keyed by card URL. The cache is a *spec-correct HTTP-caching
/// cache*, not a semantic registry (that is the Phase 3 Capability Registry): entries are
/// replaced/touched by revalidation, never reasoned about.
/// </summary>
public interface ICardCache
{
    /// <summary>Lookup regardless of freshness — supplies the stored card <b>and its ETag</b> for revalidation.</summary>
    CachedCard? Peek(Uri cardUri);

    void Store(Uri cardUri, CachedCard card);

    /// <summary>304 path: keep card+ETag, move expiry forward only.</summary>
    void Extend(Uri cardUri, DateTimeOffset newExpiresAt);

    bool Remove(Uri cardUri);
}

/// <summary>Thread-safe in-memory default. Expired entries are invisible but rather purged lazily; no background sweeper by design.</summary>
public sealed class InMemoryCardCache : ICardCache
{
    private readonly ConcurrentDictionary<string, CachedCard> _entries = new(StringComparer.Ordinal);

    public CachedCard? Peek(Uri cardUri) => _entries.TryGetValue(Url(cardUri), out var entry) ? entry : null;

    public void Store(Uri cardUri, CachedCard card) => _entries[Url(cardUri)] = card;

    public void Extend(Uri cardUri, DateTimeOffset newExpiresAt)
    {
        var key = Url(cardUri);
        if (_entries.TryGetValue(key, out var entry))
        {
            _entries[key] = entry with { ExpiresAt = newExpiresAt };
        }
    }

    public bool Remove(Uri cardUri) => _entries.TryRemove(Url(cardUri), out _);

    private static string Url(Uri cardUri) => cardUri.ToString();
}
