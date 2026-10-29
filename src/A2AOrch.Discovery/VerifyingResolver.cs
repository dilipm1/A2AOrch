using A2AOrch.Card;

namespace A2AOrch.Discovery;

/// <summary>Trust policy for the verifying decorator (architecture §5.3: fail-closed discovery).</summary>
public sealed class VerifyingResolverOptions
{
    /// <summary>Pinned keys — a card verifies only against an anchor matching its kid (and alg, via JwsKey).</summary>
    public required IReadOnlyList<JwsKey> TrustAnchors { get; init; }

    /// <summary>Default true: unsigned cards fail closed (architecture P5). false is for dev environments only.</summary>
    public bool RejectUnsigned { get; init; } = true;
}

/// <summary>
/// Composable trust decorator (architecture §5): verifies cards against pinned trust anchors
/// before releasing them from ANY wrapped mechanism. Excluded cards behave as if undiscovered —
/// signed-but-tampered or wrong-kid candidates never leak past discovery.
/// </summary>
public sealed class VerifyingResolver(IAgentCardResolver inner, VerifyingResolverOptions options) : IAgentCardResolver
{
    public async Task<AgentCard?> ResolveAsync(AgentCardRef reference, CancellationToken cancellationToken = default)
    {
        var card = await inner.ResolveAsync(reference, cancellationToken).ConfigureAwait(false);
        if (card is null)
        {
            return null;
        }

        return PassesTrust(card) ? card : null;
    }

    public async Task<IReadOnlyList<AgentCard>> ListAsync(CancellationToken cancellationToken = default)
    {
        var candidates = await inner.ListAsync(cancellationToken).ConfigureAwait(false);
        var passing = new List<AgentCard>(candidates.Count);
        foreach (var candidate in candidates)
        {
            if (PassesTrust(candidate))
            {
                passing.Add(candidate);
            }
        }

        return passing;
    }

    private bool PassesTrust(AgentCard card)
    {
        var signature = card.Signature;
        if (signature is null)
        {
            return !options.RejectUnsigned;
        }

        var kid = JwsDetached.ReadHeader(signature.Protected)?.Kid;

        foreach (var anchor in options.TrustAnchors)
        {
            if (anchor.Kid == kid && AgentCardVerifier.Verify(card, anchor))
            {
                return true;
            }
        }

        return false;
    }
}
