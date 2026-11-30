using System.Net;
using System.Net.Http.Headers;
using A2AOrch.Card;

namespace A2AOrch.Discovery.WellKnown;

/// <summary>Outcome of a card HTTP fetch per spec §8.2/§8.6 (open discovery + caching guidance).</summary>
/// <param name="Card">200 OK body parsed; null on 404 (or alongside <see cref="NotModified"/>).</param>
/// <param name="NotModified">304 received — caller must reuse its stored card and refresh expiry.</param>
/// <param name="ETag">Server-provided ETag for the next conditional request; null when absent.</param>
/// <param name="MaxAge">Cache-Control max-age; null when the server did not declare a lifetime.</param>
/// <param name="CompletedAt">Client-side completion timestamp.</param>
public sealed record CardFetchResult(
    AgentCard? Card,
    bool NotModified,
    string? ETag,
    TimeSpan? MaxAge,
    DateTimeOffset CompletedAt);

/// <summary>
/// Shared HTTP mechanics for card fetching (used by WellKnownResolver and ConfigResolver URL
/// entries). Performs conditional GETs (If-None-Match) but stores nothing — caching state
/// lives in <see cref="ICardCache"/>. One gateway may be shared across resolvers.
/// </summary>
public sealed class HttpCardGateway
{
    private readonly HttpClient _client;

    public HttpCardGateway(HttpClient httpClient) => _client = httpClient;

    public HttpCardGateway(HttpMessageHandler handler)
        : this(new HttpClient(handler)) // default timeout applies; tests use stub handlers
    {
    }

    public async Task<CardFetchResult> FetchAsync(
        Uri cardUri, string? ifNoneMatchEtag = null, CancellationToken cancellationToken = default) =>
        await FetchAsync(cardUri, ifNoneMatchEtag, authorization: null, cancellationToken).ConfigureAwait(false);

    /// <summary>Authenticated variant for gated extended-card fetches (§4.3).</summary>
    public async Task<CardFetchResult> FetchAsync(
        Uri cardUri, string? ifNoneMatchEtag, AuthenticationHeaderValue? authorization, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, cardUri);
        request.Headers.Accept.ParseAdd("application/json");
        if (!string.IsNullOrWhiteSpace(ifNoneMatchEtag))
        {
            request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Parse(ifNoneMatchEtag));
        }
        if (authorization is not null)
        {
            request.Headers.Authorization = authorization;
        }

        using var response = await _client.SendAsync(request, cancellationToken).ConfigureAwait(false);

        var completedAt = DateTimeOffset.UtcNow;
        var etag = response.Headers.ETag?.ToString();
        var maxAge = response.Headers.CacheControl?.MaxAge;

        if (response.StatusCode == HttpStatusCode.NotModified)
        {
            return new CardFetchResult(null, NotModified: true, etag, maxAge, completedAt);
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return new CardFetchResult(null, NotModified: false, etag, MaxAge: null, completedAt);
        }

        response.EnsureSuccessStatusCode(); // other non-2xx → throw; callers fail visibly

        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return new CardFetchResult(AgentCardCanonicalizer.Parse(json), NotModified: false, etag, maxAge, completedAt);
    }
}
