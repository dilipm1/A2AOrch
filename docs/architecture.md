# Generic Reference Architecture: A2A Agent Cards + Orchestrator

**Status:** Reference design · **Date:** 2026-10-29 · **Protocol basis:** A2A (Agent2Agent) spec v1.x, informed by DZone *"Beyond the Endpoint: How Agent Cards Enable Discovery, Interoperability, and Trust"*

---

## 1. Purpose and Scope

A platform-independent reference architecture for a **multi-agent system** in which:

- Autonomously operated **Agents** advertise themselves via a standard, machine-readable **Agent Card**
- An **Orchestrator** discovers agents, selects the right one per task, negotiates trust, and drives task execution
- Card format, discovery mechanism, selection policy, and transport are **independent lifecycle components** that can evolve separately

**Non-goals:** agent-internal implementation (framework choice, model access), standardizing proprietary/private discovery APIs (per spec, left open), and specific LLM prompting strategies.

---

## 2. Design Principles

Derived from the article's central thesis — *the card describes **what** an agent offers; discovery determines **where** it lives; the orchestrator decides **how** and **whether** to interact*:

| # | Principle | Consequence |
|---|---|---|
| P1 | **Contract over location** | Everything depends on the `AgentCard` schema; nothing depends on *where* a card was found |
| P2 | **Mechanism = plugin** | Well-known URI, registry, and config are interchangeable behind one resolver interface |
| P3 | **Selection = policy, not code** | Matching/scoring is an injected strategy, not if-else logic in the orchestrator |
| P4 | **State only at the center** | The orchestrator is the only stateful component; cards are data, resolvers/matchers/transport are stateless plugins |
| P5 | **Trust is negotiated, then assumed** | Security/auth resolved once per binding (Negotiator), never interleaved with routing |
| P6 | **Fail stepwise, compensate centrally** | Every task step is resumable/rollbackable via the Task Store |

---

## 3. Component View

```
  User / Upstream System
          │ goal
          ▼
┌──────────────────────────────────────────────────────────────────┐
│                           ORCHESTRATOR                           │
│                                                                  │
│  ┌──────────┐   ┌──────────┐   ┌───────────┐   ┌─────────────┐  │
│  │ Planner  │──▶│ Matcher  │──▶│Negotiator │──▶│  Executor   │  │
│  │ (goal→   │   │ (step→   │   │ (auth +   │   │ (task life- │  │
│  │  steps)  │   │  agent)  │   │  card     │   │  cycle)     │  │
│  └──────────┘   └────┬─────┘   │  refresh) │   └──────┬──────┘  │
│                      │         └───────────┘          │         │
│              ┌───────▼────────┐              ┌────────▼───────┐ │
│              │ Capability     │              │ IA2ATransport  │ │ ──▶ Agent A (A2A server)
│              │ Registry       │              │ (JSON-RPC /    │ │ ──▶ Agent B
│              │ (card index)   │              │  gRPC/REST)    │ │ ──▶ Agent C
│              └────────────────┘              └────────────────┘ │
│                                                                  │
│  ┌──────────────────────┐  ┌──────────────────────────────────┐ │
│  │ Task Store (journal, │  │ Security Broker (creds, scopes,  │ │
│  │  state, artifacts)   │  │  signature verify, key trust)    │ │
│  └──────────────────────┘  └──────────────────────────────────┘ │
└───────────────▲────────────────────────────▲─────────────────────┘
                │ agent-card.json            │ send/observe/cancel
                │                            │
┌───────────────┴────────────────────────────┴───────────────────┐
│                   DISCOVERY LAYER (pluggable)                  │
│   ┌──────────────────┐  ┌──────────────────┐  ┌──────────────┐  │
│   │ WellKnownResolver│  │ RegistryResolver │  │ConfigResolver│  │
│   │ /.well-known/    │  │ curated catalog  │  │ static card  │  │
│   │ agent-card.json  │  │ (DB / API)       │  │ URL/content  │  │
│   └──────────────────┘  └──────────────────┘  └──────────────┘  │
└────────────────────────────────────────────────────────────────┘
                    ▲
                    │ publishes
        ┌───────────┴──────────────────────────────────┐
        │                AGENTS (A2A servers)          │
        │  card endpoint + task endpoints + authN/Z    │
        └──────────────────────────────────────────────┘
```

---

## 4. The Agent Card Contract

The single stable schema. Every other component consumes `AgentCard` and nothing else about an agent.

### 4.1 Field groups (aligned with A2A spec §8.5)

