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
/// decision point is not an agent failure, and switching agents would bypass the question (§6.2).
/// Tasks in flight (Submitted/Working) are surfaced as-is; the recovery half (observe/poll/
/// continue/cancel) lives in <see cref="Orchestrator.Recovery"/>. Cancellation always propagates;
/// dispatch failures are journaled and repeated or demoted purely by policy (P3/P6): retry budget
/// comes from <see cref="IRetryPolicy"/>, trust/credential failures exclude the candidate outright.
/// </summary>
public sealed partial class Orchestrator(
    IPlanner planner,
    IAgentMatcher matcher,
    IAgentCardResolver directory,
    ITaskStore taskStore,
    IA2ATransport transport,
    INegotiator negotiator,
    IRetryPolicy? retryPolicy = null)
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
            await journal(null, "(plan)", TaskState.Failed, unplannable.Message, agent: null, cancellationToken).ConfigureAwait(false);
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
            var attempts = retryPolicy?.MaxAttempts(step) ?? 1;
            for (var attempt = 1; attempt <= attempts; attempt++)
            {
                var card = candidate.Card;
                await journal(null, step.Id, TaskState.Submitted, $"Dispatch to '{card.Name}'.", card.Name, cancellationToken).ConfigureAwait(false);
                try
                {
                    // Negotiator seat (§6.1 ③): refresh + fail-closed trust + extended-card gating +
                    // out-of-band credentials — trust is negotiated once, never during routing (P5).
                    var negotiated = await negotiator.PrepareAsync(card, step, cancellationToken).ConfigureAwait(false);
                    var task = await transport.SendAsync(negotiated.Card, message, negotiated.Credentials, cancellationToken).ConfigureAwait(false);

                    var report = $"Agent '{negotiated.Card.Name}' reported {TaskStates.ToWire(task.State)}";
                    if (task.StatusMessage is { } note)
                    {
                        report += $": {note}";
                    }

                    await journal(
                        task.Id,
                        step.Id,
                        task.State,
                        TaskOutcomeDetail(task, report),
                        negotiated.Card.Name,
                        cancellationToken).ConfigureAwait(false);

                    if (task.State is TaskState.Completed)
                    {
                        return new StepOutcome(step.Id, TaskState.Completed, task.Id, task.FirstTextArtifact ?? task.StatusMessage);
                    }

                    if (task.State is TaskState.InputRequired or TaskState.Submitted or TaskState.Working)
                    {
                        return new StepOutcome(step.Id, task.State, task.Id, task.StatusMessage);
                    }

                    lastDetail = report; // Failed / Rejected / Canceled → retry policy or next candidate
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (NegotiationFailureException excluded)
                {
                    // §6.3: a candidate that cannot be made ready is out — no retries against the
                    // same broken trust/credential state; the next candidate is promoted.
                    lastDetail = excluded.Message;
                    await journal(null, step.Id, TaskState.Failed, lastDetail, candidate.Card.Name, cancellationToken).ConfigureAwait(false);
                    break;
                }
                catch (Exception failure)
                {
                    lastDetail = $"Dispatch to '{card.Name}' failed: {failure.GetType().Name}: {failure.Message}";
                    await journal(null, step.Id, TaskState.Failed, lastDetail, card.Name, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        return await FailedAsync(
            step,
            $"Every candidate for step '{step.Id}' failed. Last detail: {lastDetail}",
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<StepOutcome> FailedAsync(TaskStep step, string detail, CancellationToken cancellationToken)
    {
        await journal(null, step.Id, TaskState.Failed, detail, agent: null, cancellationToken).ConfigureAwait(false);
        return new StepOutcome(step.Id, TaskState.Failed, null, detail);
    }

    /// <summary>
    /// What the journal stores for a task-state transition: the portable OUTCOME detail
    /// (artifact/status text) for Completed and in-flight states — so an idempotent re-observation
    /// of a terminal anchor surfaces the same detail the live observation did — and the verbose
    /// who-reported-what report for agent-rejected outcomes, which is the audit trail. Transport
    /// failures never reach this path (they journal at the catch site).
    /// </summary>
    private static string? TaskOutcomeDetail(AgentTask task, string verboseReport) =>
        task.State is TaskState.Failed or TaskState.Rejected or TaskState.Canceled
            ? verboseReport
            : task.State is TaskState.Completed
                ? task.FirstTextArtifact ?? task.StatusMessage
                : task.StatusMessage;

    private Task journal(string? taskId, string stepId, TaskState state, string? detail, string? agent, CancellationToken cancellationToken) =>
        taskStore.AppendAsync(new TaskEvent(taskId, stepId, state, DateTimeOffset.UtcNow, detail, agent), cancellationToken);
}
