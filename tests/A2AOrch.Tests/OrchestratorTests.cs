using A2AOrch.Card;
using A2AOrch.Core;
using Xunit;

namespace A2AOrch.Tests;

/// <summary>
/// The pipeline end-to-end without sockets: journaling of every attempt, deterministic candidate
/// fallback, the InputRequired stopping rule, unplannable goals — against a transport that
/// answers (or throws) per named agent.
/// </summary>
/// <remarks>
/// Dispatch order intentionally relies on the matcher's deterministic name tie-break (steps carry
/// no tag preferences here), so every assertion remains valid under <em>any</em> conforming
/// <see cref="IAgentMatcher"/> policy — tag-based ranking itself is proven in MatcherTests.
/// </remarks>
public class OrchestratorTests
{
    // ── scaffolding ──────────────────────────────────────────────────────────

    private static AgentCard Agent(string name) => new()
    {
        Name = name,
        Description = name,
        Url = $"https://{name}.test/a2a",
        ProtocolVersion = "1.0",
        Skills = [new AgentSkill { Id = "echo", Name = "Echo" }],
        DefaultInputModes = ["text/plain"],
        DefaultOutputModes = ["text/plain"],
    };

    private sealed record Rig(Orchestrator Gate, StubTransport Transport, ITaskStore Store);

    private static Rig RigOf(StubTransport transport, params AgentCard[] cards)
    {
        var registry = new CapabilityRegistry();
        foreach (var card in cards)
        {
            registry.Upsert(card.Name, card);
        }

        var store = new InMemoryTaskStore();
        var gate = new Orchestrator(
            new MapPlanner().Map("greet", "echo"),
            new TagOverlapMatcher(),
            registry,
            store,
            transport,
            new NoCredentialsBroker());
        return new Rig(gate, transport, store);
    }

    private sealed class StubTransport(Func<AgentCard, AgentTask> respond) : IA2ATransport
    {
        public List<AgentCard> SendCalls { get; } = [];

        public Task<AgentTask> SendAsync(AgentCard card, AgentMessage message, AuthCredentials? credentials = null, CancellationToken cancellationToken = default)
        {
            SendCalls.Add(card);
            return Task.FromResult(respond(card)); // exceptions here propagate as attempt failures
        }