| Group | Fields | Purpose |
|---|---|---|
| **Identity** | `name`, `description`, `provider{organization,url}`, `version`, `documentationUrl`, `iconUrl` | Who this is; human-readable context |
| **Endpoint** | `url`, `protocolVersion`, `supportedInterfaces[]{url, protocolVersion, transport}` | Where and at which protocol revision to talk |
| **Capabilities** | `capabilities{streaming, pushNotifications, stateTransitionHistory, extensions[]}` | Protocol-level feature flags |
| **Modalities** | `defaultInputModes`, `defaultOutputModes` (+ per-skill overrides) | MIME-type compatibility |
| **Skills** | `skills[]{id, name, description, tags[], examples[], inputModes[], outputModes[]}` | *The matching surface* — what the agent can do |
| **Security** | `securitySchemes{}`, `security[]` (OpenAPI-style) | How to authenticate before interacting |
| **Card mgmt** | `supportsAuthenticatedExtendedCard`, `signature{protected, unprotected}` | Public/extended card split; integrity |

### 4.2 Mandatory properties

- **Resolvable:** every field is self-describing; no out-of-band knowledge required to interpret a card.
- **Incomplete by design:** the card answers *can this agent do X and how do I start?* — NOT *should I use it?* Trust, ranking, and business policy live in the orchestrator (the article's "beyond the endpoint").
- **Immutable per version:** card content changes ⇒ new `version`. Consumers may cache aggressively against that promise.

### 4.3 Public vs. extended cards

- **Public card** (anonymous fetch): identity, endpoint, coarse capabilities, *security scheme names only* — safe distribution-level info.
- **Extended card** (authenticated fetch): full `securitySchemes` details, internal URLs, fine-grained skills. The public card sets `supportsAuthenticatedExtendedCard: true` and the Negotiator fetches it *after* authenticating. This is the spec-endorsed way to keep sensitive info out of the open card.

### 4.4 Integrity and caching (spec-aligned)

- Cards are served with `Cache-Control: max-age` and an `ETag` derived from `version`/content hash; consumers revalidate with `If-None-Match` — never unconditional re-fetch.
- Signing: the card is canonicalized (JCS / RFC 8785) and signed with a detached JWS signature. Verification is a **decorator on the resolver**, so every discovery mechanism gets it automatically.

---

## 5. Discovery Layer

One interface, three swappable implementations. The orchestrator asks *"give me cards"* — never *"query this URL"* or *"call this registry."*

```
interface IAgentCardResolver:
    resolve(ref: CardRef) -> AgentCard          # exact lookup (refresh path)
    list(scope) -> AgentCard[]                  # population query (matching input)

# Decorators (compose with any resolver):
VerifyingResolver(resolver, trustAnchors)       # fail-closed signature check (§5.3)
# Caching: WellKnownResolver embeds the client-side HTTP cache — HttpCardGateway +
# ICardCache honor Cache-Control/ETag with conditional revalidation (spec §8.6),
# per the guidance that caching is *client* behavior, not a resolver decorator.
# E.g. InMemoryCardCache; entries are HTTP-cache state, not a semantic registry.
```

### 5.1 The three standard mechanisms (spec §8.2)

| Resolver | How it works | Best for | Trade-offs |
|---|---|---|---|
| **Well-known** | `GET https://{domain}/.well-known/agent-card.json` after DNS/URL knowledge | Decentralized, cross-org, crawler-friendly | Assumes you already know the domain; no ranking; discovery collapses to "find the domain" |
| **Registry / catalog** | Curated, queryable collection (`query={skill, tags, security-capability}`) | Enterprise, teams, governance, ranking-with-policy | Central point of control and failure; freshness depends on registry sync |
| **Direct config** | Card URL or card content pre-placed in configuration | Deterministic, air-gapped, minimal dependencies | Zero dynamic discovery; every change is a reconfiguration (the anti-pattern the article warns about) |

### 5.2 Composition strategy (recommended)

Use **all three simultaneously** with a precedence order:

1. **Config** provides trusted seeds (pinning, bootstrapping).
2. **Registry** is the primary population source for matching.
3. **Well-known** is the *authoritative refresh* path — when a registry entry's ETag goes stale, re-fetch from the agent's own `.well-known` to confirm.

This preserves decentralization while giving the enterprise a curated index — and matches the article's claim that "discovery mechanisms can evolve independently while the card remains the common description."

### 5.3 Security-aware discovery

Discovery is the *first* security checkpoint, not a neutral listing step:

- Cards are filtered by **authenticatable security schemes** before matching — you cannot select an agent whose auth you cannot satisfy.
- Internal URLs in cards are served only via authenticated extended cards; public cards carry sanitized data.
- A tampered or unsigned card fails closed: excluded from the registry.

---

## 6. Orchestrator Internals

### 6.1 Pipeline (the five stages)

**① Planner** — turns a goal into `Step[]`.

```
Step { id, requiredSkill{id, tags, inputSchema, outputSchema},
       constraints{maxLatency, maxCost, locality}, dependsOn[] }
```

Pluggable: deterministic workflow for known domains, LLM/MCP-style decomposition for open-ended goals. The Planner only emits *requirements*; it never names agents (that's the Matcher's job).

**② Matcher** (selection = policy; principle P3)

```
interface IAgentMatcher:
    select(step, candidates) -> RankedCandidate[]

Filter (hard constraints)          → must support required skill id/tags,
                                     modality compatibility,
                                     protocol version,
                                     authenticatable security scheme
Score (soft ranking, weights in config):
  skillRelevance      (tag/semantic match on card.skills)
  observedPerformance (latency/success rate from telemetry)
  cost / load / locality
  trustLevel          (signature age, source trust anchor)
Output: rank-ordered candidates → primary + N fallbacks
```

**③ Negotiator** — converts a *selected agent* into a *ready-to-call agent*:

```
1. Get card (Capability Registry → refresh via resolver if stale + ETag)
2. Verify signature against trust anchor          # fail closed
3. If extended card needed → authenticate → fetch extended card
4. Resolve credentials via Security Broker (no card ever holds secrets)
5. Protocol/modality handshake (per supportedInterfaces)
```

**④ Executor** — drives the A2A task lifecycle through `IA2ATransport`:

```
interface IA2ATransport:
    send(task, message)        # message/send
    stream(task, message)      # message/stream (SSE)
    status(taskRef)            # tasks/get
    cancel(taskRef)            # tasks/cancel
```

**⑤ Task Store** — the orchestrator's only stateful component: step journal, artifacts, idempotency keys (retry-safe), audit trail, cross-agent correlation IDs for tracing.

### 6.2 Task state machine (per spec Task object)

```
            send
  ┌─────▶ submitted ──▶ working ──┬──▶ completed (terminal)
  │                      │       │
  │                      │       ├──▶ input-required ──(resume/input)──▶ working
  │  cancel ─────────────┤       │
  │                      │       ├──▶ failed (terminal)
  └── rejected (terminal)┘       └──▶ canceled (terminal)
```

- `input-required` is the human/agent-in-the-loop hook: the step pauses, the Planner may re-plan, or the orchestrator requests input.
- Terminal states are final; each state transition is journaled in the Task Store.

### 6.3 Failure architecture

| Failure | Detection | Response |
|---|---|---|
| Agent unreachable / slow | transport timeout, circuit breaker | Promote fallback candidate from ranked list (Matcher emits N, not 1) |
| Auth failure | Negotiator, before send | Abort step; no retries against same credential; escalate |
| Task `failed` mid-flow | lifecycle event | Policy-driven: retry (idempotent steps), compensate (inverse steps from Task Store), or re-plan |
| Card stale/changed mid-task | ETag mismatch, breaker event | Quarantine card; re-resolve; continue only if essential fields unchanged |
| Orchestrator crash | Task journal | Resume from last journaled transition — state lives only in the Task Store |

---

## 7. Trust and Security Architecture

The article's "trust" theme, made structural — credentials are **never** in scope of matching or routing:

1. **Card integrity** — JWS signature over canonicalized card, verified at ingestion + at refresh. Unsigned = fail closed. Key rotation via trust anchor pinning in the registry (config seeds set the anchor — TOFU only at first sight, then pinned).
2. **Least privilege** — Broker issues per-token scopes derived from *only the skills being invoked* (spec §7/§8 requirement), not blanket agent-wide rights.
3. **Extended-card gating** — sensitive fields behind authentication; public distribution sanitized.
4. **In-task authentication** (secondary credentials) — negotiated per task data-part when an agent needs escalated access mid-task; broker-mediated, orchestrator-visible via audit trail.
5. **Audit** — every card-fetch, verification, selection score, and credential grant is journaled with a correlation ID spanning Planner → Executor → Agent.

---

## 8. Sequence — happy path

```
User        Orchestrator                    Discovery/Registry           Agent
 │ goal          │                                │                        │
 ├──────────────▶│ Planner → Step(skillX)         │                        │
 │               ├─ list(skillX, constraints) ────▶│                        │
 │               ◀─ [CardA, CardB] (cached) ──────┤                        │
 │               │ Matcher: filter + score                                               │
 │               │ → [CardA(1st), CardB(fallback)]                                       │
 │               ├─ resolve/refresh CardA ────────▶│ (well-known, If-None-Match)│
 │               ├─ authenticate (Broker) ────────────────────────────────────────▶│
 │               ◀─ extended card / 200 ──────────────────────────────────────────────────┤
 │               ├─ message/send(task) ──────────────────────────────────────────▶│
 │               ◀─ working (taskId) ────────────────────────────────────────────┤
 │               ◀─ input-required ──────────────────────────────────────────────┤
 │◀──pause───────┤ → re-plan / request input from user                            │
 │──────────────▶│ resume(task, input) ──────────────────────────────────────────▶│
 │               ◀─ completed + artifacts ────────────────────────────────────────┤
 │ result        │   (Task Store journaling at every transition)                  │
 │◀──────────────┤                                │                        │
```

---

## 9. Extension Points and Evolution

| Seam | Extension mechanism | Example |
|---|---|---|
| `AgentCard` schema | `version` + additive fields; reject unknown major versions | New `scoringHints` field |
| Discovery | new `IAgentCardResolver` implementation | A2A federated registry, DNS-SD |
| Selection | new `IAgentMatcher` strategy (config-selected, not code change) | Cost-optimizer, latency-aware, compliance-scope |
| Transport | new `IA2ATransport` binding | gRPC, REST profile, message queues |
| Capabilities | `capabilities.extensions[]` (opt-in, advertise-not-assume) | History scope, billing metadata |
| Planner | strategy per goal domain | Workflow DSL ↔ LLM decomposition |

Card evolution rule of thumb: **additive → minor version trivially compatible; remove/rename → major version + dual-publish overlap window**; the registry is the pinning point that makes dual-version coexistence manageable.

---

## 10. Trade-offs Explicitly Considered

| Decision | Chosen | Alternative rejected | Why |
|---|---|---|---|
| Central orchestrator vs. choreography | **Orchestrator** | Event-driven choreography (agents talk peer-to-peer) | Predictability, compensation, audit; central state simplifies recovery. Choreography adds eventual-consistency hazards for stepwise tasks |
| Push vs. pull discovery | **Pull (resolve + registry)** | Agent self-registration push | Cards change rarely; self-healing via ETag; less event plumbing |
| Match at query time vs. pre-index | **Pre-indexed registry + runtime revalidation** | Fresh match-time fetch only | Latency; correctness preserved by ETag refresh + quarantine |
| LLM planner vs. deterministic | **Both behind one interface** | Either exclusively | Known domain → deterministic (reliable, cheap); open goal → LLM |
| Credentials in card vs. broker | **Broker** (card holds scheme names) | Embedding credentials | Cards distribute widely; secrets must not |

---

## 11. Stack-Neutral Port List (what any implementation must build)

| Port | Consumed by | Minimal surface |
|---|---|---|
| `AgentCard` (data) | all | the §4 schema |
| `IAgentCardResolver` | Orchestrator | `resolve`, `list` |
| `IAgentMatcher` | Orchestrator | `select(step, cards) → ranked[]` |
| `IA2ATransport` | Executor | `send / stream / status / cancel` |
| `SecurityBroker` | Negotiator | `verify(card)`, `token(agent, scopes)` |
| `TaskStore` | Executor/Planner | journal + state + artifacts |
| Planner | front | `goal → Step[]` |

That's the entire generic core. Everything else in any implementation is either an implementation detail or an extension of one of these seams.

---

## 12. Validation Strategy (pre-implementation checks)

- **Contract tests** on the card schema (round-trip serialize, canonicalize+sign+verify).
- **Resolver conformance suite:** same fake agent hosted three ways (well-known / registry / config) must yield identical orchestrator behavior — proves P1.
- **Matcher policy swap test:** run the same task with two policies; assert both produce valid, individually reasonable picks — proves P3.
- **Crash/recovery test:** kill the orchestrator mid-execution; resume from Task Store journal — proves P6.
- **Fail-closed tests:** unsigned card, unverifiable scheme, tampered ETag → all excluded/aborted — proves P5.

---

## References

- DZone: *Beyond the Endpoint: How Agent Cards Enable Discovery, Interoperability, and Trust* (`dzone.com/articles/a2a-agent-card-discovery`)
- A2A Specification §8 — Agent Discovery: the Agent Card (`a2a-protocol.org/latest/specification`)
- A2A Agent Discovery guide — mechanisms, securing cards, caching (`a2a-protocol.org/latest/topics/agent-discovery`)
- Community docs: discovery mechanisms, canonicalization, signing (`agent2agent.info`)
