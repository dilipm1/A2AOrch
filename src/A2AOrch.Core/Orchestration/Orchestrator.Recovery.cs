using A2AOrch.Card;
using A2AOrch.Discovery;

namespace A2AOrch.Core;

/// <summary>Deterministic observation budget: polls until a terminal state, an InputRequired stop, or budget exhaustion.</summary>
public sealed record PollPolicy(int MaxPolls = 30, TimeSpan Interval = default);

public sealed partial class Orchestrator
{
    // ── Recovery (P6, §6.3 + §12): the Task Store journal is the only orchestrator state. Every
    //    recovery entry point re-anchors it — resolve the agent from the journal, re-run the full
    //    Negotiator trust handshake, observe reality at the agent — and journals whatever it saw.
    //    Journal content is a pointer, never the truth: the agent's live answer always wins.

    /// <summary>One observation of a journaled task: re-anchor → tasks/get → journal. Terminal tasks return immediately (idempotent).</summary>
    /// <remarks>Transport failures propagate — recovery errors must be visible; callers own larger budgets.</remarks>
    public async Task<StepOutcome> ObserveAsync(string taskId, TaskStep step, CancellationToken cancellationToken = default)
    {
        var anchor = await taskStore.LatestAsync(taskId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"No journaled events for task '{taskId}' — nothing to recover from.");

        if (IsTerminal(anchor.State))
        {
            return new StepOutcome(anchor.StepId, anchor.State, taskId, anchor.Detail);
        }

        var card = await ResolveAgentAsync(anchor, cancellationToken).ConfigureAwait(false);
        if (card is null)
        {
            var gone = $"Anchor agent '{anchor.Agent}' is no longer in the directory — task '{taskId}' quarantined.";
            await journal(taskId, anchor.StepId, TaskState.Failed, gone, anchor.Agent, cancellationToken).ConfigureAwait(false);
            return new StepOutcome(anchor.StepId, TaskState.Failed, taskId, gone);
        }

        try
        {
            var negotiated = await negotiator.PrepareAsync(card, step, cancellationToken).ConfigureAwait(false);
            var task = await transport.GetTaskAsync(negotiated.Card, taskId, negotiated.Credentials, cancellationToken).ConfigureAwait(false);
            if (task is null)
            {
                var vanished = $"Agent '{negotiated.Card.Name}' no longer serves task '{taskId}'.";
                await journal(taskId, anchor.StepId, TaskState.Failed, vanished, negotiated.Card.Name, cancellationToken).ConfigureAwait(false);
                return new StepOutcome(anchor.StepId, TaskState.Failed, taskId, vanished);
            }

            var report = $"Agent '{negotiated.Card.Name}' reported {TaskStates.ToWire(task.State)}";
            if (task.StatusMessage is { } note)
            {
                report += $": {note}";
            }

            await journal(task.Id, anchor.StepId, task.State, report, negotiated.Card.Name, cancellationToken).ConfigureAwait(false);
            return new StepOutcome(
                anchor.StepId,
                task.State,
                task.Id,
                task.State is TaskState.Completed ? task.FirstTextArtifact ?? task.StatusMessage : task.StatusMessage);
        }
        catch (NegotiationFailureException excluded)
        {
            var detail = $"Recovery preparation excluded the candidate: {excluded.Message}";
            await journal(taskId, anchor.StepId, TaskState.Failed, detail, card.Name, cancellationToken).ConfigureAwait(false);
            return new StepOutcome(anchor.StepId, TaskState.Failed, taskId, detail);
        }
    }

    /// <summary>
    /// Crash recovery → completion (§6.3, §12 test): polls <see cref="ObserveAsync"/> until a
    /// terminal state, an InputRequired stop (the human hook is never spun past), or the budget.
    /// </summary>
    public async Task<StepOutcome> AwaitCompletionAsync(string taskId, TaskStep step, PollPolicy? policy = null, CancellationToken cancellationToken = default)
    {
        var budget = policy ?? new PollPolicy();
        if (budget.MaxPolls < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(policy), budget.MaxPolls, "At least one poll is required.");
        }

