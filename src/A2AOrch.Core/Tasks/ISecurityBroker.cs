using A2AOrch.Card;

namespace A2AOrch.Core;

/// <summary>
/// The credential seam (architecture §6.1 ③): credentials resolved OUT-OF-BAND from routing,
/// least-privilege per (card, step) invocation. Cards never carry secrets (P5); tokens never
/// appear in matching. A broker that cannot satisfy a scheme must throw — returning null means
/// "no credentials are needed for this interaction", which is different and equally load-bearing:
/// null must also be granted when the card declares no security requirements (never leak tokens
/// to agents that asked for nothing).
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

/// <summary>
/// Least-privilege broker (architecture §7.2): one credential per skill scope — the narrowest
/// grant that satisfies only the skill being invoked. Open cards get null (no-leak discipline);
/// a secured card without a matching scope fails closed via throw, so the candidate is excluded
/// before any dispatch.
/// </summary>
public sealed class SkillScopedCredentialsBroker(IReadOnlyDictionary<string, AuthCredentials> tokensBySkill) : ISecurityBroker
{
    public AuthCredentials? AcquireCredentials(AgentCard card, TaskStep step)
    {
        if (card.Security is not { Count: > 0 })
        {
            return null; // open card — grant nothing, leak nothing
        }

        if (tokensBySkill.TryGetValue(step.RequiredSkillId, out var scoped))
        {
            return scoped;
        }

        throw new InvalidOperationException(
            $"Agent '{card.Name}' requires authentication but no credential scope exists for skill '{step.RequiredSkillId}'.");
    }
}

/// <summary>
/// Convenience envelope for a single-token setup: scopes the token to every skill the map was
/// built for. For several skills, build a dictionary and pass it to the constructor directly.
/// </summary>
public static class SkillScopedBudgets
{
    public static SkillScopedCredentialsBroker Bearer(params (string SkillId, string Token)[] scopes) => new(
        scopes.ToDictionary(scope => scope.SkillId, scope => new AuthCredentials("Bearer", scope.Token)));
}
