using System.Collections.Concurrent;

namespace A2AOrch.Core;

/// <summary>One journaled transition — only the orchestrator writes state (principles P4/P6).</summary>
/// <param name="TaskId">Server-assigned A2A task id; null/blank for pre-dispatch attempt events.</param>
/// <param name="StepId">Local Planner identity (correlates even attempts without a task id).</param>
/// <param name="State">Task state after this event.</param>
/// <param name="OccurredAt">Local observation time — component clocks are not synced, by design.</param>
/// <param name="Detail">Human-auditable context (agent name, error message…).</param>
/// <param name="Agent">Structured agent identity — the recovery anchor for resume/poll/cancel (§6.3).</param>
public sealed record TaskEvent(
    string? TaskId,
    string StepId,
    TaskState State,
    DateTimeOffset OccurredAt,
    string? Detail,
    string? Agent = null);

/// <summary>The stateful center (P4/P6): journal + recovery seed. Phase 5 adds resume from the latest journal transition.</summary>
public interface ITaskStore
{
    Task AppendAsync(TaskEvent entry, CancellationToken cancellationToken = default);

    /// <summary>All events for a task id in append order. Attempt-level events (blank TaskId) live only in the step journal.</summary>
    Task<IReadOnlyList<TaskEvent>> JournalAsync(string taskId, CancellationToken cancellationToken = default);

    /// <summary>All events tied to a Planner step id, append order — attempt dispatches and candidate failures included.</summary>
    Task<IReadOnlyList<TaskEvent>> StepJournalAsync(string stepId, CancellationToken cancellationToken = default);

    Task<TaskEvent?> LatestAsync(string taskId, CancellationToken cancellationToken = default);
}

/// <summary>Two indexes (task id, step id) over one append-only journal; snapshots are taken under the owning list's lock.</summary>
public sealed class InMemoryTaskStore : ITaskStore
{
    private readonly ConcurrentDictionary<string, List<TaskEvent>> _byTaskId =
        new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, List<TaskEvent>> _byStepId =
        new(StringComparer.Ordinal);

    public Task AppendAsync(TaskEvent entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        Append(_byStepId, entry.StepId, entry);
        if (entry.TaskId is { Length: > 0 } taskId)
        {
            Append(_byTaskId, taskId, entry);
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<TaskEvent>> JournalAsync(string taskId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<TaskEvent>>(Snapshot(_byTaskId, taskId));

    public Task<IReadOnlyList<TaskEvent>> StepJournalAsync(string stepId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<TaskEvent>>(Snapshot(_byStepId, stepId));

    public Task<TaskEvent?> LatestAsync(string taskId, CancellationToken cancellationToken = default)
    {
        var journal = Snapshot(_byTaskId, taskId);
        return Task.FromResult(journal.Length == 0 ? null : journal[^1]);
    }

    private static void Append(ConcurrentDictionary<string, List<TaskEvent>> index, string key, TaskEvent entry)
    {
        var list = index.GetOrAdd(key, static _ => []);
        lock (list)
        {
            list.Add(entry);
        }
    }

    private static TaskEvent[] Snapshot(ConcurrentDictionary<string, List<TaskEvent>> index, string key) =>
        index.TryGetValue(key, out var list) ? Snapshot(list) : [];

    private static TaskEvent[] Snapshot(List<TaskEvent> list)
    {
        lock (list)
        {
            return [.. list];
        }
    }
}
