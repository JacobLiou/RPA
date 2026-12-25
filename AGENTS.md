# AGENTS.md

Agent Operating Contract + Context Router. This file tells an agent **how to work** and **where truth lives**. It is not a project encyclopedia.

Cursor loads this contract through `.cursor/rules/agents-contract.mdc` (`alwaysApply: true`). Without that rule, placing this file in the repo does **not** by itself force every session to start here.

## Operating rules

1. Follow the current human instruction first.
2. Retrieve only the context the task needs. Do not load the whole repo by default.
3. Execute, then verify with `dotnet test`. Do not claim done without evidence.
4. If sources conflict, report the conflict. Do not silently pick Memory over Spec/ADR.
5. Runtime notes stay in `.agent/`. Durable decisions become ADRs. Durable lessons go to `knowledge/` only after verification.

## Authority order

```text
Current Human Instruction
        ↓
Approved Specification          docs/spec/
        ↓
Architecture / ADR              docs/architecture/ + decisions/
        ↓
Current Task                    tasks/
        ↓
Code + Executable Tests         src/ + tests/
        ↓
External System of Record       Jira / Wiki / MCP (when available)
        ↓
Knowledge                       knowledge/
        ↓
Agent Memory                    .agent/memory/  (recall only)
        ↓
Historical Conversation
```

## Context router

| Need | Go here |
|---|---|
| Project entry / how to build | `README.md` |
| Why this product exists | `docs/intention/` especially `docs/intention/product-strategy.md` and `docs/intention/personas.md` |
| Product requirements | `docs/prd/` especially `docs/prd/benchmark-flows.md` and `docs/prd/acceptance.md` |
| Execution contract (flow DSL, schema) | `docs/spec/` + `src/Persistence/flow.schema.json` + `src/Persistence/manifest.schema.json` |
| System boundaries | `docs/architecture/system.md` plus `docs/architecture/runtime.md`, `studio.md`, `runner.md`, `action-packs.md`, `flow-package.md`, `credentials.md`, `reports.md` |
| Competitive / landscape analysis | `docs/architecture/landscape-analysis.md` |
| Implementation design | `docs/design/` |
| Durable decisions | `decisions/` |
| Change intent / backlog | `tasks/` |
| Domain / tech / references | `knowledge/` |
| How to prove correctness | `docs/verification/` especially `docs/verification/acceptance.md` + `tests/` |
| Sample flows | `samples/` |
| Current plan / session state | `.agent/` |

## Default execution loop

**Understand → Retrieve → Plan → Execute → Verify → Learn**

Minimum verify for this repo:

```powershell
dotnet build RpaPlatform.sln
dotnet test tests/Tests.csproj
```

## Placement rule

- Must survive a Git checkout of history → Repo (`docs/`, `decisions/`, `src/`, `tests/`, `tasks/`)
- Live external state → MCP / API, do not duplicate
- Only needed for the current run → `.agent/`
- Reusable after the run → ADR, knowledge, or verified memory

## What not to do

- Do not treat `README.md` or this file as a dump of PRD/spec content.
- Do not invent requirements from code when `docs/prd/` or `docs/spec/` already state them.
- Do not commit `.agent/` working files, `demo-output/`, or `run-reports/`.
