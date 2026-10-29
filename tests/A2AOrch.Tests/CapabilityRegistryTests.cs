using A2AOrch.Card;
using A2AOrch.Core;
using A2AOrch.Discovery;
using A2AOrch.Discovery.Config;
using Xunit;

namespace A2AOrch.Tests;

/// <summary>Configurable in-memory resolver for registry registration/refresh tests.</summary>
internal sealed class StubResolver(Func<AgentCardRef, AgentCard?>? lookup = null) : IAgentCardResolver
{
    public Func<AgentCardRef, AgentCard?>? Lookup => lookup;

    public Task<AgentCard?> ResolveAsync(AgentCardRef reference, CancellationToken cancellationToken = default) =>
        Task.FromResult(lookup?.Invoke(reference));

    public Task<IReadOnlyList<AgentCard>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AgentCard>>([]);
}

/// <summary>The orchestrator's semantic index (architecture §3): registration, indexing, refresh, boundary behavior.</summary>
public class CapabilityRegistryTests
{
    private static CapabilityRegistry SourceRegistry() => new(
        new ConfigResolver(new ConfigResolverOptions
        {
            Cards = new Dictionary<string, ConfiguredCard>
            {
                ["echo"] = new ConfiguredCard { Json = AgentCardCanonicalizer.Serialize(Samples.SampleCard()) },
            },
        }));

    [Fact]
    public async Task Register_Fulfills_From_Source_And_Boundary_Works()
    {
        var registry = SourceRegistry();
        await registry.RegisterAsync(new AgentCardRef("echo"));

        var resolved = await registry.ResolveAsync(new AgentCardRef("echo"));
        var listed = await registry.ListAsync();

        Assert.Equal("Echo Agent", resolved?.Name);
        Assert.Single(listed);
        Assert.Single(registry.CardsWithSkill("echo"));
        Assert.Single(registry.CardsWithTag("demo"));
    }

    [Fact]
    public async Task Register_Unknown_Ref_Throws()
    {
        var registry = new CapabilityRegistry(new StubResolver(_ => null));

        await Assert.ThrowsAsync<InvalidOperationException>(() => registry.RegisterAsync(new AgentCardRef("ghost")));
    }

    [Fact]
    public async Task Upsert_Replaces_And_Indexes_Follow()
    {
        var registry = new CapabilityRegistry();
        registry.Upsert("echo", Samples.SampleCard());
        registry.Upsert("echo", Samples.RevisedSampleCard());

        var replaced = await registry.ResolveAsync(new AgentCardRef("echo"));

        Assert.Equal("1.1.0", replaced?.Version);
        Assert.Single(registry.CardsWithTag("echo"));
    }

    [Fact]
    public async Task List_Is_Key_Ordered_Deterministic()
    {
        var registry = new CapabilityRegistry();
        registry.Upsert("zeta", Samples.SampleCard());
        registry.Upsert("alpha", Samples.RevisedSampleCard());

        var listed = await registry.ListAsync();
        var first = listed[0];

        Assert.Equal("An example agent that echoes messages. (revised)", first.Description);
        Assert.Equal(2, registry.Count);
    }

    [Fact]
    public async Task Remove_Drops_From_Indexes_Too()
    {
        var registry = new CapabilityRegistry();
        registry.Upsert("echo", Samples.SampleCard());
        Assert.True(registry.Remove("echo"));

        Assert.Equal(0, registry.Count);
        Assert.Empty(registry.CardsWithTag("echo"));
        Assert.Null(await registry.ResolveAsync(new AgentCardRef("echo")));
    }

    [Fact]
    public async Task Refresh_Replaces_When_Source_Provides_Keeps_When_Source_Null()
    {
        var revised = Samples.RevisedSampleCard();
        var source = new StubResolver(reference
            => string.Equals(reference.Value, "echo", StringComparison.Ordinal) ? revised : null);
        var registry = new CapabilityRegistry(source);
        registry.Upsert("echo", Samples.SampleCard());

        var refreshed = await registry.RefreshAsync(new AgentCardRef("echo"));
        var missing = await registry.RefreshAsync(new AgentCardRef("ghost"));

        Assert.Same(revised, refreshed); // refreshed entry is the source's fresh instance
        Assert.Same(revised, await registry.ResolveAsync(new AgentCardRef("echo")));
        Assert.Null(missing);                                   // "not found" refresh is not an error
        Assert.Equal(1, registry.Count);                        // kept the stored entry for the fail path too
    }
}
