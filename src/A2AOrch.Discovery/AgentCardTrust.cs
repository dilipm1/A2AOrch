using A2AOrch.Card;

namespace A2AOrch.Discovery;

/// <summary>
/// The shared fail-closed trust check (architecture §5.3): kid-pinned anchors, then detached-JWS
/// verification; unsigned, tampered, wrong-kid and malformed signatures all fail. Used by
/// <see cref="VerifyingResolver"/> at the discovery boundary AND by dispatch-time
/// re-verification (§6.1 ③.2) — one owner of the semantics, two checkpoints.
/// </summary>
public static class AgentCardTrust
{
    public static bool Passes(AgentCard card, IReadOnlyList<JwsKey> anchors, bool rejectUnsigned = true)
    {
        var signature = card.Signature;
        if (signature is null)
        {
            return !rejectUnsigned;
        }

        var kid = JwsDetached.ReadHeader(signature.Protected)?.Kid;

        foreach (var anchor in anchors)
        {
            if (anchor.Kid == kid && AgentCardVerifier.Verify(card, anchor))
            {
                return true;
            }
        }

        return false;
    }
}
