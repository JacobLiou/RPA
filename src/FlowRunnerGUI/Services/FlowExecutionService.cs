using System.IO;
using FlowEngine;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Runtime;
using FlowExecutionContext = FlowEngine.ExecutionContext;

namespace FlowRunnerGUI.Services;

public sealed class FlowExecutionService : IDisposable
{
    private readonly RuntimeHost _runtime;

    public FlowExecutionContext? CurrentContext => _runtime.CurrentContext;

    public FlowExecutionService(ILoggerFactory? loggerFactory = null)
    {
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .Build();

        _runtime = new RuntimeHost(new RuntimeOptions
        {
            SchemaPath = Path.Combine(AppContext.BaseDirectory, "flow.schema.json"),
            PythonCommand = configuration["Script:PythonCommand"] ?? "python",
            ScriptRoot = Directory.GetCurrentDirectory(),
            LoggerFactory = loggerFactory ?? NullLoggerFactory.Instance
        });
    }

    public async Task<FlowRunResult> RunAsync(
        FlowDefinition definition,
        Action<StepExecutionResult>? onStepCompleted,
        string rootDirectory,
        string? startStepId = null,
        bool stepMode = false,
        Func<string, bool>? checkBreakpoint = null,
        Action<string>? onBeforeStep = null,
        Action<string>? onBreakpointHit = null,
        CancellationToken cancellationToken = default)
    {
        var run = await _runtime.RunAsync(definition, new RuntimeRunRequest
        {
            StartStepId = startStepId,
            StepMode = stepMode,
            CheckBreakpoint = checkBreakpoint,
            OnBeforeStep = onBeforeStep,
            OnBreakpointHit = onBreakpointHit,
            OnStepCompleted = onStepCompleted,
            ScriptRoot = rootDirectory
        }, cancellationToken);

        return run.Result;
    }

    public void Dispose() => _runtime.Dispose();
}
