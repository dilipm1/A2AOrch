using A2AOrch.Card;
using A2AOrch.Discovery;

namespace A2AOrch.Core;

/// <summary>Result of one orchestration run; <see cref="Succeeded"/> is derived — every step Completed.</summary>
/// <param name="Steps">One outcome per planned step, in plan order.</param>
public sealed record OrchestrationRun(IReadOnlyList<StepOutcome> Steps)
{
    public bool Succeeded => Steps.All(static step => step.State is TaskState.Completed);
}

/// <summary>Terminal status of one planned step as the orchestrator observed it (journal-correlated by <c>StepId</c>).</summary>
public sealed record StepOutcome(string StepId, TaskState State, string? TaskId, string? Detail);

/// <summary>
/// The pipeline facade (architecture §6.1 ①–④): plan → match → negotiate → execute, journaling
/// every transition into the Task Store (P4 — the only stateful component). Candidate fallback is
/// automatic and deterministic, first rank down to last. InputRequired stops fallback: a user
/// decision point is not an agent failure, and switching agents would bypass the question. Tasks
/// in flight (Submitted/Working) are surfaced as-is; polling/resume lands in Phase 5. Cancellation
/// always propagates; every other dispatch failure is journaled and the next candidate is tried.
/// </summary>
public sealed class Orchestrator(
    IPlanner planner,
    IAgentMatcher matcher,
    IAgentCardResolver directory,
    ITaskStore taskStore,
    IA2ATransport transport,
    ISecurityBroker broker)
{
    public async Task<OrchestrationRun> RunAsync(string goal, AgentMessage message, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<TaskStep> steps;
        try
        {
            steps = planner.Plan(goal);
        }
        catch (UnplannableGoalException unplannable)
        {
            await journal(null, "(plan)", TaskState.Failed, unplannable.Message, cancellationToken).ConfigureAwait(false);
            return new OrchestrationRun([new StepOutcome("(plan)", TaskState.Failed, null, unplannable.Message)]);
        }

        var outcomes = new List<StepOutcome>(steps.Count);
        foreach (var step in steps)
        {
            outcomes.Add(await ExecuteAsync(step, message, cancellationToken).ConfigureAwait(false));
        }

        return new OrchestrationRun(outcomes);
    }

    private async Task<StepOutcome> ExecuteAsync(TaskStep step, AgentMessage message, CancellationToken cancellationToken)
    {
        var candidates = matcher.Select(step, await directory.ListAsync(cancellationToken).ConfigureAwait(false));
        if (candidates.Count == 0)
        {
            return await FailedAsync(step, "No compatible agent candidates.", cancellationToken).ConfigureAwait(false);
        }

        string? lastDetail = null;
        foreach (var candidate in candidates)
        {
            var card = candidate.Card;
            await journal(null, step.Id, TaskState.Submitted, $"Dispatch to '{card.Name}'.", cancellationToken).ConfigureAwait(false);
            try
            {
                // Negotiator seat (§6.1 ③): out-of-band credentials by declared scheme (P5);
                // card refresh + extended-card negotiation widen this seat in Phase 5. A broker
                // throw here excludes the candidate without calling its endpoint.
                var credentials = broker.AcquireCredentials(card, step);
                var task = await transport.SendAsync(card, message, credentials, cancellationToken).ConfigureAwait(false);

                var report = $"Agent '{card.Name}' reported {TaskStates.ToWire(task.State)}";
                if (task.StatusMessage is { } note)
                {
                    report += $": {note}";
                }

                await journal(task.Id, step.Id, task.State, report, cancellationToken).ConfigureAwait(false);

                if (task.State is TaskState.Completed)
                {
                    return new StepOutcome(step.Id, TaskState.Completed, task.Id, task.FirstTextArtifact ?? task.StatusMessage);
                }

                if (task.State is TaskState.InputRequired or TaskState.Submitted or TaskState.Working)
                {
                    return new StepOutcome(step.Id, task.State, task.Id, task.StatusMessage);
                }

                lastDetail = report; // Failed / Rejected / Canceled → fall through to the next candidate
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception failure)
            {
                lastDetail = $"Dispatch to '{card.Name}' failed: {failure.GetType().Name}: {failure.Message}";
                await journal(null, step.Id, TaskState.Failed, lastDetail, cancellationToken).ConfigureAwait(false);
            }
        }

        return await FailedAsync(
            step,
            $"Every candidate for step '{step.Id}' failed. Last detail: {lastDetail}",
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<StepOutcome> FailedAsync(TaskStep step, string detail, CancellationToken cancellationToken)
    {
        await journal(null, step.Id, TaskState.Failed, detail, cancellationToken).ConfigureAwait(false);
        return new StepOutcome(step.Id, TaskState.Failed, null, detail);
    }

    private Task journal(string? taskId, string stepId, TaskState state, string? detail, CancellationToken cancellationToken) =>
        taskStore.AppendAsync(new TaskEvent(taskId, stepId, state, DateTimeOffset.UtcNow, detail), cancellationToken);
}
