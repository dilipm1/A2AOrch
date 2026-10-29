namespace A2AOrch.Core;

/// <summary>
/// Seam ① of the pipeline (architecture §6.1): a goal → an ordered plan of steps. The MVP
/// strategy is a fixed goal map; an LLM-backed planner is simply another implementation of this
/// seam — everything downstream consumes steps, never strategy internals.
/// </summary>
public interface IPlanner
{
    /// <summary>Returns steps in execution order. Throws <see cref="UnplannableGoalException"/> instead of improvising.</summary>
    IReadOnlyList<TaskStep> Plan(string goal);
}

/// <summary>The strategy refuses to guess — no plan beats a wrong plan (fail loud beats fail late).</summary>
public sealed class UnplannableGoalException(string goal)
    : Exception($"No plan registered for goal '{goal}'. Add a map entry or plug in a richer planner.")
{
    public string Goal { get; } = goal;
}

/// <summary>
/// Deterministic goal→skill map. Every mapped skill id becomes exactly one step (step-1, step-2, …).
/// Keys match case-insensitively after trimming. Maps carry skill identity only — richer intent
/// modeling (tags, constraints, decomposition) arrives when a real planner replaces this one.
/// </summary>
public sealed class MapPlanner : IPlanner
{
    private readonly Dictionary<string, IReadOnlyList<string>> _map =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Registers one goal entry; a later registration for the same key replaces it.</summary>
    public MapPlanner Map(string goal, params string[] skillIds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(goal);
        if (skillIds is not { Length: > 0 })
        {
            throw new ArgumentException("Map at least one skill id per goal.", nameof(skillIds));
        }

        _map[goal.Trim()] = [.. skillIds];
        return this;
    }

    public IReadOnlyList<TaskStep> Plan(string goal)
    {
        if (string.IsNullOrWhiteSpace(goal))
        {
            throw new UnplannableGoalException(goal);
        }

        return _map.TryGetValue(goal.Trim(), out var skillIds)
            ? [.. skillIds.Select((skillId, index) => new TaskStep($"step-{index + 1}", skillId))]
            : throw new UnplannableGoalException(goal);
    }
}
