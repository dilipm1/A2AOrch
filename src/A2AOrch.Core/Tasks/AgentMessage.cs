namespace A2AOrch.Core;

/// <summary>User/system message handed to a transport (spec §6.4 Message). The convenience ctor wraps one text part.</summary>
public sealed record AgentMessage(IReadOnlyList<MessagePart> Parts)
{
    public AgentMessage(string text) : this([new TextPart(text)])
    {
    }

    /// <summary>Text when the message is exactly one text part; null otherwise.</summary>
    public string? SingularText =>
        Parts is [TextPart only] ? only.Text : null;
}

/// <summary>Out-of-band credentials the Negotiator resolved (architecture §6.1 ③) — never carried inside cards (P5).</summary>
public sealed record AuthCredentials(string Scheme, string Token);
