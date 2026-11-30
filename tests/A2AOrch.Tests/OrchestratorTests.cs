using A2AOrch.Card;
using A2AOrch.Core;
using Xunit;

namespace A2AOrch.Tests;

/// <summary>
/// The dispatch half of the pipeline end-to-end without sockets: journaling of every attempt,
/// deterministic candidate fallback, retry policy, the InputRequired stopping rule, unplannable
/// goals, and the least-privilege/no-leak broker discipline — against a transport that answers
/// (or throws) per named agent.
/// </summary>
/// <remarks>
/// Dispatch order relies on the matcher's deterministic name tie-break (steps carry no tag
/// preferences) so assertions stay valid under any conforming <see cref="IAgentMatcher"/> policy.
/// </remarks>
public class OrchestratorTests
{
    // ── the pipeline ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Happy_Path_Completes_And_Journals_The_Attempt()
    {
        var transport = new StubTransport(_ => StubTransport.AgentTaskOf("task-a", TaskState.Completed, text: "Ping → pong"));
        var rig = OrchestratorFixtures.RigOf(transport, OrchestratorFixtures.Agent("aaa-primary"), OrchestratorFixtures.Agent("zzz-fallback"));

        var run = await rig.Gate.RunAsync("greet", new AgentMessage("ping"));

        Assert.True(run.Succeeded);
        var outcome = Assert.Single(run.Steps);
        Assert.Equal("step-1", outcome.StepId);
        Assert.Equal(TaskState.Completed, outcome.State);
        Assert.Equal("task-a", outcome.TaskId);
        Assert.Equal("Ping → pong", outcome.Detail);
        Assert.Equal("aaa-primary", Assert.Single(transport.SendCalls).Name); // ranked candidate wins, never falls back
        Assert.Null(transport.Sent.Single().TaskId);                          // fresh dispatch, not a continuation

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
        var rig = OrchestratorFixtures.RigOf(transport, OrchestratorFixtures.Agent("aaa-primary"), OrchestratorFixtures.Agent("zzz-fallback"));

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
        var rig = OrchestratorFixtures.RigOf(transport, OrchestratorFixtures.Agent("aaa-primary"), OrchestratorFixtures.Agent("zzz-fallback"));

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
        var rig = OrchestratorFixtures.RigOf(transport, secure, OrchestratorFixtures.Agent("zzz-fallback"));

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
        var rig = OrchestratorFixtures.RigOf(transport); // empty fleet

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
        var rig = OrchestratorFixtures.RigOf(transport, OrchestratorFixtures.Agent("aaa-primary"), OrchestratorFixtures.Agent("zzz-fallback"));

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
        var rig = OrchestratorFixtures.RigOf(transport, OrchestratorFixtures.Agent("aaa-primary"), OrchestratorFixtures.Agent("zzz-fallback"));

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
        var rig = OrchestratorFixtures.RigOf(transport); // planner only knows "greet"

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
        registry.Upsert("agent", OrchestratorFixtures.Agent("aaa-primary"));
        var transport = new StubTransport(_ => StubTransport.AgentTaskOf("t-each", TaskState.Completed, text: "step done"));
        var rig = OrchestratorFixtures.RigOf(registry, transport);

        // The planner seam is swappable — this goal maps to a two-step plan (§6.1 ①).
        var twoStep = new Orchestrator(
            new MapPlanner().Map("report", "echo", "echo"),
            new TagOverlapMatcher(),
            rig.Registry,
            rig.Store,
            transport,
            OrchestratorFixtures.AnonymousNegotiator());

        var run = await twoStep.RunAsync("report", new AgentMessage("go"));

        Assert.True(run.Succeeded);
        Assert.Equal(["step-1", "step-2"], run.Steps.Select(static outcome => outcome.StepId).ToList());
        Assert.Equal(2, transport.SendCalls.Count);
        Assert.All(run.Steps, outcome => Assert.Equal(TaskState.Completed, outcome.State));
    }

    // ── retry policy (§6.3: policy-driven retry for idempotent steps) ────────

    [Fact]
    public async Task Failed_Task_Is_Retried_By_Policy_Before_Any_Fallback()
    {
        var attempt = 0;
        var transport = new StubTransport(_ => ++attempt == 1
            ? StubTransport.AgentTaskOf("t-1", TaskState.Failed, "transient blip")
            : StubTransport.AgentTaskOf("t-2", TaskState.Completed, text: "second try worked"));
        var rig = OrchestratorFixtures.RigOf(transport, new FixedRetryPolicy(2), OrchestratorFixtures.Agent("aaa-primary"));

        var run = await rig.Gate.RunAsync("greet", new AgentMessage("ping"));

        Assert.True(run.Succeeded);
        Assert.Equal("t-2", Assert.Single(run.Steps).TaskId); // no fallback agent existed
        Assert.Equal(2, transport.SendCalls.Count);           // retried the SAME candidate
        Assert.Equal(
            [TaskState.Submitted, TaskState.Failed, TaskState.Submitted, TaskState.Completed],
            (await rig.Store.StepJournalAsync("step-1")).Select(static @event => @event.State).ToList());
    }

    [Fact]
    public async Task Retry_Exhaustion_Demotes_The_Candidate()
    {
        var transport = new StubTransport(card => card.Name == "aaa-primary"
            ? StubTransport.AgentTaskOf("t-p", TaskState.Failed, "broken")
            : StubTransport.AgentTaskOf("t-f", TaskState.Completed, text: "backup worked"));
        var rig = OrchestratorFixtures.RigOf(
            transport, new FixedRetryPolicy(2), OrchestratorFixtures.Agent("aaa-primary"), OrchestratorFixtures.Agent("zzz-fallback"));

        var run = await rig.Gate.RunAsync("greet", new AgentMessage("ping"));

        Assert.True(run.Succeeded);
        Assert.Equal("t-f", Assert.Single(run.Steps).TaskId);
        Assert.Equal(["aaa-primary", "aaa-primary", "zzz-fallback"], transport.SendCalls.Select(static card => card.Name).ToList());
        Assert.Equal(
            [TaskState.Submitted, TaskState.Failed, TaskState.Submitted, TaskState.Failed, TaskState.Submitted, TaskState.Completed],
            (await rig.Store.StepJournalAsync("step-1")).Select(static @event => @event.State).ToList());
    }

