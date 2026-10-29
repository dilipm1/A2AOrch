using A2AOrch.Card;

namespace A2AOrch.Core;

/// <summary>
/// The credential seam (architecture §6.1 ③): credentials resolved OUT-OF-BAND from routing,
/// least-privilege per (card, step) invocation. Cards never carry secrets (P5); tokens never
/// appear in matching. A broker that cannot satisfy a scheme must throw — returning null means
/// "no credentials are needed for this interaction", which is different.
/// </summary>
public interface ISecurityBroker
{
    AuthCredentials? AcquireCredentials(AgentCard card, TaskStep step);
}

/// <summary>Granted when declarations say nothing is required (card without security requirements).</summary>
public sealed class NoCredentialsBroker : ISecurityBroker
{
    public AuthCredentials? AcquireCredentials(AgentCard card, TaskStep step)
    {
        if (card.Security is { Count: > 0 })
        {
            throw new InvalidOperationException(
                $"Agent '{card.Name}' declares security requirements but this broker grants nothing.");
        }

        return null;
    }
}

/// <summary>Phase 4 stub: one static bearer token. Phase 5 broadens to per-step least privilege.</summary>
public sealed class StaticBearerCredentialsBroker(string token) : ISecurityBroker
{
    public AuthCredentials AcquireCredentials(AgentCard card, TaskStep step) => new("Bearer", token);
}
