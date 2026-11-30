using A2AOrch.Core;
using Xunit;

namespace A2AOrch.Tests;

/// <summary>The stateful center (P4/P6): two indexes over one append-only journal.</summary>
public class TaskStoreTests
{
    private static TaskEvent Event(string? taskId, string stepId, TaskState state) =>
        new(taskId, stepId, state, DateTimeOffset.UtcNow, null);

    [Fact]
    public async Task Attempt_Events_Are_Step_Level_Only()
    {
        var store = new InMemoryTaskStore();
        await store.AppendAsync(Event(null, "step-1", TaskState.Submitted));
        await store.AppendAsync(Event(null, "step-1", TaskState.Failed));

        Assert.Empty(await store.JournalAsync("any-task-id"));
        Assert.Equal(
            [TaskState.Submitted, TaskState.Failed],
            (await store.StepJournalAsync("step-1")).Select(static @event => @event.State).ToList());
    }

    [Fact]
    public async Task Task_Events_Index_Under_Both_Keys()
    {
        var store = new InMemoryTaskStore();
        await store.AppendAsync(Event("task-9", "step-1", TaskState.Submitted));
        await store.AppendAsync(Event("task-9", "step-1", TaskState.Completed));

        Assert.Equal(
            [TaskState.Submitted, TaskState.Completed],
            (await store.JournalAsync("task-9")).Select(static @event => @event.State).ToList());
        Assert.Equal(
            [TaskState.Submitted, TaskState.Completed],
            (await store.StepJournalAsync("step-1")).Select(static @event => @event.State).ToList());
        Assert.All(await store.JournalAsync("task-9"), @event => Assert.Equal("task-9", @event.TaskId));
    }

    [Fact]
    public async Task Latest_Yields_Last_Event_Or_Null()
    {
        var store = new InMemoryTaskStore();
        await store.AppendAsync(Event("task-1", "step-1", TaskState.Submitted));
        await store.AppendAsync(Event("task-1", "step-1", TaskState.Completed));

        var latest = await store.LatestAsync("task-1");
        Assert.Equal(TaskState.Completed, latest?.State);
        Assert.Equal("task-1", latest?.TaskId);
        Assert.Null(await store.LatestAsync("ghost"));
    }

    [Fact]
    public async Task Unknown_Ids_Return_Empty_Journals()
    {
        var store = new InMemoryTaskStore();

        Assert.Empty(await store.JournalAsync("ghost"));
        Assert.Empty(await store.StepJournalAsync("ghost"));
    }

    [Fact]
    public async Task Blank_Task_Ids_Stay_Attempt_Level()
    {
        var store = new InMemoryTaskStore();
        await store.AppendAsync(Event("", "step-2", TaskState.Working));

        Assert.Empty(await store.JournalAsync(""));
        Assert.Equal(
            [TaskState.Working],
            (await store.StepJournalAsync("step-2")).Select(static @event => @event.State).ToList());
    }

    [Fact]
    public async Task Agent_Anchor_Is_Persisted_With_The_Event()
    {
        var store = new InMemoryTaskStore();
        await store.AppendAsync(new TaskEvent("task-7", "step-1", TaskState.Working, DateTimeOffset.UtcNow, "grinding", "agent-a"));

        var anchor = await store.LatestAsync("task-7");
        Assert.Equal("agent-a", anchor?.Agent); // the recovery pointer (§6.3)
        var attempt = new TaskEvent(null, "step-1", TaskState.Submitted, DateTimeOffset.UtcNow, null);
        Assert.Null(attempt.Agent); // pre-dispatch events default to no anchor
    }

    [Fact]
    public async Task Parallel_Appends_Arrive_Complete()
    {
        var store = new InMemoryTaskStore();
        const int tasks = 10;
        const int perTask = 50;
        var taskIds = Enumerable.Range(0, tasks).Select(static id => $"task-{id}").ToArray();

        await Parallel.ForEachAsync(taskIds, async (taskId, _) =>
        {
            for (var i = 0; i < perTask; i++)
            {
                await store.AppendAsync(Event(taskId, "step-parallel", TaskState.Working));
            }
        });

        foreach (var taskId in taskIds)
        {
            var journal = await store.JournalAsync(taskId);
            Assert.Equal(Enumerable.Repeat(TaskState.Working, perTask), journal.Select(static @event => @event.State));
        }

        var stepJournal = await store.StepJournalAsync("step-parallel");
        Assert.Equal(Enumerable.Repeat(TaskState.Working, tasks * perTask), stepJournal.Select(static @event => @event.State));
    }
}
