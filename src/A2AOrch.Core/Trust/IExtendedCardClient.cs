using System.Net.Http.Headers;
using A2AOrch.Card;
using A2AOrch.Discovery.WellKnown;

namespace A2AOrch.Core;

/// <summary>
/// Port for the gated extended-card fetch (architecture §6.1 ③.3, §7.3): authenticate first,
/// then retrieve the full card. The Negotiator re-verifies whatever comes back — the port is a
/// plain fetch, the trust decision stays with a single owner.
/// </summary>
public interface IExtendedCardClient
{
    /// <summary>Returns null when the agent serves no extended card; throws on transport failure.</summary>
    Task<AgentCard?> FetchAsync(AgentCard card, AuthCredentials? credentials, CancellationToken cancellationToken = default);
}

/// <summary>
/// Binding over the shared card gateway: one authenticated GET of the agent's card URL — no
/// cache state held (extended cards are fetched fresh per negotiation; §8.6 semantics stay
/// with the anonymous discovery path).
/// </summary>
public sealed class GatewayExtendedCardClient(HttpCardGateway gateway) : IExtendedCardClient
{
    public async Task<AgentCard?> FetchAsync(AgentCard card, AuthCredentials? credentials, CancellationToken cancellationToken = default)
    {
        var authorization = credentials is { } granted
            ? new AuthenticationHeaderValue(granted.Scheme, granted.Token)
            : null;
        var result = await gateway
            .FetchAsync(new Uri(card.Url), ifNoneMatchEtag: null, authorization, cancellationToken)
            .ConfigureAwait(false);

        return result.Card; // 404 → null; other non-2xx throw from the gateway — both visible
    }
}
