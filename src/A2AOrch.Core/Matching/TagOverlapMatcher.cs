using A2AOrch.Card;

namespace A2AOrch.Core;

/// <summary>
/// Default policy: rank by how many of the step's preferred tags the matched skill carries,
/// ties broken deterministically by card name. Deliberately naive — the point of the seam is
/// that scoring lives here, swappable, not in the orchestrator.
/// </summary>
public sealed class TagOverlapMatcher : IAgentMatcher
{
    public IReadOnlyList<RankedCandidate> Select(TaskStep step, IReadOnlyList<AgentCard> candidates)
    {
        var ranked = new List<RankedCandidate>(candidates.Count);
        foreach (var card in candidates)
        {
            var skill = StepCompatibility.MatchingSkill(card, step);
            if (skill is null || !StepCompatibility.IsCompatible(card, skill, step))
            {
                continue;
            }

            var overlap = skill.Tags is { Count: > 0 } && step.PreferredTags is { Count: > 0 }
                ? skill.Tags.Count(tag => step.PreferredTags.Any(wanted =>
                      StringComparer.OrdinalIgnoreCase.Equals(wanted, tag)))
                : 0;

            ranked.Add(new RankedCandidate(card, skill, overlap * 10.0));
        }

        return ranked
            .OrderByDescending(static candidate => candidate.Score)
            .ThenBy(static candidate => candidate.Card.Name, StringComparer.Ordinal)
            .ToList();
    }
}
