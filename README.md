# A2AOrch: A2A multi-agent reference architecture and orchestrator

Research and reference architecture for a multi-agent system built on the
Agent2Agent (A2A) protocol. Agents describe themselves with standard Agent
Cards, discovery is pluggable, and a central orchestrator plans goals into
steps, matches them to agents, negotiates trust, and drives each task to
completion.

The stack is .NET 10 (decided 2026-10-29).

## Layout

```
src/A2AOrch.Card              — AgentCard contract: types, JSON, canonicalization wrapper, detached-JWS sign/verify
src/A2AOrch.Vendors.Rfc8785   — VENDORED Apache-2.0 RFC 8785 (JCS) reference impl — do not edit; wrapped, not depended on directly
src/A2AOrch.Discovery         — IAgentCardResolver: WellKnownResolver (§8.6 caching), ConfigResolver, VerifyingResolver decorator
src/A2AOrch.Core              — CapabilityRegistry (semantic card index) + Matcher seam (TaskStep, StepCompatibility, IAgentMatcher policies) + Orchestrator MVP: MapPlanner, OrchestrationRun, ISecurityBroker, ITaskStore journal, IA2ATransport port
src/A2AOrch.Transport.JsonRpc — IA2ATransport binding: JSON-RPC 2.0 envelopes (message/send, tasks/get, tasks/cancel), A2AProtocolException on error member
src/A2AOrch.AgentHost         — Minimal-API host for demo agents (serves /.well-known/agent-card.json)
tests/A2AOrch.Tests           — xUnit suite + vendored RFC 8785 vectors (TestVectors/{Input,Output})
docs/                         — architecture.md + research notes
```

## Docs

| File | What it is |
|---|---|
| `docs/architecture.md` | Generic reference architecture: Agent Card contract, Discovery layer, Orchestrator pipeline, trust model, trade-offs, validation strategy |
| `docs/research-a2a-agent-cards.md` | Research notes distilled from the DZone article and the A2A specification |

## C4 architecture model

The system is documented top to bottom with the [C4 model](https://c4model.com). Start with
the context: who uses the system and what it talks to. Then zoom into the containers, the
deployable runtime units. Then zoom into the components inside the containers that matter.
Each level serves a different audience, and deeper levels add detail without contradicting the
one above.

| Level | Question it answers | Purpose | Audience | Detail |
|-------|--------------------|---------|----------|--------|
| C1 Context | *What is the system, and who or what does it touch?* | System boundary, actors, external systems | Everyone, business and technical | Highest overview |
| C2 Container | *What runs, and how do the parts talk?* | Deployable units and their protocols | Architects, developers | System internals |
| C3 Component | *What is inside each important container?* | Logical modules behind interfaces | Developers | Low-level design |
| C4 Code | *How is it implemented?* | Classes and methods; in this repo, the code itself | Developers | Implementation |

The model is code: a single [LikeC4](https://likec4.dev) source in [`docs/c4/`](docs/c4)
renders every diagram below, so the diagrams come from the model instead of being drawn by
hand. View names follow `c1_<system>`, `c2_<system>`, `c3_<container>`.

Legend: person shape = actor; dashed boundary = container or system; blue = component;
amber = shared library; gray tag = external system.

### C1: System context

Who uses A2AOrch and what it integrates with: two human actors (User, Platform Engineer), the
external A2A agent ecosystem, and the key distribution that anchors card trust.

![C4 C1 system context](docs/c4/diagrams/c1_a2aorch.png)

### C2: Containers

The deployable runtime units: the orchestrator, the Task Store journal, the demo Agent Host,
and the shared Agent Card Library (the P1 contract).

![C4 C2 containers](docs/c4/diagrams/c2_a2aorch.png)

### C3: Components

Three containers get a component view.

The pipeline inside the orchestrator: Planner → Matcher → Negotiator → Executor, plus the
Discovery resolvers and the Security Broker.

![C4 C3 Orchestrator components](docs/c4/diagrams/c3_orchestrator.png)

The Agent Host serves the agent card and runs the demo agents.

![C4 C3 Agent Host components](docs/c4/diagrams/c3_agent_host.png)

The Agent Card Library holds the schema, the canonicalizer, and the detached-JWS signer and
verifier (P1).

![C4 C3 Agent Card Library components](docs/c4/diagrams/c3_card_library.png)

### Behavior and deployment

Runtime flows (dynamic views) and the physical PoC topology:

| View | Shows |
|---|---|
| [Happy path](docs/c4/diagrams/d_goal_to_completion.png) | goal → plan → match → negotiate → dispatch → completed |
| [Human-in-the-loop](docs/c4/diagrams/d_input_required.png) | `input-required` stops fallback; resume continues the same task |
| [Crash recovery](docs/c4/diagrams/d_crash_recovery.png) | a fresh orchestrator resumes from the journal and polls |
| [PoC deployment](docs/c4/diagrams/dev_deployment.png) | embedded orchestrator + in-memory journal + agent-host process |

![C4 PoC deployment](docs/c4/diagrams/dev_deployment.png)

### Validate and regenerate

```bash
npx likec4 validate docs/c4                              # syntax, references, layout
npx likec4 export png --flat -o docs/c4/diagrams docs/c4 # regenerate the diagrams above
npx likec4 start docs/c4                                 # live preview at localhost:5173
```

See [`docs/c4/`](docs/c4) for the model sources and conventions.

## Status

- [x] Architecture reference doc (language-agnostic)
- [x] Stack decision: .NET 10
- [x] Phase 0: solution skeleton (Card / Vendors.Rfc8785 / Discovery / Core / Transport.JsonRpc / AgentHost / Tests)
- [x] Phase 1: Agent Card schema + RFC 8785 canonicalization + detached-JWS sign/verify (21 contract tests, RFC vectors green)
- [x] Phase 2: Discovery layer: `IAgentCardResolver` + WellKnown (conditional-GET caching), Config, Verifying decorator, P1 conformance (37 tests total)
- [x] Phase 3: CapabilityRegistry + Matcher seam (TaskStep/StepCompatibility/IAgentMatcher + two policies incl. policy-swap proof); conformance is now a 4-way trio+registry (51 tests)
- [x] Phase 4: Orchestrator MVP: MapPlanner → matcher → broker-negotiated dispatch → transport with journaled per-candidate fallback (InputRequired stops fallback, in-flight tasks surfaced as-is); two-index Task Store journal; JSON-RPC 2.0 binding (78 tests)
- [x] Phase 5: Negotiator seat (§6.1 ③): refresh, fail-closed signed-card verification, authenticated extended-card gating, skill-scoped least-privilege credentials (open cards get nothing, so no token leaks); recovery: journal resume/poll, continue, cancel + retry policy (trust/credential failures exclude the candidate); transport `taskId` continuation (107 tests)
- [ ] Phase 6: reference agents for end-to-end demo

## References

- DZone: *Beyond the Endpoint: How Agent Cards Enable Discovery, Interoperability, and Trust*
  https://dzone.com/articles/a2a-agent-card-discovery
- A2A Specification: https://a2a-protocol.org/latest/specification/
- A2A Agent Discovery guide: https://a2a-protocol.org/latest/topics/agent-discovery/
- Community docs: https://agent2agent.info/
