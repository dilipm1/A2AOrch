using A2AOrch.Card;
using A2AOrch.Core;
using A2AOrch.Discovery;
using A2AOrch.Discovery.WellKnown;
using Xunit;

namespace A2AOrch.Tests;

/// <summary>
/// Pipeline stage ③ (§6.1) in isolation: refresh, fail-closed verification, extended-card
/// gating with credentials, provider misbehavior. Trust code gets the happy path AND the
/// tamper/exclusion paths, per house testing rules.
/// </summary>
public class NegotiatorTests
{
    private const string Endpoint = "https://stub.test/card";

    private static AgentCard EndpointCard(
        string? version = null,
        bool extended = false,
        string url = Endpoint,
        string? description = null,
        bool secured = false) => new()
    {
        Name = "Echo Agent",
        Description = description ?? "negotiation target",
        Url = url,
        ProtocolVersion = "1.0",
        Version = version ?? "1.0.0",
        SupportsAuthenticatedExtendedCard = extended ? true : null,
        Skills = [new AgentSkill { Id = "echo", Name = "Echo" }],
        DefaultInputModes = ["text/plain"],
        DefaultOutputModes = ["text/plain"],
        SecuritySchemes = secured
            ? new Dictionary<string, SecurityScheme> { ["bearer"] = new() { Type = "http", Scheme = "bearer" } }
            : null,
        Security = secured
            ? [new Dictionary<string, IReadOnlyList<string>> { ["bearer"] = [] }]
            : null,
    };

    private static Negotiator NegotiatorOf(
        ISecurityBroker? broker = null,
        IAgentCardResolver? refresher = null,
        DispatchTrustOptions? trust = null,
        IExtendedCardClient? extendedCards = null) =>
        new(broker ?? SkillScopedBudgets.Bearer(("echo", "tok-echo")), refresher, trust, extendedCards);

    // ── fail-closed trust (§6.1 ③.2) ─────────────────────────────────────────

    [Fact]
    public async Task Unsigned_Card_Fails_Closed_When_Trust_Is_Required()
    {
        var failure = await Assert.ThrowsAsync<NegotiationFailureException>(
            () => NegotiatorOf(trust: new DispatchTrustOptions([TestKeys.Ec()])).PrepareAsync(EndpointCard(), OrchestratorFixtures.EchoStep()));

        Assert.Equal("Echo Agent", failure.Agent);
        Assert.Equal("trust", failure.Phase);
    }

    [Fact]
    public async Task Signed_Card_Prepares_And_Carries_The_Scoped_Grant()
    {
        var ec = TestKeys.Ec();
        var card = EndpointCard(secured: true); // the scoped grant only exists because the card asks for it
        AgentCardSigner.Sign(card, ec);

        var prepared = await NegotiatorOf(trust: new DispatchTrustOptions([ec])).PrepareAsync(card, OrchestratorFixtures.EchoStep());

        Assert.Same(card, prepared.Card); // verified in place — the orchestrator dispatches against it
        Assert.Equal("Bearer", prepared.Credentials?.Scheme);
        Assert.Equal("tok-echo", prepared.Credentials?.Token);
    }

    [Fact]
    public async Task Kid_Mismatch_Fails_Closed()
    {
        var card = EndpointCard();
        AgentCardSigner.Sign(card, TestKeys.Ec()); // ES256, kid test-ec-1

        var failure = await Assert.ThrowsAsync<NegotiationFailureException>(
            () => NegotiatorOf(trust: new DispatchTrustOptions([TestKeys.Hmac()])).PrepareAsync(card, OrchestratorFixtures.EchoStep()));

        Assert.Equal("trust", failure.Phase);
    }

    [Fact]
    public async Task Dev_Posture_Verifies_Nothing_When_No_Anchors_Are_Wired()
    {
        var prepared = await NegotiatorOf().PrepareAsync(EndpointCard(), OrchestratorFixtures.EchoStep()); // trust omitted on purpose

        Assert.Equal("Echo Agent", prepared.Card.Name); // unverified — only explicit for dev, like VerifyingResolver options
    }

    // ── refresh (§6.1 ③.1) ───────────────────────────────────────────────────

    [Fact]
    public async Task Refresher_Freshens_The_Candidate_Before_Preparation()
    {
        var revised = EndpointCard(version: "2.0.0");
        var refresher = new StubResolver(_ => revised);

        var prepared = await NegotiatorOf(refresher: refresher).PrepareAsync(EndpointCard(version: "1.0.0"), OrchestratorFixtures.EchoStep());

        Assert.Equal("2.0.0", prepared.Card.Version);
    }

