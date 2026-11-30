# AGENTS.md

Conventions for AI coding agents (and humans) working in this repository. Read before writing or modifying code here.

## What this project is

`.NET 10` PoC implementing the A2A multi-agent reference architecture in `docs/architecture.md`:
standard **Agent Cards** (self-description contract) + pluggable **discovery** + a central **Orchestrator**.

Docs are the source of truth — read before making design-touching changes:

- `docs/architecture.md` — component design, pipeline, seams (§11 port list), trade-offs (§10)
- `docs/research-a2a-agent-cards.md` — research from the DZone article + A2A specification

## Commands

```bash
dotnet build                                   # all projects
dotnet test                                    # xUnit suite (contract tests live here)
dotnet run --project src/A2AOrch.AgentHost     # demo agent host (serves /.well-known/agent-card.json)
```

## Architecture seams (do not violate)

| Seam | Rule |
|---|---|
| `A2AOrch.Card` | The only shared contract. Everything consumes the `AgentCard` schema and nothing else about an agent (principle P1) |
| Discovery | `IAgentCardResolver` — well-known / registry / config must stay interchangeable plugins (P2) |
| Selection | `IAgentMatcher` is a policy object; orchestrator must not hard-code ranking logic (P3) |
| Transport | `IA2ATransport` port lives in Core; `Transport.JsonRpc` is one binding among future ones (PRSB P4) |
| Secrets | Never in cards (P5). Credentials are resolved by a SecurityBroker behind the Negotiator |
| State | Only the orchestrator (Task Store) is stateful; resolvers/matchers/transport stay stateless (P4, P6) |

## Code conventions

- C# / .NET 10; file-scoped namespaces; `nullable` enabled.
- Card data: immutable (`required` + `init`). Only `AgentCard.Signature` is mutable (signing stamps it).
- JSON: `System.Text.Json`, single options instance — `AgentCardCanonicalizer.Wire` (camelCase, nulls omitted, non-ASCII kept literal).
- Wire names are pinned with explicit `[JsonPropertyName]` on the Card contract (drift-proof & readable); in other projects rely on `Wire` options.
- External dependencies: minimal. Exceptions are vendored reference implementations —
  `src/A2AOrch.Card/Canonicalization/WebPki/` = RFC 8785 (JCS) reference code from
  `cyberphone/json-canonicalization` (Apache-2.0, included with its LICENSE).
  **Never edit vendored files — wrap them** (see `AgentCardCanonicalizer`).
- RFC 8785 test vectors: `tests/A2AOrch.Tests/TestVectors/{Input,Output}` (vendored RFC testdata).
- Namespaces = project root name (`A2AOrch.Card`, …); folders organize inside a project only.
- No `Console.WriteLine` in libraries; exceptions with actionable messages; fail closed on trust/verification paths.

## Testing rules

- xUnit; one file per concern (`*Tests.cs`); shared fixtures in `Samples.cs`.
- Every phase must end with `dotnet test` green and its README Status items checked.
- Trust code is tested for **both** the happy path and tamper/fail-closed paths (see `SignVerifyTests`).

## Commit conventions

- `main` branch, small commits: `Phase N: short summary` + bullet body.
- The repo must build and pass tests at every commit.

## Status / roadmap (keep in sync with README)

- Phase 0 ✅ — docs + solution skeleton
- Phase 1 ✅ — Agent Card contract (model → RFC 8785 canonicalization → detached-JWS sign/verify + RFC vector tests, all green)
- Phase 2 ✅ — Discovery layer: `IAgentCardResolver` (well-known w/ spec-§8.6 caching via HttpCardGateway+ICardCache, config, verifying decorator) + P1 conformance suite
- Phase 4 ✅ — Orchestrator MVP: deterministic MapPlanner (goal → TaskStep[], unplannable fails loud), Orchestrator facade (plan → match → negotiate → execute) with journaled per-candidate fallback — InputRequired stops fallback, in-flight tasks surfaced as-is; ISecurityBroker (NoCredentials + StaticBearer stubs), ITaskStore journal (task-id + step-id indexes), IA2ATransport port + JSON-RPC 2.0 binding (message/send, tasks/get, tasks/cancel)
- Phase 5 ✅ — Negotiator seat (§6.1 ③): refresh, fail-closed signed-card verification (AgentCardTrust + DispatchTrustOptions), authenticated extended-card gating (IExtendedCardClient), skill-scoped least-privilege broker (open cards get null — no-leak; unmatched secured skills fail closed); recovery half: journal resume/poll, tasks/send continuation (input-required), cancel, IRetryPolicy (trust/credential failures exclude the candidate outright)
- Phase 6 next — demo agents end-to-end
