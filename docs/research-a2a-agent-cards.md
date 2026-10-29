# Research Notes — A2A Agent Card Discovery

**Source article:** DZone — *Beyond the Endpoint: How Agent Cards Enable Discovery, Interoperability, and Trust*
Published 2026-10-26 — https://dzone.com/articles/a2a-agent-card-discovery
*(Fetched via search indexing on 2026-10-29; DZone blocks direct fetches with 403.)*

---

## 1. Article's core thesis

The article is built around one gap: an endpoint address tells you *where* to send traffic, but not *what* the agent can do, *how* to talk to it, or *whether you should*. Agent Cards close that gap.

Key claims:

- An **Agent Card** is a machine-readable metadata document describing an AI agent: identity, capabilities (protocol-level), skills (specific tasks/functions), interaction modes (input/output formats), and security requirements.
- It is the agent's **self-description** — other agents, orchestrators, or platforms can understand what the agent does **without knowing what it is** and without manual integration setup.
- **Discovery is selection, not lookup:** an ecosystem can have many agents; the question is finding the *right* one for a task. Three discovery angles:
  - *Capability discovery* — does an agent have the needed skill?
  - *Compatibility discovery* — do interaction modes and protocol capabilities line up?
  - *Security-aware discovery* — understand auth requirements **before** initiating communication.
- **Synthesis of the article:** metadata (the card) is separated from card *location* (well-known URIs, registries, catalogs, config, other discovery infrastructure). This separation "is powerful: discovery mechanisms can evolve independently, while the Agent Card provides a common description of what each discovered agent offers."
- **Public vs. authenticated extended card:** the public card serves initial discovery broadly; sensitive details live behind the authenticated extended card.
- In **enterprise multi-agent environments**, cards become part of the overall discovery/interaction architecture enabling skill-based selection, secure interaction, and interoperability.

## 2. The A2A specification behind the article

From the A2A spec (§5 in v0.2.x / §8 in latest) and community docs:

### Agent Card obligations
- A2A Servers **MUST** make an Agent Card available. It is a JSON document describing the server's identity, capabilities, skills, service endpoint URL, and how clients should authenticate/interact.

### Card structure
- Identity: `name`, `description`, `provider{organization,url}`, `version`
- Endpoint: `url`, `protocolVersion`, supported interfaces (`supportedInterfaces[]{url, protocolVersion, transport}` in v1).
- `capabilities{streaming, pushNotifications, stateTransitionHistory, extensions[]}`
- `defaultInputModes` / `defaultOutputModes` (per-skill overrides allowed)
- `skills[]` — each `AgentSkill`: `id`, `name`, `description`, `tags[]`, `examples[]`, `inputModes[]`, `outputModes[]`
- `securitySchemes{}` + `security[]` (OpenAPI-style scheme definitions and requirements)
- `supportsAuthenticatedExtendedCard`

### Discovery mechanisms (3)
1. **Well-known URI** — `https://{server_domain}/.well-known/agent-card.json` (earlier drafts: `agent.json`). Recommended default; discovery reduces to "find the domain".
2. **Registries/catalogs** — curated, queryable collections (team/enterprise-level). Registry support is still an open discussion in the community.
3. **Direct configuration** — client pre-configured with the card URL or full card content. Trade-off: zero dynamic discovery; every card change means reconfiguration.

### Public vs. extended card flow (spec scenario)
1. Client fetches the public card `GET https://example.com/.well-known/agent-card.json`
2. Card indicates `supportsAuthenticatedExtendedCard: true`
3. Client authenticates and fetches the extended card with full security scheme details.

### Caching (spec §8.6)
- Servers should serve `Cache-Control: max-age` and an `ETag` (derived from card `version` or content hash).
- Clients should honor HTTP caching semantics and use conditional requests (`If-None-Match`, `If-Modified-Since`) rather than unconditional re-fetches.

### Signing (spec §8.4)
- Card signing uses canonicalization requirements (JCS-style canonical JSON) and a JWS-based signature format; clients verify before trusting.

### Security considerations
- Cards may contain sensitive info (internal URLs, etc.) — recommendations: authenticated extended cards for sensitive content, access control on card endpoints, cards distributed via registries should be secured similarly.
- Least-privilege on the server side: authorization scoped to requested skills, attempted actions, data-access policies, OAuth scopes.
- In-task authentication (secondary credentials) exists for escalated, task-scoped access.

## 3. Ecosystem observations (from related sources)

- **LangSmith Agent Server** exposes A2A v1.0 JSON-RPC binding (accepts v0.3 method names too), one card per assistant: `GET /.well-known/agent-card.json?assistant_id={assistant_id}`.
- **Azure Foundry Agent Service** serves version-specific cards (`…/agentCard/v1.0`, `…/agentCard/v0.3`) on a custom path; all A2A URLs require Microsoft Entra ID auth (no anonymous card access).
- Both confirm the spec's pattern: card advertises protocol version and capabilities/version via `capabilities.extensions[]` — *advertise-not-assume* for optional behavior.

## 4. Gaps the article leaves open (architecture opportunities)

1. Registry standardization is an open topic — an orchestrator design must treat registrys as pluggable, not protocol-fixed.
2. "Should I interact with this agent?" (trust/ranking/business policy) is explicitly out of card scope → belongs in an orchestrator policy/matcher layer.
3. Selection mechanics (scoring, fallbacks, costings) are unaddressed → open design space for the Matcher.
4. Cross-agent task decomposition/orchestration is out of A2A scope entirely → the orchestrator is our addition on top.

## Reference links

| Source | URL |
|---|---|
| DZone article | https://dzone.com/articles/a2a-agent-card-discovery |
| A2A Specification (latest) | https://a2a-protocol.org/latest/specification |
| A2A Agent Discovery guide | https://a2a-protocol.org/latest/topics/agent-discovery |
| Community docs: Agent Card | https://agent2agent.info/docs/concepts/agentcard |
| Community docs: Discovery mechanisms | https://agent2agent.info/specification/discovery |
| LangSmith A2A endpoint | https://docs.langchain.com/langsmith/server-a2a |
| Azure Foundry A2A endpoint | https://learn.microsoft.com/en-us/azure/foundry/agents/how-to/enable-agent-to-agent-endpoint |
