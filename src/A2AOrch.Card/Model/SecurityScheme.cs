using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace A2AOrch.Card;

/// <summary>
/// OpenAPI-style security scheme declaration (spec §8.5.3). Sensitive details belong in the
/// <b>authenticated extended card</b>, never in the public card nor in this model's future flows.
/// </summary>
public sealed class SecurityScheme
{
    /// <summary>OpenAPI scheme type: "apiKey" | "http" | "openIdConnect" | "oauth2" | "mtls".</summary>
    [JsonPropertyName("type")]
    public required string Type { get; init; }

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    // apiKey scheme
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("in")]
    public string? In { get; init; }

    // http scheme
    [JsonPropertyName("scheme")]
    public string? Scheme { get; init; }

    [JsonPropertyName("bearerFormat")]
    public string? BearerFormat { get; init; }

    // openIdConnect scheme
    [JsonPropertyName("openIdConnectUrl")]
    public string? OpenIdConnectUrl { get; init; }

    // oauth2 flows kept opaque for the PoC (structured flows deferred to the extended-card work in Phase 5)
    [JsonPropertyName("flows")]
    public JsonObject? Flows { get; init; }
}
