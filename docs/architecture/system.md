# System architecture

```text
FlowDesigner / FlowRunnerGUI / FlowRunnerCli
                    │
                    ▼
              FlowEngine.FlowRunner
                    │
     ┌──────────────┼──────────────┐
     ▼              ▼              ▼
 ActionSdk     ActionBuiltin    ScriptHost
 IActionHandler  builtin actions  Python process
     │
     ▼
 Persistence  JSON + schema + reports
```

## Boundaries

| Module | Responsibility |
|---|---|
| `src/ActionSdk` | Action contract, metadata, registry |
| `src/FlowEngine` | DSL model, variable/expression resolve, control flow, debug gates |
| `src/ActionBuiltin` | First-party actions |
| `src/ScriptHost` | Python execution |
| `src/Persistence` | Flow JSON + schema, run reports |
| `src/FlowDesigner` | Edit-time UI |
| `src/FlowRunnerGUI` | Run/debug UI |
| `src/FlowRunnerCli` | Unattended / scripted run |

Engine does not reference Persistence. Hosts inject `ExecutionContext.FlowLoader` for `InvokeFlow`.

Landscape comparison with OpenRPA / taskt / Robot Framework: [landscape-analysis.md](landscape-analysis.md).
