using A2AOrch.Core;
using Xunit;

namespace A2AOrch.Tests;

/// <summary>
/// The recovery half (architecture §6.2/§6.3, §12): the Task Store journal is the only state —
/// fresh orchestrators resume, poll, continue and cancel journaled tasks, re-running the trust
/// handshake instead of trusting the pointer.
/// </summary>
public class RecoveryTests
{
    private const string Agent = "aaa-primary";

    private static async Task<(Rig Rig, string TaskId)> WorkingRun(StubTransport dispatch)
    {
        var rig = OrchestratorFixtures.RigOf(dispatch, OrchestratorFixtures.Agent(Agent));
        var run = await rig.Gate.RunAsync("greet", new AgentMessage("ping"));
        var outcome = Assert.Single(run.Steps);
        Assert.Equal(TaskState.Working, outcome.State);
        return (rig, outcome.TaskId!);
    }

    private static async Task<(Rig Rig, string TaskId)> InputRequiredRun(StubTransport dispatch)
    {
        var rig = OrchestratorFixtures.RigOf(dispatch, OrchestratorFixtures.Agent(Agent));
        var run = await rig.Gate.RunAsync("greet", new AgentMessage("ping"));
        var outcome = Assert.Single(run.Steps);
        Assert.Equal(TaskState.InputRequired, outcome.State);
        return (rig, outcome.TaskId!);
    }

    // ── observe / poll (crash recovery → completion, §6.3 + §12) ─────────────

    [Fact]
    public async Task Unknown_Task_Cannot_Be_Observed()
    {
        var rig = OrchestratorFixtures.RigOf(new StubTransport(), OrchestratorFixtures.Agent(Agent));

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => rig.Gate.ObserveAsync("ghost-task", OrchestratorFixtures.EchoStep()));

