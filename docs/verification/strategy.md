# Verification strategy

## Commands

```powershell
dotnet build RpaPlatform.sln
dotnet test tests/Tests.csproj
```

## Evidence layers

1. Unit tests for registry, resolver, engine policies, actions, persistence
2. Sprint tests for SharedState, listeners, expressions, loops, InvokeFlow
3. Sample E2E: `samples/flow-01` … `flow-04` via schema load + `FlowRunner`

Product acceptance for Real RPA and Operable: [acceptance.md](acceptance.md).

## Done means

- Build succeeds
- `dotnet test` is green
- Behavior change has a test or an explicit verification note in the task
- Schema/sample/docs updated when the DSL contract changes
