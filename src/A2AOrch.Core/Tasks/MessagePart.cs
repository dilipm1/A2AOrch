using System.Text.Json.Nodes;

namespace A2AOrch.Core;

/// <summary>Spec §6.4 Message parts — today text and data; file parts land with attachments (Phase 5+).</summary>
public abstract record MessagePart;

public sealed record TextPart(string Text) : MessagePart;

public sealed record DataPart(JsonNode Data) : MessagePart;
