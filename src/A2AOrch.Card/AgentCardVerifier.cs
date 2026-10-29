using System.Text.Json;

namespace A2AOrch.Card;

/// <summary>
/// Verifies a signed Agent Card against a known key. Fail-closed: missing, malformed,
/// tampered, or wrong-key signatures all return false (never trust a card by ambient state).
/// </summary>
public static class AgentCardVerifier
{
    public static bool Verify(AgentCard card, JwsKey key)
    {
        var signature = card.Signature;
        if (signature is null)
        {
            return false;
        }

        try
        {
            return JwsDetached.Validate(
                AgentCardSigner.SignaturePayload(card),
                signature.Protected,
                signature.SignatureValue,
                key);
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return false;
        }
    }
}
