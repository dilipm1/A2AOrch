# C4 architecture model (LikeC4)

Single source of truth for the architecture diagrams embedded in the repository
[README](../../README.md). The model is designed **top-to-bottom** (C1 context → C2
containers → C3 components) with the [C4 model](https://c4model.com), so each level
serves a different audience and only adds detail.

## Layout

| File | Contents |
|---|---|
| `src/system-model.c4` | Specification (element kinds, tags, deployment-node kinds) + C1 actors/external systems + C2 containers + C3 components + relationships |
| `src/system-views.c4` | `index` view (root) + C1, C2, C3 views in their category folders |
| `src/system-sequences.c4` | Dynamic views (use cases: happy path, input-required, crash recovery) |
| `src/deployment-views.c4` | Deployment model and PoC deployment view |
| `diagrams/*.png` | Rendered export of every view (regenerate with the command below) |

## Views

| View | Level | Shows |
|---|---|---|
| `c1_a2aorch` | C1 Context | System boundary, actors, external A2A agents, trust anchors |
| `c2_a2aorch` | C2 Container | Orchestrator, Task Store, Agent Host, Agent Card Library |
| `c3_orchestrator` | C3 Component | Planner → Matcher → Negotiator → Executor + discovery/broker |
| `c3_agent_host` | C3 Component | Card endpoint + demo agents |
| `c3_card_library` | C3 Component | Card model, canonicalizer, JWS signer/verifier |
| `d_goal_to_completion` | Dynamic | Goal → plan → match → negotiate → dispatch → completed |
| `d_input_required` | Dynamic | `input-required` stops fallback; resume continues the same task |
| `d_crash_recovery` | Dynamic | Fresh orchestrator resumes from the journal and polls |
| `dev_deployment` | Deployment | Embedded orchestrator + in-memory journal + agent-host process |

## Commands

```bash
npx likec4 validate docs/c4                              # syntax, references, layout
npx likec4 export png --flat -o docs/c4/diagrams docs/c4 # regenerate the PNGs
npx likec4 start docs/c4                                 # live preview (localhost:5173)
```

The PNG export needs a headless Chromium; if it is missing, run
`npx playwright install chromium-headless-shell` once.

## Conventions

- View names: `c1_<system>`, `c2_<system>`, `c3_<container>`; the `index` view stays at the
  root, all others live in a category folder (`C1`, `C2`, `C3`, `Use Cases`, `Deployment`).
- Every element has a `description` and, where relevant, `technology`; every relationship has
  a label.
- Validate before committing; the model is the source of truth — edit the `.c4` files, not the
  images.
