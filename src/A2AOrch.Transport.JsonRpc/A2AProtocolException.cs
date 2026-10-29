namespace A2AOrch.Transport.JsonRpc;

/// <summary>
/// A JSON-RPC 2.0 application error reported through the response's error member. Peers send
/// these with HTTP 200, so transport success (status code) and protocol failure (error member)
/// are distinct events and must never be conflated. <c>Payload</c> is the serialized snapshot of
/// the error member's data — immutable across the throw boundary.
/// </summary>
public sealed class A2AProtocolException(int code, string message, string? payload = null)
    : Exception($"A2A protocol error {code}: {message}")
{
    public int Code { get; } = code;

    public string? Payload { get; } = payload;
}
