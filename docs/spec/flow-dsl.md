# Flow DSL contract

Canonical schema: [`src/Persistence/flow.schema.json`](../../src/Persistence/flow.schema.json)

## Flow document

Required fields: `flowId`, `name`, `version`, `steps`.

Optional: `variables` object.

## Step types currently executed by the engine

| type | Role |
|---|---|
| `CallMethod` (default) | Invoke registered `IActionHandler` by `action` |
| `If` | `inputs.condition` then `thenSteps` / `elseSteps` |
| `ForEach` | `inputs.items`, optional `itemName` / `indexName`, `bodySteps` |
| `While` | `inputs.condition`, optional `maxIterations`, `bodySteps` |
| `TryCatch` | `trySteps` / `catchSteps` |
| `InvokeFlow` | `inputs.flowPath`, optional `inputs.variables`, `outputs` map child vars to parent |
| UI actions | `inputs.selector` may be an object; browser and desktop selector shapes differ |

## Secrets

- Runtime secrets use `SecretString`. Display and JSON serialization emit `***`.
- Snapshot, report, and log serialization mask `SecretString` values and sensitive key names.
- Engine `Variables` keep the live value so actions can `Reveal()` the secret.
- `GetCredential` reads `inputs.target` from Windows Credential Manager and outputs `userName` plus a `SecretString` `password`.
- A variable or action input written as `credential:<target>` resolves to that credential's `SecretString` password. Use `GetCredential` when both username and password are required.
- Missing credentials fail with `CREDENTIAL_NOT_FOUND`; an execution without a credential store rejects direct references with `CREDENTIAL_STORE_NOT_CONFIGURED`.

## Binding

- Constant JSON values
- `{{Var}}` interpolation
- A whole-value placeholder such as `{{ResultRows}}` keeps the live object, including `SecretString`
- Input strings starting with `=` are evaluated as expressions
- `==` prefix escapes a literal `=`

## Step policy

- `timeoutMs`, `retry`, `onError` (`Stop` / `Continue`)
- `TryCatch` 捕获 try 失败后执行 `catchSteps`；catch 成功时，已被处理的 try 失败不再把整次运行判为失败

Schema file is the load/save gate used by `FlowJsonRepository`. If engine behavior and schema diverge, treat schema as the persistence contract and update both together.

Published directory packages use [`flow-package.md`](flow-package.md).
