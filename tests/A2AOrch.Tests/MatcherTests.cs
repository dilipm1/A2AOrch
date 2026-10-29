using A2AOrch.Card;
using A2AOrch.Core;
using Xunit;

namespace A2AOrch.Tests;

/// <summary>
/// Selection policy seam (P3): hard constraints filter, policies rank — and swapping the policy
/// must yield different-but-equally-valid outcomes for the same inputs.
/// </summary>
public class MatcherTests
{
    private static AgentCard SkillAgent(
        string name,
        string skillId = "echo",
        string[]? skillTags = null,
        string[]? skillInputModes = null,
        string[]? skillOutputModes = null,
        string[]? defaultInputModes = null,
        string[]? defaultOutputModes = null,
        string protocolVersion = "1.0",
        IReadOnlyDictionary<string, SecurityScheme>? schemes = null,
        IReadOnlyList<IReadOnlyDictionary<string, IReadOnlyList<string>>>? security = null,
        AgentInterface[]? interfaces = null)
        => new()
        {
            Name = name,
            Description = name,
            Url = $"https://{name}.test/a2a",
            ProtocolVersion = protocolVersion,
            AdditionalInterfaces = interfaces ?? [],
            Skills =
            [
                new AgentSkill
                {
                    Id = skillId,
                    Name = skillId,
                    Tags = skillTags ?? [],
                    InputModes = skillInputModes,
                    OutputModes = skillOutputModes,
                },
            ],
            DefaultInputModes = defaultInputModes ?? ["text/plain"],
            DefaultOutputModes = defaultOutputModes ?? ["text/plain"],
            SecuritySchemes = schemes,
            Security = security,
        };

    private static AgentInterface Interface(string protocolVersion) =>
        new() { Url = $"https://legacy.test/a2a", ProtocolVersion = protocolVersion };

    private static TaskStep EchoStep(
        string[]? preferredTags = null,
        string? protocolVersion = null,
        string[]? inputModes = null,
        string[]? outputModes = null,
        string[]? supportedAuth = null,
        string stepId = "step-1")
        => new(stepId, "echo", preferredTags, protocolVersion, inputModes, outputModes, supportedAuth);

    // ── Filter semantics (shared, canonical) ─────────────────────────────────

    [Fact]
    public void Missing_Skill_Id_Excludes_Candidate()
    {
        var agent = SkillAgent("other-skill", skillId: "summarize");

        var matches = new TagOverlapMatcher().Select(EchoStep(), [agent]);

        Assert.Empty(matches);
    }

    [Fact]
    public async Task Skill_Level_Modes_Override_Card_Defaults()
    {
        // "strict" declares skill-level inputModes that NARROW its card default — the override
        // semantics remove text/plain even though the card default offers it.
        var strict = SkillAgent("strict", skillInputModes: ["application/json"], defaultInputModes: ["text/plain"]);
        var loose = SkillAgent("loose", skillInputModes: ["text/plain", "application/json"]);

        var matches = new TagOverlapMatcher()
            .Select(EchoStep(inputModes: ["text/plain"]), [strict, loose]);

        Assert.Single(matches);
        Assert.Equal("loose", matches[0].Card.Name);
    }

    [Fact]
    public void Protocol_Version_Matches_Card_Or_Additional_Interfaces()
    {
        var legacyOnly = SkillAgent("legacy", protocolVersion: "0.3", interfaces: [Interface("1.0")]);
        var modern = SkillAgent("modern");

        var matches = new TagOverlapMatcher()
            .Select(EchoStep(protocolVersion: "1.0"), [legacyOnly, modern]);

        Assert.Equal(2, matches.Count); // both satisfy, but through different declarations
        Assert.Contains(matches, match => match.Card.Name == "legacy");
        Assert.Contains(matches, match => match.Card.Name == "modern");
    }

