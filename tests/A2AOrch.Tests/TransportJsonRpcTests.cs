using System.Text.Json.Nodes;
using A2AOrch.Card;
using A2AOrch.Core;
using A2AOrch.Transport.JsonRpc;
using Xunit;

namespace A2AOrch.Tests;

/// <summary>
/// The A2A JSON-RPC binding against the in-memory stub (no sockets): envelope shape,
/// Authorization header, wire↔task parsing, error-member failure, and the message-only result.
/// </summary>
public class TransportJsonRpcTests
{
    private const string Endpoint = "https://stub.test/a2a";

    private static AgentCard EndpointCard() => new()
    {
        Name = "Echo Agent",
        Description = "Transport binding target.",
        Url = Endpoint,
        ProtocolVersion = "1.0",
        Skills = [new AgentSkill { Id = "echo", Name = "Echo" }],
        DefaultInputModes = ["text/plain"],
        DefaultOutputModes = ["text/plain"],
    };

    private static JsonRpcA2ATransport TransportOf(StubCardServer server) => new(new HttpClient(server));

    // ── task continuation (spec params.taskId) ───────────────────────────────

    [Fact]
    public async Task Send_Continues_A_Journaled_Task_With_TaskId_In_Params()
    {
        var server = new StubCardServer();
        server.ServeJson(Endpoint, () => """{"jsonrpc":"2.0","id":14,"result":{"id":"t-ir","contextId":"c-ir","status":{"state":"completed"},"artifacts":[{"name":"reply","parts":[{"kind":"text","text":"got your answer"}]}]}}""");

        var task = await TransportOf(server).SendAsync(
            EndpointCard(), new AgentMessage("example.test"), taskId: "t-ir");

        Assert.Equal(TaskState.Completed, task.State);
        Assert.Equal("got your answer", task.FirstTextArtifact);
        Assert.Contains("\"taskId\":\"t-ir\"", Assert.Single(server.Requests).Body);
    }

    // ── message/send ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Send_Parses_Completed_Task_And_Posts_Envelope()
    {
        var server = new StubCardServer();
        server.ServeJson(Endpoint, () => """{"jsonrpc":"2.0","id":9,"result":{"id":"task-1","contextId":"ctx-1","status":{"state":"completed"},"artifacts":[{"artifactId":"a-1","name":"reply","parts":[{"kind":"text","text":"Hello back!"}]}]}}""");

        var task = await TransportOf(server).SendAsync(EndpointCard(), new AgentMessage("hello"));

        Assert.Equal("task-1", task.Id);
        Assert.Equal("ctx-1", task.ContextId);
        Assert.Equal(TaskState.Completed, task.State);
        Assert.Equal("Hello back!", task.FirstTextArtifact);
        Assert.Null(task.StatusMessage);
        Assert.True(task.IsTerminal);

        var request = Assert.Single(server.Requests);
        Assert.Equal(Endpoint, request.Url);
        Assert.Null(request.Authorization);
        Assert.Contains("\"method\":\"message/send\"", request.Body);
        Assert.Contains("\"parts\":[{\"kind\":\"text\",\"text\":\"hello\"}]", request.Body);
    }

    [Fact]
    public async Task Send_Carries_Authorization_When_Credentials_Are_Supplied()
    {
        var server = new StubCardServer();
        server.ServeJson(Endpoint, () => """{"jsonrpc":"2.0","id":3,"result":{"id":"tx","contextId":"cx","status":{"state":"completed"}}}""");

        var task = await TransportOf(server).SendAsync(
            EndpointCard(), new AgentMessage("hi"), new AuthCredentials("Bearer", "tok-42"));

        Assert.True(task.IsTerminal);
        Assert.Equal("Bearer tok-42", Assert.Single(server.Requests).Authorization);
    }

    [Fact]
    public async Task Send_Maps_InputRequired_Task_With_Status_Message()
    {
        var server = new StubCardServer();
        server.ServeJson(Endpoint, () => """{"jsonrpc":"2.0","id":4,"result":{"id":"t-2","contextId":"c-2","status":{"state":"input-required","message":{"role":"agent","parts":[{"kind":"text","text":"Which domain should I use?"}]}}}}""");

        var task = await TransportOf(server).SendAsync(EndpointCard(), new AgentMessage("go"));

        Assert.Equal(TaskState.InputRequired, task.State);
        Assert.Equal("Which domain should I use?", task.StatusMessage);
        Assert.False(task.IsTerminal);
        Assert.True(task.IsCancelable);
    }

    [Fact]
    public async Task Send_Carries_Data_Parts_Both_Ways()
    {
        var server = new StubCardServer();
        server.ServeJson(Endpoint, () => """{"jsonrpc":"2.0","id":5,"result":{"id":"t-3","contextId":"c-3","status":{"state":"completed"},"artifacts":[{"name":"facts","parts":[{"kind":"data","data":{"answer":42}}]}]}}""");

        var sent = new AgentMessage([new DataPart(JsonNode.Parse("""{"question":"answer"}""")!)]);
        var task = await TransportOf(server).SendAsync(EndpointCard(), sent);

        var data = Assert.IsType<DataPart>(Assert.Single(task.Artifacts));
        Assert.Equal(42, data.Data["answer"]!.GetValue<int>());
        Assert.Null(task.FirstTextArtifact);
        Assert.Contains("\"kind\":\"data\",\"data\":{\"question\":\"answer\"}", Assert.Single(server.Requests).Body);
    }

