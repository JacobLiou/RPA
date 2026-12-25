using FlowEngine;
using Runtime;

namespace FlowDesigner;

public enum StudioExecutionState
{
    Idle,
    Running,
    Paused
}

public sealed class StudioDebugOptions
{
    public string? StartStepId { get; init; }
    public bool StepMode { get; init; }
    public Dictionary<string, object?>? Parameters { get; init; }
    public string? ReportDirectory { get; init; }
}

public sealed class StudioDebugSession
{
    private readonly RuntimeHost _runtime;
    private readonly HashSet<string> _breakpoints = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _runCts;

    public StudioDebugSession(RuntimeHost runtime)
    {
        _runtime = runtime;
    }

    public StudioExecutionState State { get; private set; } = StudioExecutionState.Idle;
    public StepExecutionResult? LastFailedStep { get; private set; }
    public Dictionary<string, object?> VariableWatch { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
    public event Action<string>? BreakpointHit;
    public event Action<StepExecutionResult>? StepCompleted;

    public void ToggleBreakpoint(string stepId)
    {
        if (!_breakpoints.Add(stepId))
        {
            _breakpoints.Remove(stepId);
        }
    }

    public bool HasBreakpoint(string stepId) => _breakpoints.Contains(stepId);

    public async Task<RuntimeRunResult> RunAsync(FlowDefinition flow, StudioDebugOptions options, CancellationToken cancellationToken = default)
    {
        LastFailedStep = null;
        VariableWatch = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        State = options.StepMode ? StudioExecutionState.Paused : StudioExecutionState.Running;
        _runCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        if (options.StepMode)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(80, _runCts.Token);
                ReleaseGate();
            }, _runCts.Token);
        }

        try
        {
            var run = await _runtime.RunAsync(flow, new RuntimeRunRequest
            {
                StartStepId = options.StartStepId,
                StepMode = options.StepMode,
                Parameters = options.Parameters,
                ReportDirectory = options.ReportDirectory,
                CheckBreakpoint = stepId => _breakpoints.Contains(stepId),
                OnBreakpointHit = stepId =>
                {
                    State = StudioExecutionState.Paused;
                    BreakpointHit?.Invoke(stepId);
                },
                OnStepCompleted = result =>
                {
                    if (result.Status != StepStatus.Success)
                    {
                        LastFailedStep = result;
                    }

                    VariableWatch = new Dictionary<string, object?>(result.VariableSnapshot, StringComparer.OrdinalIgnoreCase);
                    StepCompleted?.Invoke(result);
                }
            }, _runCts.Token);

            VariableWatch = new Dictionary<string, object?>(run.Context.Variables, StringComparer.OrdinalIgnoreCase);
            LastFailedStep ??= run.Result.Steps.LastOrDefault(s => s.Status != StepStatus.Success);
            return run;
        }
        finally
        {
            State = StudioExecutionState.Idle;
            _runCts.Dispose();
            _runCts = null;
        }
    }

    public void Pause()
    {
        if (_runtime.CurrentContext is null)
        {
            return;
        }

        _runtime.CurrentContext.StepMode = true;
        State = StudioExecutionState.Paused;
    }

    public void Continue()
    {
        if (_runtime.CurrentContext is null)
        {
            return;
        }

        _runtime.CurrentContext.StepMode = false;
        State = StudioExecutionState.Running;
        ReleaseGate();
    }

    public void StepOnce()
    {
        if (_runtime.CurrentContext is null)
        {
            return;
        }

        _runtime.CurrentContext.StepMode = true;
        State = StudioExecutionState.Paused;
        ReleaseGate();
    }

    public void Stop()
    {
        _runtime.CurrentContext?.RequestStop();
        _runCts?.Cancel();
    }

    private void ReleaseGate()
    {
        var context = _runtime.CurrentContext;
        if (context is not null && context.StepGate.CurrentCount == 0)
        {
            context.StepGate.Release();
        }
    }
}
