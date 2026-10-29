using System.Text.Json.Serialization;

namespace A2AOrch.Card;

/// <summary>One protocol binding the agent supports (spec §8.3: supported-interfaces declaration).</summary>
public sealed class AgentInterface
{
    [JsonPropertyName("url")]
    public required string Url { get; init; }

    /// <summary>Transport binding id, e.g. "HTTP+JSONRPC" / "GRPC".</summary>
    [JsonPropertyName("transport")]
    public string? Transport { get; init; }

    [JsonPropertyName("protocolVersion")]
    public string? ProtocolVersion { get; init; }
}
