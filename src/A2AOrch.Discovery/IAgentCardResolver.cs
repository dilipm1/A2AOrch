using A2AOrch.Card;

namespace A2AOrch.Discovery;

/// <summary>
/// The discovery seam (architecture §5): one interface, interchangeable mechanisms —
/// well-known URI, registry/catalog, direct configuration. Consumers depend only on this
/// interface and on <see cref="AgentCard"/>; they never need to know which mechanism served a card.
/// </summary>
public interface IAgentCardResolver
{
    /// <summary>
    /// Exact lookup (refresh path). Returns null when the reference is unknown to this
    /// mechanism or the card cannot be served; throws on malformed payloads (contract
    /// violations must be visible, not swallowed).
    /// </summary>
    Task<AgentCard?> ResolveAsync(AgentCardRef reference, CancellationToken cancellationToken = default);

    /// <summary>
    /// Population query feeding the Matcher (Phase 3). Mechanisms without enumeration
    /// capability (e.g. well-known) return an empty list — exact <see cref="ResolveAsync"/>
    /// remains the only mandatory contract.
    /// </summary>
    Task<IReadOnlyList<AgentCard>> ListAsync(CancellationToken cancellationToken = default);
}
