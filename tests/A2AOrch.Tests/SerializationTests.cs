using System.Text.Json;
using A2AOrch.Card;
using Xunit;

namespace A2AOrch.Tests;

/// <summary>AgentCard ⇄ JSON wire contract (architecture §4).</summary>
public class SerializationTests
{
    [Fact]
    public void Minimal_Spec_Card_Parses_All_Field_Groups()
    {
        var card = AgentCardCanonicalizer.Parse(Samples.MinimalSpecCardJson);

        Assert.Equal("ExampleAgent", card.Name);
        Assert.Equal("This is a sample Agent", card.Description);
        Assert.Equal("https://example.com/agent", card.Url);
        Assert.Equal("1.0", card.ProtocolVersion);
        Assert.Equal("1.0.0", card.Version);
        Assert.True(card.Capabilities?.Streaming);
        Assert.False(card.Capabilities?.PushNotifications);
        Assert.Null(card.Skills);
        Assert.Null(card.Signature);
    }

    [Fact]
    public void Round_Trip_Is_Canonical_Stable()
    {
        var card = Samples.SampleCard();
        var clone = AgentCardCanonicalizer.Parse(AgentCardCanonicalizer.Serialize(card));

        Assert.Equal(
            AgentCardCanonicalizer.Canonicalize(card),
            AgentCardCanonicalizer.Canonicalize(clone));
    }

    [Fact]
    public void Null_Properties_Are_Omitted()
    {
        var json = AgentCardCanonicalizer.Serialize(Samples.SampleCard());

        Assert.Contains("\"skills\":", json);
        Assert.Contains("\"provider\":", json);
        Assert.DoesNotContain("\"signature\":", json);
        Assert.DoesNotContain("\"documentationUrl\"", json);
        Assert.DoesNotContain("\"iconUrl\"", json);
        Assert.DoesNotContain("\"additionalInterfaces\"", json);
        Assert.DoesNotContain("\"security\"", json);   // covers securitySchemes + security
        Assert.Contains("\"streaming\":true", json);
        Assert.Contains("\"pushNotifications\":false", json); // false is meaningful, only null is omitted
    }

    [Fact]
    public void Unknown_Wire_Properties_Are_Tolerated()
    {
        // Spec evolution (architecture §9): additive minor-version fields must not break parsing.
        var withoutClosingBrace = Samples.MinimalSpecCardJson.TrimEnd()[..^1];
        var json = withoutClosingBrace + ", \"futureField\": { \"x\": 1 } }";

        var card = AgentCardCanonicalizer.Parse(json);
        Assert.Equal("ExampleAgent", card.Name);
    }
}
