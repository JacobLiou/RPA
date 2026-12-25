using ActionBrowser;
using ActionBuiltin;
using ActionData;
using ActionDesktop;
using ActionSdk;
using FlowEngine;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Persistence;
using ScriptHost;
using FlowExecutionContext = FlowEngine.ExecutionContext;

namespace Runtime;

public sealed class RuntimeOptions
{
    public required string SchemaPath { get; init; }
    public string PythonCommand { get; init; } = "python";
    public string ScriptRoot { get; init; } = Directory.GetCurrentDirectory();
    public ILoggerFactory? LoggerFactory { get; init; }
}

public sealed class RuntimeRunRequest
{
    public Dictionary<string, object?>? Parameters { get; init; }
    public HashSet<string>? AllowedParameterNames { get; init; }
    public int? StartStepIndex { get; init; }
    public string? StartStepId { get; init; }
    public bool StepMode { get; init; }
    public Func<string, bool>? CheckBreakpoint { get; init; }
    public Action<string>? OnBeforeStep { get; init; }
    public Action<string>? OnBreakpointHit { get; init; }
    public Action<StepExecutionResult>? OnStepCompleted { get; init; }
    public string? ScriptRoot { get; init; }
    public string? ReportDirectory { get; init; }
}

public sealed class RuntimeRunResult
{
    public required FlowRunResult Result { get; init; }
    public required FlowExecutionContext Context { get; init; }
    public string? JsonReportPath { get; init; }
    public string? MarkdownReportPath { get; init; }
}

public sealed class RuntimeHost : IDisposable
{
    private static readonly HashSet<string> AvailablePacks = new(StringComparer.OrdinalIgnoreCase)
    {
        "ActionBuiltin",
        "ActionBrowser",
        "ActionData",
        "ActionDesktop",
        "ScriptHost"
    };

    private readonly RuntimeOptions _options;
    private readonly ILoggerFactory _loggerFactory;
    private readonly FlowJsonRepository _flows;
    private readonly FlowPackageRepository _packages;
    private readonly RunReportWriter _reports;
    private readonly ActionRegistry _registry;

    public RuntimeHost(RuntimeOptions options)
    {
        _options = options;
        _loggerFactory = options.LoggerFactory ?? NullLoggerFactory.Instance;
        _flows = new FlowJsonRepository(options.SchemaPath, _loggerFactory.CreateLogger<FlowJsonRepository>());
        _packages = new FlowPackageRepository(_flows);
        _reports = new RunReportWriter(_loggerFactory.CreateLogger<RunReportWriter>());
        _registry = CreateRegistry(options.ScriptRoot);
    }

    public IReadOnlyCollection<IActionHandler> RegisteredActions => _registry.Handlers.ToList();

    public FlowExecutionContext? CurrentContext { get; private set; }

    public Task<FlowDefinition> LoadFlowAsync(string path, CancellationToken cancellationToken = default)
        => _flows.LoadAsync(path, cancellationToken);

    public async Task<FlowPackage> LoadPackageAsync(string packageDirectory, CancellationToken cancellationToken = default)
    {
        var package = await _packages.LoadAsync(packageDirectory, cancellationToken);
        foreach (var pack in package.Manifest.RequiredPacks)
        {
            if (!AvailablePacks.Contains(pack))
            {
                throw new InvalidOperationException($"Required action pack '{pack}' is not available.");
            }
        }

        return package;
    }

    public async Task<RuntimeRunResult> RunAsync(
        FlowDefinition flow,
        RuntimeRunRequest request,
        CancellationToken cancellationToken = default)
    {
        var parameters = NormalizeParameters(request);
        var registry = string.IsNullOrWhiteSpace(request.ScriptRoot) ||
                       string.Equals(request.ScriptRoot, _options.ScriptRoot, StringComparison.OrdinalIgnoreCase)
            ? _registry
            : CreateRegistry(request.ScriptRoot);

        var context = new FlowExecutionContext
        {
            StartStepIndex = request.StartStepIndex,
            StartStepId = request.StartStepId,
            StepMode = request.StepMode,
            CheckBreakpoint = request.CheckBreakpoint,
            OnBeforeStep = request.OnBeforeStep,
            OnBreakpointHit = request.OnBreakpointHit,
            OnStepCompleted = request.OnStepCompleted,
            VariableOverrides = parameters,
            FlowLoader = async (path, ct) => await _flows.LoadAsync(path, ct)
        };

        CurrentContext = context;
        try
        {
            var runner = new FlowRunner(registry, _loggerFactory.CreateLogger<FlowRunner>());
            var result = await runner.RunAsync(flow, context, cancellationToken);
            string? jsonPath = null;
            string? mdPath = null;
            if (!string.IsNullOrWhiteSpace(request.ReportDirectory))
            {
                jsonPath = await _reports.WriteJsonAsync(result, request.ReportDirectory, cancellationToken);
                mdPath = await _reports.WriteMarkdownAsync(result, request.ReportDirectory, cancellationToken);
            }

            return new RuntimeRunResult
            {
                Result = result,
                Context = context,
                JsonReportPath = jsonPath,
                MarkdownReportPath = mdPath
            };
        }
        finally
        {
            CurrentContext = null;
        }
    }

    public void Dispose()
    {
        CurrentContext = null;
    }

    private ActionRegistry CreateRegistry(string scriptRoot)
    {
        var registry = new ActionRegistry();
        registry.RegisterFromAssembly(typeof(DelayAction).Assembly);
        registry.RegisterFromAssembly(typeof(BrowserOpenAction).Assembly);
        registry.RegisterFromAssembly(typeof(ReadCsvAction).Assembly);
        registry.RegisterFromAssembly(typeof(DesktopLaunchAction).Assembly);
        registry.Register(new RunScriptAction(new PythonScriptExecutor(
            _options.PythonCommand,
            scriptRoot,
            _loggerFactory.CreateLogger<PythonScriptExecutor>())));
        return registry;
    }

    private static Dictionary<string, object?>? NormalizeParameters(RuntimeRunRequest request)
    {
        if (request.Parameters is null)
        {
            return null;
        }

        if (request.AllowedParameterNames is not null)
        {
            foreach (var key in request.Parameters.Keys)
            {
                if (!request.AllowedParameterNames.Contains(key))
                {
                    throw new InvalidOperationException($"Parameter '{key}' is not declared by the package manifest.");
                }
            }
        }

        return new Dictionary<string, object?>(request.Parameters, StringComparer.OrdinalIgnoreCase);
    }
}
