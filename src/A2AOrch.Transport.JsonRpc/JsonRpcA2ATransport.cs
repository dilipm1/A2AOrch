using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using A2AOrch.Card;
using A2AOrch.Core;

namespace A2AOrch.Transport.JsonRpc;

/// <summary>
/// The A2A JSON-RPC 2.0 binding (architecture §11): one binding of the <see cref="IA2ATransport"/>
/// port — message/send starts or continues a task, tasks/get polls it, tasks/cancel stops it.
/// Credentials travel as an Authorization header, out-of-band from routing (P5). Application
/// failures arrive as HTTP 200 + an error member, so the error member is checked first and any
/// non-envelope payload fails closed as a protocol error.
/// </summary>
public sealed class JsonRpcA2ATransport(HttpClient http) : IA2ATransport
{
    private long _nextId;

    public async Task<AgentTask> SendAsync(
        AgentCard card,
        AgentMessage message,
        AuthCredentials? credentials = null,
        CancellationToken cancellationToken = default,
        string? taskId = null)
    {
        var parameters = taskId is { Length: > 0 }
            ? new JsonObject
            {
                ["message"] = ToWireMessage("user", message),
                ["taskId"] = taskId,
            }
            : new JsonObject { ["message"] = ToWireMessage("user", message) };

        var result = await InvokeAsync(
            card,
            "message/send",
            parameters,
            credentials,
            cancellationToken).ConfigureAwait(false);

        return result is null
            ? throw new A2AProtocolException(-32602, "message/send returned no result.")
            : result["parts"] is JsonArray // message-only reply: a task-less conversational answer
                ? SynthesizeCompleted(result)
                : ToAgentTask(result);
    }

    public async Task<AgentTask?> GetTaskAsync(
        AgentCard card,
        string taskId,
        AuthCredentials? credentials = null,
        CancellationToken cancellationToken = default)
    {
        var result = await InvokeAsync(
            card, "tasks/get", new JsonObject { ["id"] = taskId }, credentials, cancellationToken).ConfigureAwait(false);

        return result is null ? null : ToAgentTask(result);
    }

    public async Task<AgentTask> CancelTaskAsync(
        AgentCard card,
        string taskId,
        AuthCredentials? credentials = null,
        CancellationToken cancellationToken = default)
    {
        var result = await InvokeAsync(
            card, "tasks/cancel", new JsonObject { ["id"] = taskId }, credentials, cancellationToken).ConfigureAwait(false);

        return result is null
            ? throw new A2AProtocolException(-32602, $"tasks/cancel returned no task for '{taskId}'.")
            : ToAgentTask(result);
    }

    // ── Envelope plumbing ───────────────────────────────────────────────────

