using A2AOrch.Card;

namespace A2AOrch.Core;

/// <summary>The A2A Task object (spec §6) as the orchestrator consumes it.</summary>
public sealed record AgentTask(
    string Id,
    string ContextId,
    TaskState State,
    string? StatusMessage,
    IReadOnlyList<MessagePart> Artifacts)
{
    public bool IsTerminal => State is TaskState.Completed or TaskState.Failed or TaskState.Canceled or TaskState.Rejected;

    public string? FirstTextArtifact => Artifacts.OfType<TextPart>().FirstOrDefault()?.Text;

    /// <summary>Guard rails for later phases: resumable tasks get IDs we can call back on.</summary>
    public bool IsCancelable => State is TaskState.Submitted or TaskState.Working or TaskState.InputRequired;
}

/// <summary>The transport port (architecture §11): task lifecycle through a pluggable binding. Core owns the port; bindings implement.</summary>
public interface IA2ATransport
{
    /// <summary>Spec message/send: starts a task; with <paramref name="taskId"/>, continues that task (e.g. after input-required).</summary>
    Task<AgentTask> SendAsync(
        AgentCard card,
        AgentMessage message,
        AuthCredentials? credentials = null,
        CancellationToken cancellationToken = default,
        string? taskId = null);

    Task<AgentTask?> GetTaskAsync(
        AgentCard card,
        string taskId,
        AuthCredentials? credentials = null,
        CancellationToken cancellationToken = default);

    Task<AgentTask> CancelTaskAsync(
        AgentCard card,
        string taskId,
        AuthCredentials? credentials = null,
        CancellationToken cancellationToken = default);
}
