namespace A2AOrch.Discovery.Config;

/// <summary>One configured card. Either inline JSON or a pre-configured card URL (spec §8.2 mechanism 3).</summary>
public sealed class ConfiguredCard
{
    /// <summary>Full Agent Card JSON — takes precedence when both are set.</summary>
    public string? Json { get; init; }

    /// <summary>Absolute http(s) URL of a card endpoint (usually the agent's well-known path).</summary>
    public string? Url { get; init; }
}

/// <summary>Configuration seed set: name → card. The trust anchor of the composition strategy (architecture §5.2).</summary>
public sealed class ConfigResolverOptions
{
    public required IReadOnlyDictionary<string, ConfiguredCard> Cards { get; init; }
}
