using A2AOrch.Card;
using A2AOrch.Discovery;

namespace A2AOrch.Core;

/// <summary>
/// Pipeline stage ③ (architecture §6.1): converts a *selected* agent card into a
/// *ready-to-call* one — refresh, verify (fail closed), extended-card gating, credentials.
/// Trust is negotiated once here; the Executor must never interleave it with dispatch (P5).
/// </summary>
public interface INegotiator
{
    /// <summary>Throws <see cref="NegotiationFailureException"/> for any candidate it cannot make ready — treating the candidate as excluded.</summary>
    Task<NegotiatedCandidate> PrepareAsync(AgentCard candidate, TaskStep step, CancellationToken cancellationToken = default);
}

/// <summary>The negotiation result the Executor dispatches against: final (possibly extended) card + out-of-band credentials.</summary>
public sealed record NegotiatedCandidate(AgentCard Card, AuthCredentials? Credentials);

/// <summary>A candidate could not be made ready — trust, credentials, or extended-card failure. Executable policy: exclude, never retry this candidate.</summary>
public sealed class NegotiationFailureException(string agent, string phase, string reason)
    : Exception($"Negotiation for '{agent}' failed at '{phase}': {reason}")
{
    public string Agent { get; } = agent;

    public string Phase { get; } = phase;
}

public sealed class Negotiator(
    ISecurityBroker broker,
    IAgentCardResolver? refresher = null,
    DispatchTrustOptions? trust = null,
    IExtendedCardClient? extendedCards = null) : INegotiator
{
    public async Task<NegotiatedCandidate> PrepareAsync(AgentCard candidate, TaskStep step, CancellationToken cancellationToken = default)
    {
        try
        {
            var card = await RefreshAsync(candidate, cancellationToken).ConfigureAwait(false);
            RequireTrust(card);
            var credentials = AcquireCredentials(card, step);

            // §4.3 extended-card gating: the public card advertises the capability; the full
            // card is fetched only after principals are established. The fetched card is a new
            // trust object — it must pass the same fail-closed check before replacing the base.
            if (card.SupportsAuthenticatedExtendedCard is true && extendedCards is not null)
            {
                var extended = await extendedCards.FetchAsync(card, credentials, cancellationToken).ConfigureAwait(false)
                    ?? throw new NegotiationFailureException(card.Name, "extended-card", "the agent served no extended card.");
                RequireTrust(extended);
                card = extended;
            }

            return new NegotiatedCandidate(card, credentials);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception failure) when (failure is not NegotiationFailureException)
        {
            // Any other failure inside preparation excludes the candidate (§6.3): broken refresh,
            // unsatisfiable credentials, malformed cards — the orchestrator promotes the next one.
            throw new NegotiationFailureException(candidate.Name, "prepare", $"{failure.GetType().Name}: {failure.Message}");
        }
    }

    private async Task<AgentCard> RefreshAsync(AgentCard candidate, CancellationToken cancellationToken)
    {
        if (refresher is null)
        {
            return candidate;
        }

        var fresh = await refresher.ResolveAsync(new AgentCardRef(candidate.Name), cancellationToken).ConfigureAwait(false);
        return fresh ?? candidate; // a flaky refresh never deletes a trusted candidate (§6.3 quarantine rule)
    }

    private void RequireTrust(AgentCard card)
    {
        if (trust is null)
        {
            return; // explicit dev posture — production wires the anchors, as failures must be visible
        }

        if (!AgentCardTrust.Passes(card, trust.TrustAnchors, trust.RejectUnsigned))
        {
            throw new NegotiationFailureException(
                card.Name,
                "trust",
                "the card is unsigned or does not verify against the pinned trust anchors (fail closed).");
        }
    }

    private AuthCredentials? AcquireCredentials(AgentCard card, TaskStep step)
    {
        try
        {
            return broker.AcquireCredentials(card, step);
        }
        catch (Exception failure)
        {
            throw new NegotiationFailureException(card.Name, "credentials", failure.Message);
        }
    }
}

public sealed record DispatchTrustOptions(IReadOnlyList<JwsKey> TrustAnchors)
{
    public bool RejectUnsigned { get; init; } = true;
}
