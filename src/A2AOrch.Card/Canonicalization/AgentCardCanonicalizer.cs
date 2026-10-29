using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace A2AOrch.Card;

/// <summary>
/// Single source of truth for AgentCard ⇄ JSON (wire options) and RFC 8785 (JCS) canonicalization
/// (architecture §4.4). Signing payloads are the canonicalized card with the <c>signature</c>
/// property removed; verification reconstructs the exact same payload.
/// </summary>
/// <remarks>
/// Canonicalization is delegated to the vendored RFC 8785 reference implementation
/// (<c>Canonicalization/WebPki</c>, Apache-2.0) — never reimplement ES6 number formatting here.
/// </remarks>
public static class AgentCardCanonicalizer
{
    /// <summary>
    /// Wire options: camelCase, nulls omitted (spec cards are sparse), non-ASCII kept literal (UTF-8).
    /// </summary>
    public static JsonSerializerOptions Wire { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Serialize(AgentCard card) => JsonSerializer.Serialize(card, Wire);

    public static AgentCard Parse(string json) =>
        JsonSerializer.Deserialize<AgentCard>(json, Wire)
        ?? throw new JsonException("AgentCard JSON body was 'null'.");

    /// <summary>Card as compact JSON with the <c>signature</c> property removed — the pre-canonical signing form.</summary>
    public static string SerializeForSignature(AgentCard card)
    {
        var node = JsonSerializer.SerializeToNode(card, Wire);
        if (node is not JsonObject root)
        {
            throw new InvalidOperationException("AgentCard must serialize to a JSON object.");
        }

        root.Remove("signature");
        return root.ToJsonString(Wire);
    }

    /// <summary>Canonicalizes an arbitrary JSON text (RFC 8785).</summary>
    public static string CanonicalizeJson(string json) =>
        new Org.Webpki.JsonCanonicalizer.JsonCanonicalizer(json).GetEncodedString();

    /// <summary>The signing/verification payload of a card as canonical JSON text.</summary>
    public static string Canonicalize(AgentCard card) => CanonicalizeJson(SerializeForSignature(card));

    /// <summary>The signing/verification payload of a card as canonical UTF-8 bytes.</summary>
    public static byte[] CanonicalizeUtf8(AgentCard card) => Encoding.UTF8.GetBytes(Canonicalize(card));
}
