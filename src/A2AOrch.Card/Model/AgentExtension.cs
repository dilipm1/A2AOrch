using System.Text.Json.Serialization;

namespace A2AOrch.Card;

/// <summary>Optional protocol extension declaration (spec: AgentExtension).</summary>
public sealed class AgentExtension
{
    [JsonPropertyName("uri")]
    public required string Uri { get; init; }

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("required")]
    public bool? IsRequired { get; init; }
}
