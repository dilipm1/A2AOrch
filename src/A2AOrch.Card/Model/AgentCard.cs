using System.Text.Json.Serialization;

namespace A2AOrch.Card;

/// <summary>
/// Wire contract for the A2A Agent Card (architecture §4, A2A spec §8.5).
/// Every other component consumes this schema and nothing else about an agent.
/// Field groups: identity, endpoint, capabilities, modalities, skills, security, card-management.
/// </summary>
public sealed class AgentCard
{
    // ── Identity ────────────────────────────────────────────────────────────
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("description")]
    public required string Description { get; init; }

    [JsonPropertyName("provider")]
    public AgentProvider? Provider { get; init; }

    [JsonPropertyName("version")]
    public string Version { get; init; } = "1.0.0";

    [JsonPropertyName("documentationUrl")]
    public string? DocumentationUrl { get; init; }

    [JsonPropertyName("iconUrl")]
    public string? IconUrl { get; init; }

    // ── Endpoint ────────────────────────────────────────────────────────────
    [JsonPropertyName("url")]
    public required string Url { get; init; }

    [JsonPropertyName("protocolVersion")]
    public string ProtocolVersion { get; init; } = "1.0";

    [JsonPropertyName("preferredTransport")]
    public string? PreferredTransport { get; init; }

    [JsonPropertyName("additionalInterfaces")]
    public IReadOnlyList<AgentInterface>? AdditionalInterfaces { get; init; }

    // ── Capabilities ────────────────────────────────────────────────────────
    [JsonPropertyName("capabilities")]
    public AgentCapabilities? Capabilities { get; init; }

    // ── Modalities ──────────────────────────────────────────────────────────
    [JsonPropertyName("defaultInputModes")]
    public IReadOnlyList<string>? DefaultInputModes { get; init; }

    [JsonPropertyName("defaultOutputModes")]
    public IReadOnlyList<string>? DefaultOutputModes { get; init; }

    // ── Skills ──────────────────────────────────────────────────────────────
    [JsonPropertyName("skills")]
    public IReadOnlyList<AgentSkill>? Skills { get; init; }

    // ── Security ────────────────────────────────────────────────────────────
    [JsonPropertyName("securitySchemes")]
    public IReadOnlyDictionary<string, SecurityScheme>? SecuritySchemes { get; init; }

    [JsonPropertyName("security")]
    public IReadOnlyList<IReadOnlyDictionary<string, IReadOnlyList<string>>>? Security { get; init; }

    // ── Card management ─────────────────────────────────────────────────────
    [JsonPropertyName("supportsAuthenticatedExtendedCard")]
    public bool? SupportsAuthenticatedExtendedCard { get; init; }

    /// <summary>JWS detached signature stamped by <see cref="AgentCardSigner"/>. Excluded from signing payload.</summary>
    [JsonPropertyName("signature")]
    public AgentCardSignature? Signature { get; set; }
}
