using A2AOrch.Card;

namespace A2AOrch.Tests;

/// <summary>Shared card fixtures for the contract tests.</summary>
public static class Samples
{
    /// <summary>Minimal card exactly as the A2A spec/agent2agent.info community examples show it.</summary>
    public const string MinimalSpecCardJson =
        """
        {
          "name": "ExampleAgent",
          "description": "This is a sample Agent",
          "url": "https://example.com/agent",
          "version": "1.0.0",
          "protocolVersion": "1.0",
          "capabilities": { "streaming": true, "pushNotifications": false }
        }
        """;

    public static AgentCard SampleCard() => new()
    {
        Name = "Echo Agent",
        Description = "An example agent that echoes messages.",
        Url = "https://echo.example.com/a2a",
        Provider = new AgentProvider { Organization = "A2AOrch", Url = "https://a2aorch.dev" },
        Version = "1.0.0",
        ProtocolVersion = "1.0",
        Capabilities = new AgentCapabilities { Streaming = true, PushNotifications = false },
        DefaultInputModes = ["text/plain"],
        DefaultOutputModes = ["text/plain"],
        Skills =
        [
            new AgentSkill
            {
                Id = "echo",
                Name = "Echo",
                Description = "Echo the message back.",
                Tags = ["echo", "demo"],
                Examples = ["ping"],
            },
        ],
        SupportsAuthenticatedExtendedCard = false,
    };

    /// <summary>Same shape as <see cref="SampleCard"/> with a revised description — simulates an agent bumping its card.</summary>
    public static AgentCard RevisedSampleCard() => new()
    {
        Name = "Echo Agent",
        Description = "An example agent that echoes messages. (revised)",
        Url = "https://echo.example.com/a2a",
        Provider = new AgentProvider { Organization = "A2AOrch", Url = "https://a2aorch.dev" },
        Version = "1.1.0",
        ProtocolVersion = "1.0",
        Capabilities = new AgentCapabilities { Streaming = true, PushNotifications = false },
        DefaultInputModes = ["text/plain"],
        DefaultOutputModes = ["text/plain"],
        Skills =
        [
            new AgentSkill
            {
                Id = "echo",
                Name = "Echo",
                Description = "Echo the message back.",
                Tags = ["echo", "demo"],
                Examples = ["ping"],
            },
        ],
        SupportsAuthenticatedExtendedCard = false,
    };

    /// <summary>Same content as <see cref="SampleCard"/> but tampered — used to prove signatures detect mutation.</summary>
    public static AgentCard TamperedCard() => new()
    {
        Name = "Echo Agent",
        Description = "An example agent that echoes messages... but now modified.",
        Url = "https://echo.example.com/a2a",
        Provider = new AgentProvider { Organization = "A2AOrch", Url = "https://a2aorch.dev" },
        Version = "1.0.0",
        ProtocolVersion = "1.0",
        Capabilities = new AgentCapabilities { Streaming = true, PushNotifications = false },
        DefaultInputModes = ["text/plain"],
        DefaultOutputModes = ["text/plain"],
        Skills =
        [
            new AgentSkill
            {
                Id = "echo",
                Name = "Echo",
                Description = "Echo the message back.",
                Tags = ["echo", "demo"],
                Examples = ["ping"],
            },
        ],
        SupportsAuthenticatedExtendedCard = false,
    };
}