        for (var poll = 1; ; poll++)
        {
            if (poll > 1 && budget.Interval > TimeSpan.Zero)
            {
                await Task.Delay(budget.Interval, cancellationToken).ConfigureAwait(false);
            }

            var outcome = await ObserveAsync(taskId, step, cancellationToken).ConfigureAwait(false);
            if (IsTerminal(outcome.State) || outcome.State is TaskState.InputRequired || poll >= budget.MaxPolls)
            {
                return outcome;
            }
        }
    }

    /// <summary>
    /// §6.2 resume-with-input: the task sits in InputRequired, the user answered. The answer goes
    /// to the SAME task id on the SAME agent — fallback would bypass the question that is pending.
    /// </summary>
    public async Task<StepOutcome> ContinueAsync(string taskId, TaskStep step, AgentMessage resumeMessage, CancellationToken cancellationToken = default)
    {
        var anchor = await taskStore.LatestAsync(taskId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"No journaled events for task '{taskId}' — nothing to continue.");

        if (anchor.State is not TaskState.InputRequired)
        {
            throw new InvalidOperationException(
                $"Task '{taskId}' is not awaiting input (state {anchor.State}); continuing is only defined for {TaskStates.ToWire(TaskState.InputRequired)} (§6.2).");
        }

        var card = await ResolveAgentAsync(anchor, cancellationToken).ConfigureAwait(false);
        if (card is null)
        {
            var gone = $"Anchor agent '{anchor.Agent}' is no longer in the directory — task '{taskId}' quarantined.";
            await journal(taskId, anchor.StepId, TaskState.Failed, gone, anchor.Agent, cancellationToken).ConfigureAwait(false);
            return new StepOutcome(anchor.StepId, TaskState.Failed, taskId, gone);
        }

        try
        {
            var negotiated = await negotiator.PrepareAsync(card, step, cancellationToken).ConfigureAwait(false);
            var task = await transport.SendAsync(negotiated.Card, resumeMessage, negotiated.Credentials, cancellationToken, taskId).ConfigureAwait(false);

            var report = $"Agent '{negotiated.Card.Name}' accepted continuation {TaskStates.ToWire(task.State)}";
            if (task.StatusMessage is { } note)
            {
                report += $": {note}";
            }

            await journal(task.Id, anchor.StepId, task.State, report, negotiated.Card.Name, cancellationToken).ConfigureAwait(false);
            return task.State is TaskState.Failed or TaskState.Rejected or TaskState.Canceled
                ? new StepOutcome(anchor.StepId, task.State, task.Id, task.StatusMessage ?? report)
                : new StepOutcome(anchor.StepId, task.State, task.Id, task.State is TaskState.Completed ? task.FirstTextArtifact ?? task.StatusMessage : task.StatusMessage);
        }
        catch (NegotiationFailureException excluded)
        {
            var detail = $"Continuation preparation excluded the candidate: {excluded.Message}";
            await journal(taskId, anchor.StepId, TaskState.Failed, detail, card.Name, cancellationToken).ConfigureAwait(false);
            return new StepOutcome(anchor.StepId, TaskState.Failed, taskId, detail);
        }
    }

    /// <summary>Spec tasks/cancel against a journaled task; terminal tasks surface idempotently without transport work.</summary>
    public async Task<StepOutcome> CancelAsync(string taskId, TaskStep step, CancellationToken cancellationToken = default)
    {
        var anchor = await taskStore.LatestAsync(taskId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"No journaled events for task '{taskId}' — nothing to cancel.");

        if (IsTerminal(anchor.State))
        {
            return new StepOutcome(anchor.StepId, anchor.State, taskId, anchor.Detail);
        }

        var card = await ResolveAgentAsync(anchor, cancellationToken).ConfigureAwait(false);
        if (card is null)
        {
            var gone = $"Anchor agent '{anchor.Agent}' is no longer in the directory — task '{taskId}' quarantined.";
            await journal(taskId, anchor.StepId, TaskState.Failed, gone, anchor.Agent, cancellationToken).ConfigureAwait(false);
            return new StepOutcome(anchor.StepId, TaskState.Failed, taskId, gone);
        }

        try
        {
            var negotiated = await negotiator.PrepareAsync(card, step, cancellationToken).ConfigureAwait(false);
            var task = await transport.CancelTaskAsync(negotiated.Card, taskId, negotiated.Credentials, cancellationToken).ConfigureAwait(false);

            var report = $"Cancellation acknowledged by '{negotiated.Card.Name}': {TaskStates.ToWire(task.State)}";
            if (task.StatusMessage is { } note)
            {
                report += $": {note}";
            }

            await journal(task.Id, anchor.StepId, task.State, report, negotiated.Card.Name, cancellationToken).ConfigureAwait(false);
            return new StepOutcome(anchor.StepId, task.State, task.Id, task.StatusMessage ?? report);
        }
        catch (NegotiationFailureException excluded)
        {
            var detail = $"Cancellation preparation excluded the candidate: {excluded.Message}";
            await journal(taskId, anchor.StepId, TaskState.Failed, detail, card.Name, cancellationToken).ConfigureAwait(false);
            return new StepOutcome(anchor.StepId, TaskState.Failed, taskId, detail);
        }
    }

    /// <summary>The journal anchors an agent by NAME; the directory is re-checked (an evicted agent is a recovery event, not an error).</summary>
    private async Task<AgentCard?> ResolveAgentAsync(TaskEvent anchor, CancellationToken cancellationToken)
    {
        if (anchor.Agent is not { Length: > 0 } agent)
        {
            throw new InvalidOperationException(
                $"Task '{anchor.TaskId}' journal lacks an agent anchor — it cannot be re-resolved.");
        }

        var cards = await directory.ListAsync(cancellationToken).ConfigureAwait(false);
        return cards.FirstOrDefault(card => string.Equals(card.Name, agent, StringComparison.Ordinal));
    }

    private static bool IsTerminal(TaskState state) =>
        state is TaskState.Completed or TaskState.Failed or TaskState.Canceled or TaskState.Rejected;
}
