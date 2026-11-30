using A2AOrch.Card;
using A2AOrch.Core;
using A2AOrch.Discovery;
using Xunit;

namespace A2AOrch.Tests;

/// <summary>A wired orchestrator rig with its transport, store and registry — recovery tests open a FRESH gate over the same journal.</summary>
internal sealed record Rig(Orchestrator Gate, StubTransport Transport, ITaskStore Store, CapabilityRegistry Registry);

/// <summary>
/// Transport stub with per-agent send answers plus queued tasks/get and tasks/cancel responses;
/// records which task ids and credentials actually crossed the port boundary.
/// </summary>
internal sealed class StubTransport(Func<AgentCard, AgentTask>? respond = null) : IA2ATransport
{
    public List<AgentCard> SendCalls { get; } = [];
    public List<(string? TaskId, AuthCredentials? Credentials)> Sent { get; } = [];
    public List<string> ObserveCalls { get; } = [];
    public List<string> CancelCalls { get; } = [];

    private readonly Queue<Func<AgentTask>> _observeResponses = new();
    private readonly Queue<Func<AgentTask>> _cancelResponses = new();

    public StubTransport Observe(params Func<AgentTask>[] responses)
    {
        foreach (var response in responses)
        {
            _observeResponses.Enqueue(response);
        }

        return this;
    }

    public StubTransport Cancel(params Func<AgentTask>[] responses)
    {
        foreach (var response in responses)
        {
            _cancelResponses.Enqueue(response);
        }

        return this;
    }

    public Task<AgentTask> SendAsync(AgentCard card, AgentMessage message, AuthCredentials? credentials = null, CancellationToken cancellationToken = default, string? taskId = null)
    {
        SendCalls.Add(card);
        Sent.Add((taskId, credentials));
        return Task.FromResult(
            respond?.Invoke(card)
            ?? throw new InvalidOperationException("No Send responder configured for the stub transport."));
    }

    public Task<AgentTask?> GetTaskAsync(AgentCard card, string taskId, AuthCredentials? credentials = null, CancellationToken cancellationToken = default)
    {
        ObserveCalls.Add(taskId);
        return Task.FromResult<AgentTask?>(
            _observeResponses.Count == 0
                ? throw new InvalidOperationException("No queued GetTask response for the stub transport.")
                : _observeResponses.Dequeue()());
    }

    public Task<AgentTask> CancelTaskAsync(AgentCard card, string taskId, AuthCredentials? credentials = null, CancellationToken cancellationToken = default)
    {
        CancelCalls.Add(taskId);
        return Task.FromResult(
            _cancelResponses.Count == 0
                ? throw new InvalidOperationException("No queued Cancel response for the stub transport.")
                : _cancelResponses.Dequeue()());
    }

    internal static AgentTask AgentTaskOf(string id, TaskState state, string? statusMessage = null, string? text = null) =>
        new(id, "ctx-1", state, statusMessage, text is null ? [] : [new TextPart(text)]);
}

/// <summary>Assembly helpers shared by Orchestrator, Recovery and Negotiator tests.</summary>
internal static class OrchestratorFixtures
{
    public static AgentCard Agent(string name) => new()
    {
        Name = name,
        Description = name,
        Url = $"https://{name}.test/a2a",
        ProtocolVersion = "1.0",
        Skills = [new AgentSkill { Id = "echo", Name = "Echo" }],
        DefaultInputModes = ["text/plain"],
        DefaultOutputModes = ["text/plain"],
    };

    public static TaskStep EchoStep() => new("step-1", "echo");

    public static Negotiator AnonymousNegotiator() => new(new NoCredentialsBroker());

    public static Rig RigOf(StubTransport transport, params AgentCard[] cards) =>
        RigOf(transport, AnonymousNegotiator(), retryPolicy: null, cards);

    public static Rig RigOf(StubTransport transport, IRetryPolicy retryPolicy, params AgentCard[] cards) =>
        RigOf(transport, AnonymousNegotiator(), retryPolicy, cards);

    public static Rig RigOf(StubTransport transport, INegotiator negotiator, params AgentCard[] cards) =>
        RigOf(transport, negotiator, retryPolicy: null, cards);

    public static Rig RigOf(StubTransport transport, INegotiator negotiator, IRetryPolicy? retryPolicy, params AgentCard[] cards)
    {
        var registry = new CapabilityRegistry();
        foreach (var card in cards)
        {
            registry.Upsert(card.Name, card);
        }

        return RigOf(registry, transport, negotiator, retryPolicy);
    }

    public static Rig RigOf(CapabilityRegistry registry, StubTransport transport, INegotiator? negotiator = null, IRetryPolicy? retryPolicy = null)
    {
        var store = new InMemoryTaskStore();
        var gate = new Orchestrator(
            new MapPlanner().Map("greet", "echo"),
            new TagOverlapMatcher(),
            registry,
            store,
            transport,
            negotiator ?? AnonymousNegotiator(),
            retryPolicy);
        return new Rig(gate, transport, store, registry);
    }

    /// <summary>A brand-new orchestrator over the SAME journal — the crash-recovery narrative (§12).</summary>
    public static Orchestrator FreshGate(Rig rig, StubTransport transport) =>
        new(
            new MapPlanner().Map("greet", "echo"),
            new TagOverlapMatcher(),
            rig.Registry,
            rig.Store,
            transport,
            AnonymousNegotiator());
}