        public Task<AgentTask?> GetTaskAsync(AgentCard card, string taskId, AuthCredentials? credentials = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("GetTaskAsync is not exercised until Phase 5 resume/polling.");

        public Task<AgentTask> CancelTaskAsync(AgentCard card, string taskId, AuthCredentials? credentials = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("CancelTaskAsync is not exercised until Phase 5 resume/polling.");

        internal static AgentTask AgentTaskOf(string id, TaskState state, string? statusMessage = null, string? text = null) =>
            new(id, "ctx-1", state, statusMessage, text is null ? [] : [new TextPart(text)]);
    }

    // ── the pipeline ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Happy_Path_Completes_And_Journals_The_Attempt()
    {
        var transport = new StubTransport(_ => StubTransport.AgentTaskOf("task-a", TaskState.Completed, text: "Ping → pong"));
        var rig = RigOf(transport, Agent("aaa-primary"), Agent("zzz-fallback"));

        var run = await rig.Gate.RunAsync("greet", new AgentMessage("ping"));

        Assert.True(run.Succeeded);
        var outcome = Assert.Single(run.Steps);
        Assert.Equal("step-1", outcome.StepId);
        Assert.Equal(TaskState.Completed, outcome.State);
        Assert.Equal("task-a", outcome.TaskId);
        Assert.Equal("Ping → pong", outcome.Detail);
        Assert.Equal("aaa-primary", Assert.Single(transport.SendCalls).Name); // ranked candidate wins, never falls back

        Assert.Equal(
            [TaskState.Submitted, TaskState.Completed],
            (await rig.Store.StepJournalAsync("step-1")).Select(static @event => @event.State).ToList());
        Assert.Equal(
            [TaskState.Completed], // the attempt-level Submitted event has no task id yet
            (await rig.Store.JournalAsync("task-a")).Select(static @event => @event.State).ToList());
    }

    [Fact]
    public async Task Failed_Task_Falls_Through_To_Next_Candidate()
    {
        var transport = new StubTransport(card => card.Name == "aaa-primary"
            ? StubTransport.AgentTaskOf("t-primary", TaskState.Failed, "overloaded")
            : StubTransport.AgentTaskOf("t-fallback", TaskState.Completed, text: "done by backup"));
        var rig = RigOf(transport, Agent("aaa-primary"), Agent("zzz-fallback"));

        var run = await rig.Gate.RunAsync("greet", new AgentMessage("ping"));

        Assert.True(run.Succeeded);
        Assert.Equal("t-fallback", Assert.Single(run.Steps).TaskId);
        Assert.Equal(["aaa-primary", "zzz-fallback"], transport.SendCalls.Select(static card => card.Name).ToList());
        var stepJournal = await rig.Store.StepJournalAsync("step-1");
        Assert.Equal(
            [TaskState.Submitted, TaskState.Failed, TaskState.Submitted, TaskState.Completed],
            stepJournal.Select(static @event => @event.State).ToList());
        Assert.Contains("overloaded", stepJournal[1].Detail);
        Assert.Equal(
            [TaskState.Failed], // the failure is filed under the primary's own task id
            (await rig.Store.JournalAsync("t-primary")).Select(static @event => @event.State).ToList());
    }

    [Fact]
    public async Task Transport_Exception_Journals_The_Attempt_And_Tries_Next_Candidate()
    {
        var transport = new StubTransport(card => card.Name == "aaa-primary"
            ? throw new InvalidOperationException("socket burnt")
            : StubTransport.AgentTaskOf("t-fallback", TaskState.Completed, text: "recovered"));
        var rig = RigOf(transport, Agent("aaa-primary"), Agent("zzz-fallback"));

        var run = await rig.Gate.RunAsync("greet", new AgentMessage("ping"));

        Assert.True(run.Succeeded);
        Assert.Equal("t-fallback", Assert.Single(run.Steps).TaskId);
        Assert.Equal(["aaa-primary", "zzz-fallback"], transport.SendCalls.Select(static card => card.Name).ToList());
        var stepJournal = await rig.Store.StepJournalAsync("step-1");
        Assert.Equal(
            [TaskState.Submitted, TaskState.Failed, TaskState.Submitted, TaskState.Completed],
            stepJournal.Select(static @event => @event.State).ToList());
        Assert.Contains("InvalidOperationException", stepJournal[1].Detail);
        Assert.Contains("aaa-primary", stepJournal[1].Detail);
    }

    [Fact]
    public async Task Broker_Rejection_Excludes_The_Candidate()
    {
        // Dispatches first by name order ("aaa-secure" < "zzz-fallback") but declares security
        // the NoCredentialsBroker cannot satisfy — the Negotiator seat excludes it, so the
        // endpoint is never called for it.
        var secure = new AgentCard
        {
            Name = "aaa-secure",
            Description = "aaa-secure",
            Url = "https://secure.test/a2a",
            ProtocolVersion = "1.0",
            Skills = [new AgentSkill { Id = "echo", Name = "Echo" }],
            DefaultInputModes = ["text/plain"],
            DefaultOutputModes = ["text/plain"],
            SecuritySchemes = new Dictionary<string, SecurityScheme> { ["hmac"] = new SecurityScheme { Type = "mtls" } },
            Security =
            [
                new Dictionary<string, IReadOnlyList<string>> { ["hmac"] = [] },
            ],
        };
        var transport = new StubTransport(_ => StubTransport.AgentTaskOf("t-fallback", TaskState.Completed, text: "backup answered"));
        var rig = RigOf(transport, secure, Agent("zzz-fallback"));

        var run = await rig.Gate.RunAsync("greet", new AgentMessage("ping"));

        Assert.True(run.Succeeded);
        Assert.Equal(["zzz-fallback"], transport.SendCalls.Select(static card => card.Name).ToList());
        var stepJournal = await rig.Store.StepJournalAsync("step-1");
        Assert.Equal(
            [TaskState.Submitted, TaskState.Failed, TaskState.Submitted, TaskState.Completed],
            stepJournal.Select(static @event => @event.State).ToList());
        Assert.Contains("grants nothing", stepJournal[1].Detail);
    }

    [Fact]
    public async Task No_Candidates_Fails_Without_Transport_Call()
    {
        var transport = new StubTransport(_ => throw new InvalidOperationException("must not be reached"));
        var rig = RigOf(transport); // empty fleet

        var run = await rig.Gate.RunAsync("greet", new AgentMessage("ping"));

        Assert.False(run.Succeeded);
        var outcome = Assert.Single(run.Steps);
        Assert.Equal(TaskState.Failed, outcome.State);
        Assert.Null(outcome.TaskId);
        Assert.Contains("No compatible agent candidates", outcome.Detail);
        Assert.Empty(transport.SendCalls);
        Assert.Equal(
            [TaskState.Failed],
            (await rig.Store.StepJournalAsync("step-1")).Select(static @event => @event.State).ToList());
    }

    [Fact]
    public async Task InputRequired_Stops_Fallback()
    {
        var transport = new StubTransport(card => card.Name == "aaa-primary"
            ? StubTransport.AgentTaskOf("t-ir", TaskState.InputRequired, "Which domain should I use?")
            : StubTransport.AgentTaskOf("t-fallback", TaskState.Completed, text: "never reached"));
        var rig = RigOf(transport, Agent("aaa-primary"), Agent("zzz-fallback"));

        var run = await rig.Gate.RunAsync("greet", new AgentMessage("ping"));

        Assert.False(run.Succeeded); // a user decision point is outstanding, not all-steps-completed
        var outcome = Assert.Single(run.Steps);
        Assert.Equal(TaskState.InputRequired, outcome.State);
        Assert.Equal("t-ir", outcome.TaskId);
        Assert.Equal("Which domain should I use?", outcome.Detail);
        Assert.Equal(["aaa-primary"], transport.SendCalls.Select(static card => card.Name).ToList());
        Assert.Equal(
            [TaskState.Submitted, TaskState.InputRequired],
            (await rig.Store.StepJournalAsync("step-1")).Select(static @event => @event.State).ToList());
    }

    [Fact]
    public async Task Working_In_Flight_Is_Surfaced_As_Is()
    {
        var transport = new StubTransport(_ => StubTransport.AgentTaskOf("t-w", TaskState.Working, "still crunching"));
        var rig = RigOf(transport, Agent("aaa-primary"), Agent("zzz-fallback"));

        var run = await rig.Gate.RunAsync("greet", new AgentMessage("ping"));

        var outcome = Assert.Single(run.Steps);
        Assert.Equal(TaskState.Working, outcome.State);
        Assert.Equal("t-w", outcome.TaskId);
        Assert.Equal("still crunching", outcome.Detail);
        Assert.Equal(["aaa-primary"], transport.SendCalls.Select(static card => card.Name).ToList()); // in-flight tasks don't fall back
        Assert.Equal(
            [TaskState.Submitted, TaskState.Working],
            (await rig.Store.StepJournalAsync("step-1")).Select(static @event => @event.State).ToList());
    }

    [Fact]
    public async Task Unplannable_Goal_Fails_The_Run()
    {
        var transport = new StubTransport(_ => throw new InvalidOperationException("must not be reached"));
        var rig = RigOf(transport); // planner only knows "greet"

        var run = await rig.Gate.RunAsync("traverse the graph", new AgentMessage("go"));

        Assert.False(run.Succeeded);
        var outcome = Assert.Single(run.Steps);
        Assert.Equal("(plan)", outcome.StepId);
        Assert.Equal(TaskState.Failed, outcome.State);
        Assert.Contains("No plan registered", outcome.Detail);
        Assert.Empty(transport.SendCalls);
        Assert.Equal(
            [TaskState.Failed],
            (await rig.Store.StepJournalAsync("(plan)")).Select(static @event => @event.State).ToList());
    }

    [Fact]
    public async Task Multi_Step_Plans_Run_Each_Step_In_Order()
    {
        var registry = new CapabilityRegistry();
        registry.Upsert("agent", Agent("aaa-primary"));
        var store = new InMemoryTaskStore();
        var transport = new StubTransport(_ => StubTransport.AgentTaskOf("t-each", TaskState.Completed, text: "step done"));
        var gate = new Orchestrator(
            new MapPlanner().Map("report", "echo", "echo"),
            new TagOverlapMatcher(),
            registry,
            store,
            transport,
            new NoCredentialsBroker());

        var run = await gate.RunAsync("report", new AgentMessage("go"));

        Assert.True(run.Succeeded);
        Assert.Equal(["step-1", "step-2"], run.Steps.Select(static outcome => outcome.StepId).ToList());
        Assert.Equal(2, transport.SendCalls.Count);
        Assert.All(run.Steps, outcome => Assert.Equal(TaskState.Completed, outcome.State));
    }
}
