# Implementation module map

| Path | Design notes |
|---|---|
| `src/FlowEngine/FlowRunner.cs` | Execution loop, retry/timeout, If/ForEach/While/TryCatch/InvokeFlow |
| `src/FlowEngine/Expressions/` | DynamicExpresso evaluator |
| `src/FlowEngine/Listeners/` | `IExecutionListener` |
| `src/ActionSdk/ActionCore.cs` | `IActionHandler`, `ActionRequest.SharedState` |
| `src/Persistence/flow.schema.json` | Persistence contract |
| `samples/` | Golden example flows |
| `tests/` | Unit + sample E2E |

v0.2 engine contracts: [`decisions/ADR-0001-v0.2-engine-contracts.md`](../../decisions/ADR-0001-v0.2-engine-contracts.md)
