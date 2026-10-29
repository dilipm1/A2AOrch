namespace A2AOrch.Discovery;

/// <summary>
/// Location-agnostic reference to an agent card. Opaque by design (principle P1 — contract over
/// location): resolvers interpret the value in their own terms, e.g.
/// a base URL for <c>WellKnownResolver</c> or a config key for <c>ConfigResolver</c>.
/// Consumers must never parse or construct refs for another mechanism.
/// </summary>
public sealed record AgentCardRef(string Value);