    [Fact]
    public async Task Send_Message_Only_Result_Synthesizes_Completed_Task()
    {
        var server = new StubCardServer();
        server.ServeJson(Endpoint, () => """{"jsonrpc":"2.0","id":6,"result":{"role":"agent","messageId":"m-1","contextId":"c-m","parts":[{"kind":"text","text":"Plain conversational reply."}]}}""");

        var task = await TransportOf(server).SendAsync(EndpointCard(), new AgentMessage("ping"));

        Assert.Equal(TaskState.Completed, task.State);
        Assert.Equal("m-1", task.Id);
        Assert.Equal("c-m", task.ContextId);
        Assert.Equal("Plain conversational reply.", task.FirstTextArtifact);
        Assert.Null(task.StatusMessage);
    }

    [Fact]
    public async Task Send_Error_Member_Throws_Protocol_Exception()
    {
        var server = new StubCardServer();
        server.ServeJson(Endpoint, () => """{"jsonrpc":"2.0","id":8,"error":{"code":-32000,"message":"Agent is busy.","data":{"retrySeconds":30}}}""");

        var failure = await Assert.ThrowsAsync<A2AProtocolException>(
            () => TransportOf(server).SendAsync(EndpointCard(), new AgentMessage("ping")));

        Assert.Equal(-32000, failure.Code);
        Assert.StartsWith("A2A protocol error -32000: Agent is busy", failure.Message);
        Assert.Contains("retrySeconds", failure.Payload);
        Assert.True(Assert.Single(server.Requests).Url == Endpoint); // HTTP was 200 regardless
    }

    [Fact]
    public async Task Send_Unknown_State_Is_A_Protocol_Error()
    {
        var server = new StubCardServer();
        server.ServeJson(Endpoint, () => """{"jsonrpc":"2.0","id":11,"result":{"id":"t-8","contextId":"c-8","status":{"state":"purple"}}}""");

        var failure = await Assert.ThrowsAsync<A2AProtocolException>(
            () => TransportOf(server).SendAsync(EndpointCard(), new AgentMessage("ping")));

        Assert.Equal(-32602, failure.Code);
        Assert.Contains("'purple'", failure.Message);
    }

    [Fact]
    public async Task Send_Non_Envelope_Response_Fails_Closed()
    {
        var server = new StubCardServer();
        server.ServeJson(Endpoint, () => "{}"); // valid JSON, but jsonrpc member missing

        var failure = await Assert.ThrowsAsync<A2AProtocolException>(
            () => TransportOf(server).SendAsync(EndpointCard(), new AgentMessage("ping")));

        Assert.Equal(-32700, failure.Code);
    }

    [Fact]
    public async Task Send_Http_Level_Failure_Throws_Http_Exception()
    {
        var server = new StubCardServer();
        server.Serve(Endpoint, _ => new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable));

        await Assert.ThrowsAsync<HttpRequestException>(
            () => TransportOf(server).SendAsync(EndpointCard(), new AgentMessage("ping")));
    }

    // ── tasks/get + tasks/cancel ─────────────────────────────────────────────

    [Fact]
    public async Task GetTask_Parses_Working_State_And_Wire_Carries_Method()
    {
        var server = new StubCardServer();
        server.ServeJson(Endpoint, () => """{"jsonrpc":"2.0","id":2,"result":{"id":"t-9","contextId":"c-9","status":{"state":"working"}}}""");

        var task = await TransportOf(server).GetTaskAsync(EndpointCard(), "t-9");

        Assert.NotNull(task);
        Assert.Equal("t-9", task.Id);
        Assert.Equal(TaskState.Working, task.State);
        Assert.False(task.IsTerminal);
        var request = Assert.Single(server.Requests);
        Assert.Contains("\"method\":\"tasks/get\"", request.Body);
        Assert.Contains("\"id\":\"t-9\"", request.Body);
    }

    [Fact]
    public async Task GetTask_Null_Result_Returns_No_Task()
    {
        var server = new StubCardServer();
        server.ServeJson(Endpoint, () => """{"jsonrpc":"2.0","id":12,"result":null}""");

        Assert.Null(await TransportOf(server).GetTaskAsync(EndpointCard(), "ghost"));
    }

    [Fact]
    public async Task CancelTask_Parses_Canceled_State()
    {
        var server = new StubCardServer();
        server.ServeJson(Endpoint, () => """{"jsonrpc":"2.0","id":13,"result":{"id":"t-5","contextId":"c-5","status":{"state":"canceled"}}}""");

        var task = await TransportOf(server).CancelTaskAsync(EndpointCard(), "t-5");

        Assert.Equal(TaskState.Canceled, task.State);
        Assert.True(task.IsTerminal);
        Assert.Contains("\"method\":\"tasks/cancel\"", Assert.Single(server.Requests).Body);
    }
}
