using System.Text.Json.Serialization;

namespace A2AOrch.Card;

/// <summary>Organizations naming the card issuer (spec: AgentProvider).</summary>
public sealed class AgentProvider
{
    [JsonPropertyName("organization")]
    public required string Organization { get; init; }

    [JsonPropertyName("url")]
    public string? Url { get; init; }
}
