using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace A2AOrch.Tests;

/// <summary>
/// In-memory HTTP stub serving prearranged responses — not sockets. Enables precise assertions
/// on conditional-GET behavior (If-None-Match carried, 304 paths, request counts) and on the
/// JSON-RPC binding (method envelope, message parts, Authorization header).
/// </summary>
internal sealed class StubCardServer : HttpMessageHandler
{
    private readonly ConcurrentDictionary<string, Func<HttpRequestMessage, HttpResponseMessage>> _routes =
        new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<Snapshot> _requests = new();

    public sealed record Snapshot(string Url, string? IfNoneMatch, string? Body, string? Authorization);

    public IReadOnlyList<Snapshot> Requests => _requests.ToList();

    public int RequestCount => _requests.Count;

    public void Serve(string absoluteUrl, Func<HttpRequestMessage, HttpResponseMessage> respondTo) =>
        _routes[absoluteUrl] = respondTo;

    public void ServeJson(string absoluteUrl, Func<string> bodyFactory, string? etag = null, string? cacheControl = null) =>
        Serve(absoluteUrl, _ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(bodyFactory(), Encoding.UTF8, "application/json"),
            };
            if (etag is not null) response.Headers.ETag = EntityTagHeaderValue.Parse(etag);
            if (cacheControl is not null) response.Headers.CacheControl = CacheControlHeaderValue.Parse(cacheControl);
            return response;
        });

    public void ServeNotModified(string absoluteUrl) =>
        Serve(absoluteUrl, _ => new HttpResponseMessage(HttpStatusCode.NotModified));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null
            ? null
            : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var snapshot = new Snapshot(
            request.RequestUri!.ToString(),
            request.Headers.IfNoneMatch.FirstOrDefault()?.ToString(),
            body,
            request.Headers.Authorization?.ToString());
        _requests.Enqueue(snapshot);
        var response = _routes.TryGetValue(snapshot.Url, out var respond)
            ? respond(request)
            : new HttpResponseMessage(HttpStatusCode.NotFound);
        return response;
    }
}
