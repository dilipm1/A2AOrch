namespace A2AOrch.Core;

/// <summary>A2A task lifecycle (spec §6: TaskStatus state values).</summary>
public enum TaskState
{
    Submitted,
    Working,
    InputRequired,
    Completed,
    Failed,
    Canceled,
    Rejected,
}

/// <summary>Wire⇄enum mapping for state names, per the spec's lowercase wire form.</summary>
public static class TaskStates
{
    public static bool TryParse(string? wireName, out TaskState state)
    {
        state = TaskState.Failed;
        switch (wireName?.ToLowerInvariant())
        {
            case "submitted": state = TaskState.Submitted; return true;
            case "working": state = TaskState.Working; return true;
            case "input-required": state = TaskState.InputRequired; return true;
            case "completed": state = TaskState.Completed; return true;
            case "failed": state = TaskState.Failed; return true;
            case "canceled": state = TaskState.Canceled; return true;
            case "rejected": state = TaskState.Rejected; return true;
            default: return false;
        }
    }

    public static string ToWire(TaskState state) => state switch
    {
        TaskState.Submitted => "submitted",
        TaskState.Working => "working",
        TaskState.InputRequired => "input-required",
        TaskState.Completed => "completed",
        TaskState.Failed => "failed",
        TaskState.Canceled => "canceled",
        TaskState.Rejected => "rejected",
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };
}