    // ── trust at the negotiation door (§6.1 ③.2, P5) ─────────────────────────

    [Fact]
    public async Task Unsigned_Card_Is_Excluded_At_The_Negotiator_Door_Even_With_Retry()
    {
        var anchor = TestKeys.Ec();
        var fallback = OrchestratorFixtures.Agent("zzz-fallback");
        AgentCardSigner.Sign(fallback, anchor); // fallback is verifiable; the primary stays unsigned

        var transport = new StubTransport(_ => StubTransport.AgentTaskOf("t-m", TaskState.Completed, text: "trusted agent did it"));
        var strict = new Negotiator(
            new NoCredentialsBroker(),
            trust: new DispatchTrustOptions([anchor]));
        var rig = OrchestratorFixtures.RigOf(
            transport, strict, new FixedRetryPolicy(3), OrchestratorFixtures.Agent("aaa-primary"), fallback);

        var run = await rig.Gate.RunAsync("greet", new AgentMessage("ping"));

        Assert.True(run.Succeeded);
        Assert.Equal(["zzz-fallback"], transport.SendCalls.Select(static card => card.Name).ToList()); // retries never touched the unsigned card
        var stepJournal = await rig.Store.StepJournalAsync("step-1");
        Assert.Equal(
            [TaskState.Submitted, TaskState.Failed, TaskState.Submitted, TaskState.Completed],
            stepJournal.Select(static @event => @event.State).ToList());
        Assert.Contains("fail closed", stepJournal[1].Detail);
    }

    // ── least privilege + no-leak (§7.2) ─────────────────────────────────────

    [Fact]
    public async Task Scoped_Broker_Grants_Nothing_To_Open_Cards()
    {
        var transport = new StubTransport(_ => StubTransport.AgentTaskOf("t-open", TaskState.Completed, text: "ok"));
        var scoped = new Negotiator(SkillScopedBudgets.Bearer(("echo", "tok-echo")));
        var rig = OrchestratorFixtures.RigOf(transport, scoped, OrchestratorFixtures.Agent("aaa-open"));

        var run = await rig.Gate.RunAsync("greet", new AgentMessage("ping"));

        Assert.True(run.Succeeded);
        Assert.Null(transport.Sent.Single().Credentials); // token never leaks to agents that asked for nothing
    }

    [Fact]
    public async Task Secured_Card_Receives_The_Per_Skill_Token()
    {
        var secured = new AgentCard
        {
            Name = "aaa-secured",
            Description = "aaa-secured",
            Url = "https://secured.test/a2a",
            ProtocolVersion = "1.0",
            Skills = [new AgentSkill { Id = "echo", Name = "Echo" }],
            DefaultInputModes = ["text/plain"],
            DefaultOutputModes = ["text/plain"],
            SecuritySchemes = new Dictionary<string, SecurityScheme> { ["auth"] = new SecurityScheme { Type = "http" } },
            Security =
            [
                new Dictionary<string, IReadOnlyList<string>> { ["auth"] = [] },
            ],
        };
        var transport = new StubTransport(_ => StubTransport.AgentTaskOf("t-sec", TaskState.Completed, text: "ok"));
        var scoped = new Negotiator(SkillScopedBudgets.Bearer(("echo", "tok-echo")));
        var rig = OrchestratorFixtures.RigOf(transport, scoped, secured);

        var run = await rig.Gate.RunAsync("greet", new AgentMessage("ping"));

        Assert.True(run.Succeeded);
        var (taskId, credentials) = transport.Sent.Single();
        Assert.Null(taskId);
        Assert.Equal("Bearer", credentials?.Scheme);
        Assert.Equal("tok-echo", credentials?.Token); // the scope of exactly the skill being invoked
    }

    [Fact]
    public async Task Missing_Scope_Fails_Closed_And_Demotes_The_Candidate()
    {
        var secured = new AgentCard
        {
            Name = "aaa-secured",
            Description = "aaa-secured",
            Url = "https://secured.test/a2a",
            ProtocolVersion = "1.0",
            Skills = [new AgentSkill { Id = "echo", Name = "Echo" }],
            DefaultInputModes = ["text/plain"],
            DefaultOutputModes = ["text/plain"],
            SecuritySchemes = new Dictionary<string, SecurityScheme> { ["auth"] = new SecurityScheme { Type = "http" } },
            Security =
            [
                new Dictionary<string, IReadOnlyList<string>> { ["auth"] = [] },
            ],
        };
        var transport = new StubTransport(_ => StubTransport.AgentTaskOf("t-f", TaskState.Completed, text: "open agent helped"));
        var scoped = new Negotiator(SkillScopedBudgets.Bearer()); // no scope registered at all
        var rig = OrchestratorFixtures.RigOf(transport, scoped, secured, OrchestratorFixtures.Agent("zzz-fallback"));

        var run = await rig.Gate.RunAsync("greet", new AgentMessage("ping"));

        Assert.True(run.Succeeded);
        Assert.Equal(["zzz-fallback"], transport.SendCalls.Select(static card => card.Name).ToList());
        var stepJournal = await rig.Store.StepJournalAsync("step-1");
        Assert.Contains("no credential scope", stepJournal[1].Detail);
    }
}
