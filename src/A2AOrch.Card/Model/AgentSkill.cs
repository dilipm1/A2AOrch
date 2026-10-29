using System.Text.Json.Serialization;

namespace A2AOrch.Card;

/// <summary>
/// A capability the agent advertises — <b>the matching surface</b> the Matcher scores against (architecture §4.1, §6.1).
/// </summary>
public sealed class AgentSkill
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("tags")]
    public IReadOnlyList<string>? Tags { get; init; }

    [JsonPropertyName("examples")]
    public IReadOnlyList<string>? Examples { get; init; }

    [JsonPropertyName("inputModes")]
    public IReadOnlyList<string>? InputModes { get; init; }

    [JsonPropertyName("outputModes")]
    public IReadOnlyList<string>? OutputModes { get; init; }
}
