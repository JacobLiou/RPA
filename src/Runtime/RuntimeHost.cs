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
using System.Text.Json.Nodes;
using FlowExecutionContext = FlowEngine.ExecutionContext;

namespace Runtime;

public sealed class RuntimeOptions
{
    public required string SchemaPath { get; init; }
    public string? ManifestSchemaPath { get; init; }
    public string PythonCommand { get; init; } = "python";
    public string ScriptRoot { get; init; } = Directory.GetCurrentDirectory();
    public ILoggerFactory? LoggerFactory { get; init; }
    public ICredentialStore? CredentialStore { get; init; }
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
    public string? FlowRoot { get; init; }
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
    private readonly ICredentialStore _credentialStore;
    private readonly FlowJsonRepository _flows;
    private readonly FlowPackageRepository _packages;
    private readonly FlowPackagePublisher _publisher;
    private readonly RunReportWriter _reports;
    private readonly ActionRegistry _registry;

    public RuntimeHost(RuntimeOptions options)
    {
        _options = options;
        _loggerFactory = options.LoggerFactory ?? NullLoggerFactory.Instance;
        _credentialStore = options.CredentialStore ?? new WindowsCredentialStore();
        _flows = new FlowJsonRepository(options.SchemaPath, _loggerFactory.CreateLogger<FlowJsonRepository>());
        var manifestSchema = options.ManifestSchemaPath
                             ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(options.SchemaPath)) ?? string.Empty, "manifest.schema.json");
        _packages = new FlowPackageRepository(_flows, manifestSchema);
        _publisher = new FlowPackagePublisher(_flows);
        _reports = new RunReportWriter(_loggerFactory.CreateLogger<RunReportWriter>());
        _registry = CreateRegistry(options.ScriptRoot);
    }

    public IReadOnlyCollection<IActionHandler> RegisteredActions => _registry.Handlers.ToList();
    public ICredentialStore CredentialStore => _credentialStore;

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

    public async Task<FlowPackage> PublishPackageAsync(
        FlowPackagePublishRequest request,
        CancellationToken cancellationToken = default)
    {
        await _publisher.PublishAsync(request, cancellationToken);
        return await LoadPackageAsync(request.OutputDirectory, cancellationToken);
    }

    public async Task<RuntimeRunResult> RunPackageAsync(
        string packageDirectory,
        RuntimeRunRequest request,
        CancellationToken cancellationToken = default)
    {
        var package = await LoadPackageAsync(packageDirectory, cancellationToken);
        BindRelativePaths(package.EntryFlow, package.PackageDirectory);
        var parameters = package.CreateRunParameters(request.Parameters);
        BindParameterPaths(parameters, package.PackageDirectory);
        BindDeclaredOutputPaths(parameters, package.Manifest, package.PackageDirectory);
        return await RunAsync(package.EntryFlow, new RuntimeRunRequest
        {
            Parameters = parameters,
            AllowedParameterNames = package.Manifest.Parameters.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase),
            StartStepIndex = request.StartStepIndex,
            StartStepId = request.StartStepId,
            StepMode = request.StepMode,
            CheckBreakpoint = request.CheckBreakpoint,
            OnBeforeStep = request.OnBeforeStep,
            OnBreakpointHit = request.OnBreakpointHit,
            OnStepCompleted = request.OnStepCompleted,
            ScriptRoot = request.ScriptRoot ?? package.PackageDirectory,
            ReportDirectory = request.ReportDirectory,
            FlowRoot = package.PackageDirectory
        }, cancellationToken);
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
            FlowRoot = request.FlowRoot,
            CredentialStore = _credentialStore,
            FlowLoader = async (path, ct) =>
            {
                var loaded = await _flows.LoadAsync(path, ct);
                if (!string.IsNullOrWhiteSpace(request.FlowRoot))
                {
                    BindRelativePaths(loaded, request.FlowRoot);
                }

                return loaded;
            }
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
        registry.Register(new GetCredentialAction(_credentialStore));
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

    private static void BindParameterPaths(Dictionary<string, object?> parameters, string root)
    {
        foreach (var key in parameters.Keys.ToList())
        {
            var text = parameters[key]?.ToString();
            var bound = BindRelativePath(text, root);
            if (bound is not null)
            {
                parameters[key] = bound;
            }
        }
    }

    private static void BindRelativePaths(FlowDefinition flow, string root)
    {
        foreach (var key in flow.Variables.Keys.ToList())
        {
            var node = flow.Variables[key];
            var text = node is JsonValue jsonValue && jsonValue.TryGetValue<string>(out var stringValue)
                ? stringValue
                : null;
            if (string.IsNullOrWhiteSpace(text) || Path.IsPathRooted(text))
            {
                continue;
            }

            var bound = BindRelativePath(text, root);
            if (bound is not null)
            {
                flow.Variables[key] = JsonValue.Create(bound);
            }
        }
    }

    private static string? BindRelativePath(string? text, string root)
    {
        if (string.IsNullOrWhiteSpace(text) ||
            CredentialReference.IsReference(text) ||
            Path.IsPathRooted(text))
        {
            return null;
        }

        var candidate = Path.GetFullPath(Path.Combine(root, text));
        return File.Exists(candidate) || Directory.Exists(candidate) ? candidate : null;
    }

    /// <summary>
    /// manifest 声明的输出是写目标，运行前尚不存在，不能按“存在才绑定”处理；
    /// 相对输出路径一律绑定到包根目录，保证目录包自包含、Runner 能列出输出文件。
    /// </summary>
    private static void BindDeclaredOutputPaths(
        Dictionary<string, object?> parameters,
        Persistence.FlowPackageManifest manifest,
        string root)
    {
        foreach (var output in manifest.Outputs)
        {
            if (!parameters.TryGetValue(output.Name, out var value))
            {
                continue;
            }

            var text = value?.ToString();
            if (string.IsNullOrWhiteSpace(text) ||
                Path.IsPathRooted(text) ||
                text.Contains("://", StringComparison.Ordinal))
            {
                continue;
            }

            parameters[output.Name] = Path.GetFullPath(Path.Combine(root, text));
        }
    }
}