    private async Task<JsonObject?> InvokeAsync(
        AgentCard card,
        string method,
        JsonObject? parameters,
        AuthCredentials? credentials,
        CancellationToken cancellationToken)
    {
        var envelopeRequest = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = Interlocked.Increment(ref _nextId),
            ["method"] = method,
        };
        if (parameters is not null)
        {
            envelopeRequest["params"] = parameters;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, card.Url)
        {
            Content = new StringContent(envelopeRequest.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        if (credentials is { } granted)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(granted.Scheme, granted.Token);
        }

        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"A2A endpoint '{card.Url}' for '{method}' returned {(int)response.StatusCode} {response.StatusCode}.",
                inner: null,
                statusCode: response.StatusCode);
        }

        var envelope = TryParseEnvelope(payload, method);
        if (envelope["error"] is JsonObject error)
        {
            throw new A2AProtocolException(
                Code(error, fallback: -32603),
                StringValue(error["message"]) ?? "Unspecified protocol error.",
                error["data"]?.ToJsonString());
        }

        return envelope["result"] as JsonObject;
        // A JSON-null result parses to an absent node → `as JsonObject` yields null → "no result".

        static int Code(JsonObject error, int fallback) =>
            error["code"] is JsonValue value && value.TryGetValue<int>(out var code) ? code : fallback;
    }

    private static JsonObject TryParseEnvelope(string payload, string method)
    {
        JsonObject? envelope;
        try
        {
            envelope = JsonNode.Parse(payload) as JsonObject;
        }
        catch (JsonException broken)
        {
            throw new A2AProtocolException(-32700, $"Response to '{method}' is not JSON: {broken.Message}");
        }

        return envelope is not null && StringValue(envelope["jsonrpc"]) is "2.0"
            ? envelope
            : throw new A2AProtocolException(
                -32700,
                $"Response to '{method}' is not a JSON-RPC 2.0 envelope: '{Preview(payload)}'.");
    }

    private static string Preview(string payload) =>
        payload.Length <= 160 ? payload : $"{payload[..160]}…";

    // ── Wire ↔ domain ───────────────────────────────────────────────────────

    private static JsonObject ToWireMessage(string role, AgentMessage message) =>
        new()
        {
            ["role"] = role,
            ["parts"] = new JsonArray(message.Parts.Select(ToWirePart).ToArray()),
        };

    private static JsonNode ToWirePart(MessagePart part) => part switch
    {
        TextPart text => new JsonObject { ["kind"] = "text", ["text"] = text.Text },
        DataPart data => new JsonObject { ["kind"] = "data", ["data"] = data.Data },
        _ => throw new NotSupportedException($"Part kind '{part.GetType().Name}' has no wire form yet."),
    };

    private static AgentTask ToAgentTask(JsonObject node)
    {
        var status = node["status"] as JsonObject;
        var wireState = StringValue(status?["state"])
            ?? throw new A2AProtocolException(
                -32602,
                $"Task '{StringValue(node["id"]) ?? "(unidentified)"}' carries no status.state.");
        if (!TaskStates.TryParse(wireState, out var state))
        {
            throw new A2AProtocolException(-32602, $"Task state '{wireState}' is not a known A2A state.");
        }

        return new AgentTask(
            StringValue(node["id"]) ?? string.Empty,
            StringValue(node["contextId"]) ?? string.Empty,
            state,
            StatusMessage(status),
            ArtifactsOf(node));
    }

    private static string? StatusMessage(JsonObject? status) =>
        status?["message"] switch
        {
            null => null,
            JsonValue literal when literal.TryGetValue<string>(out var text) => text,
            JsonObject message => ParseParts(message["parts"] as JsonArray)
                .OfType<TextPart>()
                .FirstOrDefault()?.Text,
            _ => null,
        };

    private static IReadOnlyList<MessagePart> ArtifactsOf(JsonObject node)
    {
        var parts = new List<MessagePart>();
        if (node["artifacts"] is not JsonArray artifacts)
        {
            return parts;
        }

        foreach (var artifact in artifacts.OfType<JsonObject>())
        {
            parts.AddRange(ParseParts(artifact["parts"] as JsonArray));
        }

        return parts;
    }

    private static List<MessagePart> ParseParts(JsonArray? parts)
    {
        var parsed = new List<MessagePart>();
        if (parts is null)
        {
            return parsed;
        }

        foreach (var part in parts)
        {
            if (part is not JsonObject body || StringValue(body["kind"]) is not { } kind)
            {
                continue;
            }

            switch (kind)
            {
                case "text" when StringValue(body["text"]) is { } text:
                    parsed.Add(new TextPart(text));
                    break;
                case "data" when body["data"] is { } data:
                    parsed.Add(new DataPart(data.DeepClone()));
                    break;
            }
        }

        return parsed;
    }

    private static AgentTask SynthesizeCompleted(JsonObject message) =>
        new(
            StringValue(message["messageId"]) ?? string.Empty,
            StringValue(message["contextId"]) ?? string.Empty,
            TaskState.Completed,
            StatusMessage: null,
            ParseParts(message["parts"] as JsonArray));

    private static string? StringValue(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
