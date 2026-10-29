using A2AOrch.Card;

namespace A2AOrch.Core;

/// <summary>One viable agent for a step, ranked by the active policy. Primary = first; the tail is fallback capacity.</summary>
public sealed record RankedCandidate(AgentCard Card, AgentSkill Skill, double Score);

/// <summary>
/// The selection policy seam (architecture §6.1 ②, principle P3). Compatibility is shared
/// semantics (<see cref="StepCompatibility"/>); scoring and ordering are pure policy and must
/// be swappable via configuration without touching orchestrator code.
/// </summary>
public interface IAgentMatcher
{
    /// <summary>Returns every compatible candidate, best-first. Never returns incompatible ones.</summary>
    IReadOnlyList<RankedCandidate> Select(TaskStep step, IReadOnlyList<AgentCard> candidates);
}