    [Fact]
    public async Task Flaky_Refresh_Keeps_The_Trusted_Candidate()
    {
        var prepared = await NegotiatorOf(refresher: new StubResolver(_ => null))
            .PrepareAsync(EndpointCard(version: "1.0.0"), OrchestratorFixtures.EchoStep());

        Assert.Equal("1.0.0", prepared.Card.Version); // §6.3: a vanished refresh path never deletes the agent mid-run
    }

    // ── extended-card gating (§4.3, §7.3) ────────────────────────────────────

    [Fact]
    public async Task Extended_Card_Is_Fetched_Authenticated_And_Reverified()
    {
        var ec = TestKeys.Ec();
        var publicCard = EndpointCard(extended: true, secured: true); // gated: the public card declares the requirement
        AgentCardSigner.Sign(publicCard, ec);

        var full = EndpointCard(version: "2.0.0", description: "full card with sensitive endpoints", secured: true);
        AgentCardSigner.Sign(full, ec);
        var server = new StubCardServer();
        server.ServeJson(Endpoint, () => AgentCardCanonicalizer.Serialize(full));

        var prepared = await NegotiatorOf(
            trust: new DispatchTrustOptions([ec]),
            extendedCards: new GatewayExtendedCardClient(new HttpCardGateway(server)))
            .PrepareAsync(publicCard, OrchestratorFixtures.EchoStep());

        Assert.Equal("2.0.0", prepared.Card.Version); // the extended card replaces the public one for dispatch
        Assert.Equal("full card with sensitive endpoints", prepared.Card.Description);
        Assert.Equal("Bearer", prepared.Credentials?.Scheme);

        var request = Assert.Single(server.Requests);
        Assert.Equal("Bearer tok-echo", request.Authorization); // gating: authentication precedes the full card
    }

    [Fact]
    public async Task Unsigned_Extended_Card_Fails_Closed()
    {
        var ec = TestKeys.Ec();
        var publicCard = EndpointCard(extended: true);
        AgentCardSigner.Sign(publicCard, ec);

        var unsigned = EndpointCard(version: "2.0.0");
        var server = new StubCardServer();
        server.ServeJson(Endpoint, () => AgentCardCanonicalizer.Serialize(unsigned));

        var failure = await Assert.ThrowsAsync<NegotiationFailureException>(
            () => NegotiatorOf(
                trust: new DispatchTrustOptions([ec]),
                extendedCards: new GatewayExtendedCardClient(new HttpCardGateway(server)))
                .PrepareAsync(publicCard, OrchestratorFixtures.EchoStep()));

        Assert.Equal("trust", failure.Phase); // the fetched card is a new trust object
        Assert.Single(server.Requests);       // the fetch happened, then re-verification caught it
    }

    [Fact]
    public async Task Missing_Extended_Card_Fails_With_A_Usable_Phase()
    {
        var publicCard = EndpointCard(extended: true);
        var server = new StubCardServer();
        server.Serve(Endpoint, _ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));

        var failure = await Assert.ThrowsAsync<NegotiationFailureException>(
            () => NegotiatorOf(extendedCards: new GatewayExtendedCardClient(new HttpCardGateway(server)))
                .PrepareAsync(publicCard, OrchestratorFixtures.EchoStep()));

        Assert.Equal("extended-card", failure.Phase);
    }

    [Fact]
    public async Task Unsatisfiable_Broker_Wraps_As_Negotiation_Failure()
    {
        var secured = new AgentCard
        {
            Name = "Echo Agent",
            Description = "requires mtls",
            Url = Endpoint,
            ProtocolVersion = "1.0",
            Skills = [new AgentSkill { Id = "echo", Name = "Echo" }],
            DefaultInputModes = ["text/plain"],
            DefaultOutputModes = ["text/plain"],
            SecuritySchemes = new Dictionary<string, SecurityScheme> { ["hmac"] = new SecurityScheme { Type = "mtls" } },
            Security =
            [
                new Dictionary<string, IReadOnlyList<string>> { ["hmac"] = [] },
            ],
        };

        var failure = await Assert.ThrowsAsync<NegotiationFailureException>(
            () => NegotiatorOf(broker: new NoCredentialsBroker()).PrepareAsync(secured, OrchestratorFixtures.EchoStep()));

        Assert.Equal("credentials", failure.Phase);
        Assert.Contains("grants nothing", failure.Message);
    }
}
