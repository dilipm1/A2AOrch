using A2AOrch.Card;

namespace A2AOrch.Core;

/// <summary>
/// Alternate policy: every compatible candidate is equally right — deterministic name order.
/// Exists to prove ranking is a swappable policy (P3): the orchestrator must accept both
/// outcomes as valid for the same task.
/// </summary>
public sealed class FlatPreferenceMatcher : IAgentMatcher
{
    public IReadOnlyList<RankedCandidate> Select(TaskStep step, IReadOnlyList<AgentCard> candidates) =>
        candidates
            .Select(card => (Card: card, Skill: StepCompatibility.MatchingSkill(card, step)))
            .Where(pair => pair.Skill is not null && StepCompatibility.IsCompatible(pair.Card, pair.Skill!, step))
            .Select(pair => new RankedCandidate(pair.Card, pair.Skill!, Score: 1.0))
            .OrderBy(static candidate => candidate.Card.Name, StringComparer.Ordinal)
            .ToList();
}
