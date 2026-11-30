# A2AOrch — A2A Multi-Agent Reference Architecture & Orchestrator

Research and reference architecture for a multi-agent system built on the
**Agent2Agent (A2A) protocol**: standard **Agent Cards** for agent
self-description, pluggable **discovery**, and a central **Orchestrator** that
plans, matches, negotiates trust, and drives task execution.

Language/stack: **.NET 10** (decided 2026-10-29).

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

## Status

- [x] Architecture reference doc (language-agnostic)
- [x] Stack decision: .NET 10
- [x] Phase 0 — solution skeleton (Card / Vendors.Rfc8785 / Discovery / Core / Transport.JsonRpc / AgentHost / Tests)
- [x] Phase 1 — Agent Card schema + RFC 8785 canonicalization + detached-JWS sign/verify (21 contract tests, RFC vectors green)
- [x] Phase 2 — Discovery layer: `IAgentCardResolver` + WellKnown (conditional-GET caching), Config, Verifying decorator, P1 conformance (37 tests total)
- [x] Phase 3 — CapabilityRegistry + Matcher seam (TaskStep/StepCompatibility/IAgentMatcher + two policies incl. policy-swap proof); conformance is now a 4-way trio+registry (51 tests)
- [x] Phase 4 — Orchestrator MVP: MapPlanner → matcher → broker-negotiated dispatch → transport with journaled per-candidate fallback (InputRequired stops fallback, in-flight tasks surfaced as-is); two-index Task Store journal; JSON-RPC 2.0 binding (78 tests)
- [x] Phase 5 — Negotiator seat (§6.1 ③): refresh, fail-closed signed-card verification, authenticated extended-card gating, skill-scoped least-privilege credentials (open cards get nothing — no-leak); recovery: journal resume/poll, continue, cancel + retry policy (trust/credential failures exclude the candidate); transport `taskId` continuation (107 tests)
- [ ] Phase 6 — reference agents for end-to-end demo

## References

- DZone: *Beyond the Endpoint: How Agent Cards Enable Discovery, Interoperability, and Trust* —
  https://dzone.com/articles/a2a-agent-card-discovery
- A2A Specification — https://a2a-protocol.org/latest/specification/
- A2A Agent Discovery guide — https://a2a-protocol.org/latest/topics/agent-discovery/
- Community docs — https://agent2agent.info/
