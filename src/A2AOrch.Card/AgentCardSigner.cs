namespace A2AOrch.Card;

/// <summary>
/// Stamps a detached JWS over the canonicalized card (spec §8.4). Signing input = RFC 8785
/// canonical JSON with the <c>signature</c> property removed (see <see cref="AgentCardCanonicalizer"/>).
/// </summary>
public static class AgentCardSigner
{
    public static void Sign(AgentCard card, JwsKey key)
    {
        var jws = JwsDetached.Protect(SignaturePayload(card), key);
        card.Signature = new AgentCardSignature
        {
            Protected = jws.ProtectedHeader,
            SignatureValue = jws.Signature,
        };
    }

    internal static byte[] SignaturePayload(AgentCard card) => AgentCardCanonicalizer.CanonicalizeUtf8(card);
}