    [Fact]
    public void Unsupported_Auth_Scheme_Excludes_Candidate()
    {
        var schemes = new Dictionary<string, SecurityScheme>
        {
            ["hmac"] = new SecurityScheme { Type = "mtls" },
        };
        var mtlsOnly = SkillAgent("mtls-only", schemes: schemes, security:
        [
            new Dictionary<string, IReadOnlyList<string>> { ["hmac"] = [] },
        ]);
        var open = SkillAgent("open", security: null); // no requirements

        var matches = new TagOverlapMatcher()
            .Select(EchoStep(supportedAuth: ["http", "openIdConnect"]), [mtlsOnly, open]);

        Assert.Single(matches);
        Assert.Equal("open", matches[0].Card.Name);
    }

    [Fact]
    public void Or_Listed_Schemes_Satisfy_The_Requirement()
    {
        var schemes = new Dictionary<string, SecurityScheme>
        {
            ["hmac"] = new SecurityScheme { Type = "mtls" },
            ["bearer"] = new SecurityScheme { Type = "http" },
        };
        var dual = SkillAgent("dual", schemes: schemes, security:
        [
            new Dictionary<string, IReadOnlyList<string>> { ["hmac"] = [], ["bearer"] = [] },
        ]);

        var matches = new TagOverlapMatcher()
            .Select(EchoStep(supportedAuth: ["http"]), [dual]);

        Assert.Single(matches); // "hmac" alone fails, but "bearer" satisfies — OR semantics
    }

    // ── Policy behavior (P3 swappability) ────────────────────────────────────

    [Fact]
    public void TagOverlap_Ranks_Tag_Richer_Higher_And_Tie_Breaks_By_Name()
    {
        var plain = SkillAgent("aaa-plain", skillTags: ["echo"]);
        var richer = SkillAgent("zzz-rich", skillTags: ["echo", "preferred"]);

        var matches = new TagOverlapMatcher()
            .Select(EchoStep(preferredTags: ["preferred"]), [plain, richer]);

        Assert.Equal("zzz-rich", matches[0].Card.Name); // overlap 1 > 0 beats name order
        Assert.Equal(10.0, matches[0].Score);
        AssertAnnouncesEchoForAll(matches);
    }

    [Fact]
    public void Policy_Swap_Changes_Outcome_Both_Remain_Valid()
    {
        var plain = SkillAgent("aaa-plain", skillTags: ["echo"]);
        var richer = SkillAgent("zzz-rich", skillTags: ["echo", "preferred"]);
        var step = EchoStep(preferredTags: ["preferred"]);
        var candidates = new[] { plain, richer };

        var flattered = new TagOverlapMatcher().Select(step, candidates);
        var flatted = new FlatPreferenceMatcher().Select(step, candidates);

        // Different policy = different best pick…
        Assert.NotEqual(flattered[0].Card.Name, flatted[0].Card.Name);
        // …but both are equally legitimate: every candidate advertises the required skill id
        AssertAnnouncesEchoForAll(flattered);
        AssertAnnouncesEchoForAll(flatted);
    }

    private static void AssertAnnouncesEchoForAll(IReadOnlyList<RankedCandidate> candidates)
    {
        Assert.All(candidates, candidate =>
        {
            Assert.Equal("echo", candidate.Card.Skills!.Single(skill => skill.Id == "echo").Id);
        });
    }

    // ── Registry as matcher input ────────────────────────────────────────────

    [Fact]
    public async Task Registry_List_Feeds_Matcher_Select()
    {
        var registry = new CapabilityRegistry();
        registry.Upsert("rich", SkillAgent("zzz-rich", skillTags: ["echo", "preferred"]));
        registry.Upsert("plain", SkillAgent("aaa-plain", skillTags: ["echo"]));

        var listed = await registry.ListAsync();
        var matches = new TagOverlapMatcher().Select(
            EchoStep(preferredTags: ["preferred"]), listed);

        Assert.Equal(2, matches.Count);
        Assert.Equal("zzz-rich", matches[0].Card.Name);
    }
}
