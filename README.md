# A2AOrch — A2A Multi-Agent Reference Architecture & Orchestrator

Research and reference architecture for a multi-agent system built on the
**Agent2Agent (A2A) protocol**: standard **Agent Cards** for agent
self-description, pluggable **discovery**, and a central **Orchestrator** that
plans, matches, negotiates trust, and drives task execution.

Language/stack: **.NET 10** (decided 2026-10-29).

## Layout

```
src/A2AOrch.Card              — AgentCard contract: types, JSON, canonicalization, signing
src/A2AOrch.Discovery         — IAgentCardResolver + well-known/registry/config + decorators
src/A2AOrch.Core              — Orchestrator pipeline: Planner, Matcher, Negotiator, Executor, TaskStore
src/A2AOrch.Transport.JsonRpc — IA2ATransport — A2A JSON-RPC binding
src/A2AOrch.AgentHost         — Minimal-API host for demo agents (serves /.well-known/agent-card.json)
tests/A2AOrch.Tests           — xUnit suite (contract, resolver conformance, policy swap, fail-closed)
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
- [x] Phase 0 — solution skeleton (Card / Discovery / Core / Transport.JsonRpc / AgentHost / Tests)
- [ ] Agent Card schema + contract tests
- [ ] Discovery resolvers (well-known / registry / config) + caching + signature verification
- [ ] Agent matcher (filter + scoring policy)
- [ ] A2A transport binding + executor (task lifecycle)
- [ ] Task store + crash/recovery + audit trail
- [ ] Reference agents for end-to-end demo

## References

- DZone: *Beyond the Endpoint: How Agent Cards Enable Discovery, Interoperability, and Trust* —
  https://dzone.com/articles/a2a-agent-card-discovery
- A2A Specification — https://a2a-protocol.org/latest/specification/
- A2A Agent Discovery guide — https://a2a-protocol.org/latest/topics/agent-discovery/
- Community docs — https://agent2agent.info/
