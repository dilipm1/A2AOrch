using System.Text.Json.Serialization;

namespace A2AOrch.Card;

/// <summary>Protocol-level feature flags the agent supports (spec: AgentCapabilities).</summary>
public sealed class AgentCapabilities
{
    [JsonPropertyName("streaming")]
    public bool? Streaming { get; init; }

    [JsonPropertyName("pushNotifications")]
    public bool? PushNotifications { get; init; }

    [JsonPropertyName("stateTransitionHistory")]
    public bool? StateTransitionHistory { get; init; }

    /// <summary>Opt-in protocol extensions — "advertise, never assume" (architecture §9).</summary>
    [JsonPropertyName("extensions")]
    public IReadOnlyList<AgentExtension>? Extensions { get; init; }
}
