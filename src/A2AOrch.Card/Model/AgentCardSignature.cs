using System.Text.Json.Serialization;

namespace A2AOrch.Card;

/// <summary>
/// Detached-JWS envelope stored inside the card (spec §8.4). Signing input is the
/// canonicalized card with the <c>signature</c> property removed (RFC 8785 payload).
/// </summary>
public sealed class AgentCardSignature
{
    /// <summary>Base64url-encoded JWS protected header JSON ({ "alg", "kid" }).</summary>
    [JsonPropertyName("protected")]
    public required string Protected { get; set; }

    /// <summary>Base64url-encoded signature over the detached payload.</summary>
    [JsonPropertyName("signature")]
    public required string SignatureValue { get; set; }

    [JsonPropertyName("header")]
    public IReadOnlyDictionary<string, string>? Header { get; set; }
}