        Assert.Contains("No journaled events", failure.Message);
        Assert.Empty(rig.Transport.ObserveCalls);
    }

    [Fact]
    public async Task Terminal_Task_Is_Observed_Idempotently_Without_Transport()
    {
        var transport = new StubTransport(_ => StubTransport.AgentTaskOf("t-done", TaskState.Completed, text: "all done"));
        var rig = OrchestratorFixtures.RigOf(transport, OrchestratorFixtures.Agent(Agent));
        await rig.Gate.RunAsync("greet", new AgentMessage("ping")); // journaled Completed

        var outcome = await rig.Gate.ObserveAsync("t-done", OrchestratorFixtures.EchoStep());

        Assert.Equal(TaskState.Completed, outcome.State);
        Assert.Equal("all done", outcome.Detail);
        Assert.Empty(transport.ObserveCalls); // reached again after the journal says terminal
    }

    [Fact]
    public async Task Fresh_Orchestrator_Recovers_A_Journaled_Task_To_Completion()
    {
        var dispatch = new StubTransport(_ => StubTransport.AgentTaskOf("t-r", TaskState.Working, "grinding"));
        var (rig, taskId) = await WorkingRun(dispatch); // "crash" happens after this returns

        var observeTransport = new StubTransport()
            .Observe(
                () => StubTransport.AgentTaskOf(taskId, TaskState.Working, "grinding"),
                () => StubTransport.AgentTaskOf(taskId, TaskState.Completed, text: "recovered before crash"));
        var recovered = OrchestratorFixtures.FreshGate(rig, observeTransport);

        var outcome = await recovered.AwaitCompletionAsync(taskId, OrchestratorFixtures.EchoStep());

        Assert.Equal(TaskState.Completed, outcome.State);
        Assert.Equal(taskId, outcome.TaskId);
        Assert.Equal("recovered before crash", outcome.Detail);
        Assert.Equal([taskId, taskId], observeTransport.ObserveCalls); // two observations, no more

        var journal = await rig.Store.JournalAsync(taskId);
        Assert.Equal(
            [TaskState.Working, TaskState.Working, TaskState.Completed], // dispatch answer + both observations
            journal.Select(static @event => @event.State).ToList());
        Assert.All(journal, @event => Assert.Equal(Agent, @event.Agent)); // recovery is anchored, not agent-agnostic
    }

    [Fact]
    public async Task Poll_Budget_Exhaustion_Surfaces_The_Last_Observation()
    {
        var dispatch = new StubTransport(_ => StubTransport.AgentTaskOf("t-p", TaskState.Working, "grinding"));
        var (rig, taskId) = await WorkingRun(dispatch);

        var observeTransport = new StubTransport()
            .Observe(
                () => StubTransport.AgentTaskOf(taskId, TaskState.Working, "grinding"),
                () => StubTransport.AgentTaskOf(taskId, TaskState.Working, "grinding"),
                () => StubTransport.AgentTaskOf(taskId, TaskState.Working, "grinding"));
        var recovered = OrchestratorFixtures.FreshGate(rig, observeTransport);

        var outcome = await recovered.AwaitCompletionAsync(taskId, OrchestratorFixtures.EchoStep(), new PollPolicy(MaxPolls: 3));

        Assert.Equal(TaskState.Working, outcome.State); // in-flight stays observable, not fabricated terminal
        Assert.Equal(3, observeTransport.ObserveCalls.Count);
    }

    [Fact]
    public async Task AwaitCompletion_Stops_At_InputRequired()
    {
        var dispatch = new StubTransport(_ => StubTransport.AgentTaskOf("t-ir", TaskState.InputRequired, "Which domain?"));
        var (rig, taskId) = await InputRequiredRun(dispatch);

        var observeTransport = new StubTransport()
            .Observe(() => StubTransport.AgentTaskOf(taskId, TaskState.InputRequired, "Which domain?"));
        var recovered = OrchestratorFixtures.FreshGate(rig, observeTransport);

        var outcome = await recovered.AwaitCompletionAsync(taskId, OrchestratorFixtures.EchoStep(), new PollPolicy(MaxPolls: 5));

        Assert.Equal(TaskState.InputRequired, outcome.State);
        Assert.Single(observeTransport.ObserveCalls); // §6.2: the human hook is never spun past
    }

    [Fact]
    public async Task Agent_Gone_From_Directory_Quarantines_The_Task()
    {
        var dispatch = new StubTransport(_ => StubTransport.AgentTaskOf("t-g", TaskState.Working, "grinding"));
        var (rig, taskId) = await WorkingRun(dispatch);
        rig.Registry.Remove(Agent); // "aaa-primary" vanished before recovery — registry keys upsert by name

        var observeTransport = new StubTransport();
        var recovered = OrchestratorFixtures.FreshGate(rig, observeTransport);

        var outcome = await recovered.ObserveAsync(taskId, OrchestratorFixtures.EchoStep());

        Assert.Equal(TaskState.Failed, outcome.State);
        Assert.Contains("quarantined", outcome.Detail);
        Assert.Empty(observeTransport.ObserveCalls); // never called a vanished agent

        var journal = await rig.Store.JournalAsync(taskId);
        Assert.Equal(
            [TaskState.Working, TaskState.Failed],
            journal.Select(static @event => @event.State).ToList());
    }

    // ── continue (§6.2 resume-with-input) ────────────────────────────────────

    [Fact]
    public async Task Continuation_With_Input_Completes_On_The_Same_Task()
    {
        var dispatch = new StubTransport(_ => StubTransport.AgentTaskOf("t-ir", TaskState.InputRequired, "Which domain?"));
        var (rig, taskId) = await InputRequiredRun(dispatch);

        var continueTransport = new StubTransport(_ => StubTransport.AgentTaskOf(taskId, TaskState.Completed, text: "got your answer"));
        var recovered = OrchestratorFixtures.FreshGate(rig, continueTransport);

        var outcome = await recovered.ContinueAsync(taskId, OrchestratorFixtures.EchoStep(), new AgentMessage("example.test"));

        Assert.Equal(TaskState.Completed, outcome.State);
        Assert.Equal("got your answer", outcome.Detail);
        Assert.Single(continueTransport.SendCalls); // the anchor agent, not a fresh dispatch
        Assert.Equal(taskId, continueTransport.Sent.Single().TaskId); // continuation pins the task id

        var journal = await rig.Store.JournalAsync(taskId);
        Assert.Equal(
            [TaskState.InputRequired, TaskState.Completed],
            journal.Select(static @event => @event.State).ToList());
    }

    [Fact]
    public async Task Continuation_Requires_An_InputRequired_Anchor()
    {
        var dispatch = new StubTransport(_ => StubTransport.AgentTaskOf("t-w", TaskState.Working, "grinding"));
        var (rig, taskId) = await WorkingRun(dispatch);

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => rig.Gate.ContinueAsync(taskId, OrchestratorFixtures.EchoStep(), new AgentMessage("late answer")));

        Assert.Contains("is not awaiting input", failure.Message);
        Assert.Single(rig.Transport.SendCalls); // exactly the original dispatch — no continuation crossed the port
    }

    // ── cancel (spec tasks/cancel) ───────────────────────────────────────────

    [Fact]
    public async Task Cancel_Journals_And_Surfaces_The_Agent_Acknowledgement()
    {
        var dispatch = new StubTransport(_ => StubTransport.AgentTaskOf("t-w", TaskState.Working, "grinding"));
        var (rig, taskId) = await WorkingRun(dispatch);

        var cancelTransport = new StubTransport()
            .Cancel(() => StubTransport.AgentTaskOf(taskId, TaskState.Canceled, "revoked by user"));
        var recovered = OrchestratorFixtures.FreshGate(rig, cancelTransport);

        var outcome = await recovered.CancelAsync(taskId, OrchestratorFixtures.EchoStep());

        Assert.Equal(TaskState.Canceled, outcome.State);
        Assert.Equal("revoked by user", outcome.Detail);
        Assert.Equal([taskId], cancelTransport.CancelCalls);

        var journal = await rig.Store.JournalAsync(taskId);
        Assert.Equal(
            [TaskState.Working, TaskState.Canceled],
            journal.Select(static @event => @event.State).ToList());
    }

    [Fact]
    public async Task Cancel_Unknown_Task_Throws()
    {
        var rig = OrchestratorFixtures.RigOf(new StubTransport(), OrchestratorFixtures.Agent(Agent));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => rig.Gate.CancelAsync("ghost-task", OrchestratorFixtures.EchoStep()));
    }

    [Fact]
    public async Task Cancel_Terminal_Task_Is_Idempotent()
    {
        var transport = new StubTransport(_ => StubTransport.AgentTaskOf("t-done", TaskState.Completed, text: "finished"));
        var rig = OrchestratorFixtures.RigOf(transport, OrchestratorFixtures.Agent(Agent));
        await rig.Gate.RunAsync("greet", new AgentMessage("ping"));

        var outcome = await rig.Gate.CancelAsync("t-done", OrchestratorFixtures.EchoStep());

        Assert.Equal(TaskState.Completed, outcome.State); // stays Completed — cancel cannot rewrite history
        Assert.Empty(transport.CancelCalls);
    }
}
