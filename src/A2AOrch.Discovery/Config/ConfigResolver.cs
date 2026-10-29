using A2AOrch.Card;
using A2AOrch.Discovery.WellKnown;

namespace A2AOrch.Discovery.Config;

/// <summary>
/// Direct-configuration discovery (spec §8.2, mechanism 3): cards verbatim in configuration or
/// via pre-configured card URLs. Deterministic and air-gapped friendly; the trade-off (every
/// change is a reconfiguration) is exactly why it is composed *with* the other mechanisms
/// rather than being the sole source (architecture §5.2).
/// </summary>
public sealed class ConfigResolver(ConfigResolverOptions options, HttpCardGateway? gateway = null) : IAgentCardResolver
{
    private readonly ConfigResolverOptions _options = options ?? throw new ArgumentNullException(nameof(options));
    private readonly HttpCardGateway _gateway = gateway ?? new HttpCardGateway(new HttpClient());

    public async Task<AgentCard?> ResolveAsync(AgentCardRef reference, CancellationToken cancellationToken = default)
    {
        if (!_options.Cards.TryGetValue(reference.Value, out var entry))
        {
            return null; // unknown name in this configuration — not found, per interface contract
        }

        if (entry.Json is { } json)
        {
            return AgentCardCanonicalizer.Parse(json); // malformed JSON throws: config mistakes must be loud
        }

        if (entry.Url is { } url)
        {
            var fetch = await _gateway.FetchAsync(
                new Uri(url), ifNoneMatchEtag: null, cancellationToken).ConfigureAwait(false);

            if (fetch.NotModified)
            {
                throw new InvalidOperationException(
                    $"Unconditional fetch for configured card URL returned 304: '{url}'");
            }

            return fetch.Card;
        }

        throw new InvalidOperationException(
            $"Configured card '{reference.Value}' defines neither Json nor Url.");
    }

    public async Task<IReadOnlyList<AgentCard>> ListAsync(CancellationToken cancellationToken = default)
    {
        var cards = new List<AgentCard>(_options.Cards.Count);
        foreach (var name in _options.Cards.Keys.OrderBy(static key => key, StringComparer.Ordinal))
        {
            cards.Add(await ResolveAsync(new AgentCardRef(name), cancellationToken).ConfigureAwait(false)
                       ?? throw new InvalidOperationException($"Configured card '{name}' could not be resolved."));
        }

        return cards;
    }
}
