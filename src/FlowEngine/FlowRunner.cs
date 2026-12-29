using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ActionSdk;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FlowEngine;

public static class ErrorCodes
{
    public const string InvalidDefinition = "FLOW_INVALID_DEFINITION";
    public const string ActionFailed = "ACTION_FAILED";
    public const string Timeout = "STEP_TIMEOUT";
    public const string VariableNotFound = "VARIABLE_NOT_FOUND";
    public const string ExprParseError = "EXPR_PARSE_ERROR";
    public const string ExprEvalError = "EXPR_EVAL_ERROR";
    public const string ControlOutsideLoop = "FLOW_CONTROL_OUTSIDE_LOOP";
    public const string MaxIterations = "FLOW_MAX_ITERATIONS";
    public const string FlowLoaderNotConfigured = "FLOW_LOADER_NOT_CONFIGURED";
    public const string FlowMaxDepth = "FLOW_MAX_DEPTH";
    public const string SubflowFailed = "SUBFLOW_FAILED";
}

public enum StepStatus
{
    Success,
    Failed,
    Skipped,
    Timeout
}

public enum OnErrorStrategy
{
    Stop,
    Continue
}

public sealed class FlowDefinition
{
    public required string FlowId { get; init; }
    public required string Name { get; init; }
    public string Version { get; init; } = "1.0.0";
    public Dictionary<string, JsonNode?> Variables { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public List<FlowStep> Steps { get; init; } = [];

    /// <summary>加载时回填的源文件绝对路径（不序列化）。用于解析子流程相对路径。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? SourcePath { get; set; }
}

public sealed class FlowStep
{
    public required string Id { get; init; }
    public required string Type { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Action { get; init; }
    public Dictionary<string, JsonNode?> Inputs { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Outputs { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public int TimeoutMs { get; init; } = 30_000;
    public int Retry { get; init; }
    public OnErrorStrategy OnError { get; init; } = OnErrorStrategy.Stop;
    public List<FlowStep> ThenSteps { get; init; } = [];
    public List<FlowStep> ElseSteps { get; init; } = [];
    public List<FlowStep> BodySteps { get; init; } = [];
    public List<FlowStep> TrySteps { get; init; } = [];
    public List<FlowStep> CatchSteps { get; init; } = [];
}

public sealed class StepExecutionResult
{
    public required string StepId { get; init; }
    public required string StepType { get; init; }
    public required string StepName { get; init; }
    public StepStatus Status { get; set; }
    public long DurationMs { get; set; }
    public Dictionary<string, object?> InputSnapshot { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, object?> OutputSnapshot { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, object?> VariableSnapshot { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
    public Dictionary<string, object?> Diagnostics { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset EndedAt { get; set; }
    public bool Handled { get; set; }
}

public sealed class FlowRunResult
{
    public required string RunId { get; init; }
    public required string FlowId { get; init; }
    public required string FlowName { get; init; }
    public bool Success { get; init; }
    public List<StepExecutionResult> Steps { get; init; } = [];
}

public sealed class ExecutionContext
{
    public const int MaxCallDepth = 8;

    public string RunId { get; } = Guid.NewGuid().ToString("N");
    public string? ParentRunId { get; init; }
    public Dictionary<string, object?> Variables { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>跨步骤共享状态（引用传递给 ActionRequest）。键命名：&lt;领域&gt;:&lt;名称&gt;</summary>
    public Dictionary<string, object?> SharedState { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public List<StepExecutionResult> StepResults { get; init; } = [];
    public List<IExecutionListener> Listeners { get; init; } = [];
    public int? StartStepIndex { get; init; }
    public string? StartStepId { get; init; }
    public bool StopRequested { get; private set; }
    public Action<StepExecutionResult>? OnStepCompleted { get; set; }

    public bool StepMode { get; set; }
    public SemaphoreSlim StepGate { get; init; } = new(0, 1);

    public Func<string, bool>? CheckBreakpoint { get; set; }
    public Action<string>? OnBeforeStep { get; set; }
    public Action<string>? OnBreakpointHit { get; set; }

    /// <summary>宿主注入：按路径加载子流程定义。</summary>
    public Func<string, CancellationToken, Task<FlowDefinition>>? FlowLoader { get; set; }

    /// <summary>可选流程根目录。目录包运行时，相对子流程路径相对该根目录解析。</summary>
    public string? FlowRoot { get; init; }
    public ICredentialStore? CredentialStore { get; init; }

    /// <summary>InvokeFlow 注入到子流程的变量覆盖（在子流程默认 variables 之后应用）。</summary>
    public Dictionary<string, object?>? VariableOverrides { get; init; }

    internal int CallDepth { get; init; }
    internal int LoopDepth { get; set; }
    internal FlowControlSignal PendingControlSignal { get; private set; }

    public void RequestStop() => StopRequested = true;

    internal void SetControlSignal(FlowControlSignal signal) => PendingControlSignal = signal;

    internal FlowControlSignal PeekControlSignal() => PendingControlSignal;

    internal FlowControlSignal ConsumeControlSignal()
    {
        var signal = PendingControlSignal;
        PendingControlSignal = FlowControlSignal.None;
        return signal;
    }
}

public static class VariableResolver
{
    private static readonly Regex PlaceholderRegex = new(@"\{\{(?<expr>[^{}]+)\}\}", RegexOptions.Compiled);
    private static readonly Regex SimpleIdentifierRegex = new(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);

    public static object? ResolveNode(
        JsonNode? node,
        IReadOnlyDictionary<string, object?> variables,
        IExpressionEvaluator? evaluator = null,
        ICredentialStore? credentialStore = null)
    {
        if (node is null)
        {
            return null;
        }

        if (node is JsonValue value)
        {
            if (value.TryGetValue<string>(out var str))
            {
                return ResolveInputString(str, variables, evaluator, credentialStore);
            }

            if (value.TryGetValue<bool>(out var b))
            {
                return b;
            }

            if (value.TryGetValue<long>(out var l))
            {
                return l;
            }

            if (value.TryGetValue<double>(out var d))
            {
                return d;
            }

            // 兜底：解包 JsonElement，避免表达式比较时出现 JsonElement == int 失败
            var raw = value.Deserialize<JsonElement>();
            return UnwrapJsonElement(raw);
        }

        if (node is JsonObject obj)
        {
            var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in obj)
            {
                result[kv.Key] = ResolveNode(kv.Value, variables, evaluator, credentialStore);
            }

            return result;
        }

        if (node is JsonArray arr)
        {
            var result = new List<object?>();
            foreach (var item in arr)
            {
                result.Add(ResolveNode(item, variables, evaluator, credentialStore));
            }

            return result;
        }

        return node.Deserialize<object>();
    }

    /// <summary>
    /// 解析动作输入字符串：== 转义为字面 =；= 前缀按表达式求值；否则走插值。
    /// </summary>
    public static object? ResolveInputString(
        string input,
        IReadOnlyDictionary<string, object?> variables,
        IExpressionEvaluator? evaluator = null,
        ICredentialStore? credentialStore = null)
    {
        if (input.StartsWith("==", StringComparison.Ordinal))
        {
            return input[1..];
        }

        if (CredentialReference.IsReference(input))
        {
            return CredentialReference.ResolvePassword(input, credentialStore);
        }

        if (input.StartsWith('=') && evaluator is not null)
        {
            return evaluator.Evaluate(input[1..].Trim(), variables);
        }

        if (TryGetSinglePlaceholder(input, out var placeholder))
        {
            return ResolvePlaceholderValue(placeholder, variables, evaluator);
        }

        return ResolveString(input, variables, evaluator);
    }

    private static bool TryGetSinglePlaceholder(string input, out string expression)
    {
        var match = PlaceholderRegex.Match(input);
        if (match.Success && match.Index == 0 && match.Length == input.Length)
        {
            expression = match.Groups["expr"].Value.Trim();
            return true;
        }

        expression = string.Empty;
        return false;
    }

    private static object? ResolvePlaceholderValue(
        string expression,
        IReadOnlyDictionary<string, object?> variables,
        IExpressionEvaluator? evaluator)
    {
        if (evaluator is not null)
        {
            try
            {
                return evaluator.Evaluate(expression, variables);
            }
            catch (RpaExpressionException) when (SimpleIdentifierRegex.IsMatch(expression))
            {
            }
        }

        if (!variables.TryGetValue(expression, out var value))
        {
            throw new KeyNotFoundException($"{ErrorCodes.VariableNotFound}:{expression}");
        }

        return value;
    }

    public static string ResolveString(
        string input,
        IReadOnlyDictionary<string, object?> variables,
        IExpressionEvaluator? evaluator = null)
    {
        return PlaceholderRegex.Replace(input, match =>
        {
            var expr = match.Groups["expr"].Value.Trim();

            if (evaluator is not null)
            {
                try
                {
                    return evaluator.Evaluate(expr, variables)?.ToString() ?? string.Empty;
                }
                catch (RpaExpressionException) when (SimpleIdentifierRegex.IsMatch(expr))
                {
                    // 回退：简单标识符走变量查找（兼容大小写不敏感字典）
                }
                catch (RpaExpressionException)
                {
                    throw;
                }
            }

            if (!variables.TryGetValue(expr, out var value))
            {
                throw new KeyNotFoundException($"{ErrorCodes.VariableNotFound}:{expr}");
            }

            return value?.ToString() ?? string.Empty;
        });
    }

    internal static object? UnwrapJsonElement(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.TryGetInt64(out var l) ? l : element.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            JsonValueKind.Undefined => null,
            JsonValueKind.Array => element.EnumerateArray().Select(UnwrapJsonElement).ToList(),
            JsonValueKind.Object => element.EnumerateObject().ToDictionary(
                p => p.Name,
                p => UnwrapJsonElement(p.Value),
                StringComparer.OrdinalIgnoreCase),
            _ => element.ToString()
        };
    }
}

public sealed class FlowRunner
{
    private readonly ActionRegistry _registry;
    private readonly ILogger<FlowRunner> _logger;
    private readonly IExpressionEvaluator _evaluator;
    private string? _currentFlowSourcePath;

    public FlowRunner(
        ActionRegistry registry,
        ILogger<FlowRunner>? logger = null,
        IExpressionEvaluator? evaluator = null)
    {
        _registry = registry;
        _logger = logger ?? NullLoggerFactory.Instance.CreateLogger<FlowRunner>();
        _evaluator = evaluator ?? new DynamicExpressoEvaluator();
    }

    public async Task<FlowRunResult> RunAsync(
        FlowDefinition definition,
        ExecutionContext? context = null,
        CancellationToken cancellationToken = default)
    {
        ValidateDefinition(definition);
        context ??= new ExecutionContext();

        using var flowScope = _logger.BeginScope(new Dictionary<string, object>
        {
            ["RunId"] = context.RunId,
            ["FlowId"] = definition.FlowId
        });

        FlowRunResult? runResult = null;
        var stepResultsOrigin = context.StepResults.Count;
        var previousSourcePath = _currentFlowSourcePath;
        _currentFlowSourcePath = definition.SourcePath;
        try
        {
            _logger.LogInformation("Flow started: {FlowName}, Steps={StepCount}, CallDepth={CallDepth}",
                definition.Name, definition.Steps.Count, context.CallDepth);
            await NotifyListenersAsync(context, l => l.OnFlowStartAsync(definition, context, cancellationToken));

            foreach (var kv in definition.Variables)
            {
                context.Variables[kv.Key] = VariableResolver.ResolveNode(kv.Value, context.Variables, _evaluator, context.CredentialStore);
            }

            if (context.VariableOverrides is not null)
            {
                foreach (var kv in context.VariableOverrides)
                {
                    context.Variables[kv.Key] = kv.Value;
                }
            }

            var startIndex = context.StartStepIndex
                ?? (context.StartStepId is not null
                    ? definition.Steps.FindIndex(s => s.Id == context.StartStepId)
                    : 0);
            if (startIndex < 0)
            {
                _logger.LogError("StartStepId '{StartStepId}' not found in flow steps", context.StartStepId);
                startIndex = 0;
            }

            for (var i = startIndex; i < definition.Steps.Count; i++)
            {
                if (context.StopRequested || cancellationToken.IsCancellationRequested)
                {
                    _logger.LogInformation("Flow stopped (StopRequested={StopRequested}, Cancelled={Cancelled})",
                        context.StopRequested, cancellationToken.IsCancellationRequested);
                    break;
                }

                await WaitForStepGateAsync(context, definition.Steps[i].Id, cancellationToken);
                var shouldStop = await ExecuteStepWithPolicyAsync(definition.Steps[i], context, cancellationToken);
                if (shouldStop)
                {
                    break;
                }
            }

            // 仅统计本次 RunAsync 新增的步骤（子流程共享 StepResults 时不能看父流程历史）
            var stepsThisRun = context.StepResults.Skip(stepResultsOrigin).ToList();
            var success = stepsThisRun.All(s => s.Handled || s.Status is StepStatus.Success or StepStatus.Skipped);
            _logger.LogInformation("Flow finished: {FlowName}, Success={Success}, TotalSteps={TotalSteps}",
                definition.Name, success, stepsThisRun.Count);

            runResult = new FlowRunResult
            {
                RunId = context.RunId,
                FlowId = definition.FlowId,
                FlowName = definition.Name,
                Success = success,
                Steps = stepsThisRun
            };

            await NotifyListenersAsync(context, l => l.OnFlowEndAsync(runResult, context, cancellationToken));
            return runResult;
        }
        finally
        {
            _currentFlowSourcePath = previousSourcePath;
            // 子流程共享 SharedState：仅根流程（CallDepth==0）负责释放
            if (context.CallDepth == 0)
            {
                await DisposeSharedStateAsync(context);
            }
        }
    }

    private async Task NotifyListenersAsync(ExecutionContext context, Func<IExecutionListener, Task> notify)
    {
        foreach (var listener in context.Listeners)
        {
            try
            {
                await notify(listener);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Listener {Type} failed", listener.GetType().Name);
            }
        }
    }

    private async Task DisposeSharedStateAsync(ExecutionContext context)
    {
        foreach (var value in context.SharedState.Values.ToList())
        {
            try
            {
                switch (value)
                {
                    case IAsyncDisposable asyncDisposable:
                        await asyncDisposable.DisposeAsync();
                        break;
                    case IDisposable disposable:
                        disposable.Dispose();
                        break;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "SharedState dispose failed");
            }
        }

        context.SharedState.Clear();
    }

    private static void ValidateDefinition(FlowDefinition definition)
    {
        if (string.IsNullOrWhiteSpace(definition.FlowId) || string.IsNullOrWhiteSpace(definition.Name))
        {
            throw new InvalidOperationException(ErrorCodes.InvalidDefinition);
        }
    }

    private static async Task WaitForStepGateAsync(ExecutionContext context, string stepId, CancellationToken cancellationToken)
    {
        context.OnBeforeStep?.Invoke(stepId);

        if (!context.StepMode && context.CheckBreakpoint?.Invoke(stepId) == true)
        {
            context.StepMode = true;
            context.OnBreakpointHit?.Invoke(stepId);
        }

        if (context.StepMode)
        {
            await context.StepGate.WaitAsync(cancellationToken);
        }
    }

    private async Task<bool> ExecuteStepWithPolicyAsync(
        FlowStep step,
        ExecutionContext context,
        CancellationToken cancellationToken)
    {
        var retries = Math.Max(0, step.Retry);
        var attempts = retries + 1;
        StepExecutionResult? lastResult = null;

        for (var i = 0; i < attempts; i++)
        {
            if (i > 0)
            {
                _logger.LogWarning("Step retry: {StepId}, Attempt={Attempt}/{MaxRetry}",
                    step.Id, i + 1, attempts);
            }

            lastResult = await ExecuteSingleStepAsync(step, context, cancellationToken);
            var isSuccess = lastResult.Status == StepStatus.Success;
            if (isSuccess)
            {
                return false;
            }

            if (i < attempts - 1 && context.StepResults.Count > 0)
            {
                context.StepResults.RemoveAt(context.StepResults.Count - 1);
            }
        }

        return step.OnError == OnErrorStrategy.Stop;
    }

    private async Task<StepExecutionResult> ExecuteSingleStepAsync(
        FlowStep step,
        ExecutionContext context,
        CancellationToken cancellationToken)
    {
        using var stepScope = _logger.BeginScope(new Dictionary<string, object>
        {
            ["StepId"] = step.Id,
            ["ActionName"] = step.Action ?? step.Type
        });

        _logger.LogDebug("Step started: {StepId}, Type={StepType}", step.Id, step.Type);

        var startedAt = DateTimeOffset.UtcNow;
        var watch = Stopwatch.StartNew();
        var result = new StepExecutionResult
        {
            StepId = step.Id,
            StepType = step.Type,
            StepName = string.IsNullOrWhiteSpace(step.Name) ? step.Id : step.Name,
            StartedAt = startedAt
        };

        await NotifyListenersAsync(context, l => l.OnBeforeStepAsync(step, context, cancellationToken));

        try
        {
            switch (step.Type.ToLowerInvariant())
            {
                case "if":
                    await ExecuteIfAsync(step, context, cancellationToken);
                    result.Status = StepStatus.Success;
                    break;
                case "foreach":
                    await ExecuteForEachAsync(step, context, cancellationToken);
                    result.Status = StepStatus.Success;
                    break;
                case "while":
                    await ExecuteWhileAsync(step, context, cancellationToken);
                    result.Status = StepStatus.Success;
                    break;
                case "invokeflow":
                    await ExecuteInvokeFlowAsync(step, context, result, cancellationToken);
                    break;
                case "trycatch":
                    await ExecuteTryCatchAsync(step, context, cancellationToken);
                    result.Status = StepStatus.Success;
                    break;
                default:
                    await ExecuteActionStepAsync(step, context, result, cancellationToken);
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            result.Status = StepStatus.Timeout;
            result.ErrorCode = ErrorCodes.Timeout;
            result.ErrorMessage = "Step timed out or was cancelled.";
            _logger.LogWarning("Step timed out: {StepId}", step.Id);
        }
        catch (Exception ex)
        {
            result.Status = StepStatus.Failed;
            result.ErrorCode = ex switch
            {
                CredentialStoreException credentialError => credentialError.ErrorCode,
                _ when ex.Message.StartsWith(ErrorCodes.MaxIterations, StringComparison.Ordinal) => ErrorCodes.MaxIterations,
                _ => ErrorCodes.ActionFailed
            };
            result.ErrorMessage = ex.Message;
            _logger.LogError(ex, "Step failed: {StepId}", step.Id);
        }
        finally
        {
            watch.Stop();
            result.DurationMs = watch.ElapsedMilliseconds;
            result.EndedAt = DateTimeOffset.UtcNow;
            result.InputSnapshot = SnapshotSanitizer.Sanitize(result.InputSnapshot);
            result.OutputSnapshot = SnapshotSanitizer.Sanitize(result.OutputSnapshot);
            result.VariableSnapshot = SnapshotSanitizer.Sanitize(
                new Dictionary<string, object?>(context.Variables, StringComparer.OrdinalIgnoreCase));

            _logger.LogInformation("Step completed: {StepId}, Status={Status}, Duration={DurationMs}ms",
                step.Id, result.Status, result.DurationMs);

            context.StepResults.Add(result);
            context.OnStepCompleted?.Invoke(result);
            await NotifyListenersAsync(context, l => l.OnAfterStepAsync(step, result, context, cancellationToken));
        }

        return result;
    }

    private async Task ExecuteActionStepAsync(
        FlowStep step,
        ExecutionContext context,
        StepExecutionResult stepResult,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(step.Action))
        {
            throw new InvalidOperationException($"Step '{step.Id}' must specify action.");
        }

        var resolvedInputs = ResolveInputs(step.Inputs, context.Variables, context.CredentialStore);
        stepResult.InputSnapshot = resolvedInputs;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(1, step.TimeoutMs)));
        var handler = _registry.Resolve(step.Action);
        var actionResult = await handler.ExecuteAsync(
            new ActionRequest
            {
                StepId = step.Id,
                StepName = step.Name,
                TimeoutMs = step.TimeoutMs,
                Inputs = resolvedInputs,
                Variables = new Dictionary<string, object?>(context.Variables, StringComparer.OrdinalIgnoreCase),
                SharedState = context.SharedState,
                Logger = _logger
            },
            timeoutCts.Token);

        if (!actionResult.Success)
        {
            stepResult.Status = StepStatus.Failed;
            stepResult.ErrorCode = actionResult.ErrorCode ?? ErrorCodes.ActionFailed;
            stepResult.ErrorMessage = actionResult.ErrorMessage ?? "Action failed.";
            stepResult.OutputSnapshot = actionResult.Outputs;
            stepResult.Diagnostics = actionResult.Diagnostics;
            return;
        }

        if (actionResult.VariableWrites is not null)
        {
            foreach (var write in actionResult.VariableWrites)
            {
                context.Variables[write.Key] = write.Value;
            }
        }

        if (actionResult.ControlSignal != FlowControlSignal.None)
        {
            if (context.LoopDepth <= 0)
            {
                stepResult.Status = StepStatus.Failed;
                stepResult.ErrorCode = ErrorCodes.ControlOutsideLoop;
                stepResult.ErrorMessage = $"'{actionResult.ControlSignal}' is only valid inside ForEach/While.";
                stepResult.OutputSnapshot = actionResult.Outputs;
                return;
            }

            context.SetControlSignal(actionResult.ControlSignal);
        }

        stepResult.Status = StepStatus.Success;
        stepResult.OutputSnapshot = actionResult.Outputs;
        ApplyOutputs(step, actionResult, context);
    }

    private async Task ExecuteIfAsync(FlowStep step, ExecutionContext context, CancellationToken cancellationToken)
    {
        if (!step.Inputs.TryGetValue("condition", out var conditionNode))
        {
            throw new InvalidOperationException("If step requires inputs.condition.");
        }

        var value = ConvertToBoolean(EvaluateConditionNode(conditionNode, context.Variables, context.CredentialStore));
        var branch = value ? step.ThenSteps : step.ElseSteps;

        foreach (var child in branch)
        {
            if (context.PeekControlSignal() != FlowControlSignal.None)
            {
                break;
            }

            await WaitForStepGateAsync(context, child.Id, cancellationToken);
            var shouldStop = await ExecuteStepWithPolicyAsync(child, context, cancellationToken);
            if (shouldStop)
            {
                break;
            }
        }
    }

    private async Task ExecuteForEachAsync(FlowStep step, ExecutionContext context, CancellationToken cancellationToken)
    {
        if (!step.Inputs.TryGetValue("items", out var itemsNode))
        {
            throw new InvalidOperationException("ForEach step requires inputs.items.");
        }

        var resolved = VariableResolver.ResolveNode(itemsNode, context.Variables, _evaluator, context.CredentialStore);
        if (resolved is string || resolved is not System.Collections.IEnumerable enumerable)
        {
            throw new InvalidOperationException("ForEach inputs.items must be array.");
        }

        var items = enumerable.Cast<object?>();

        var variableName = "CurrentItem";
        if (step.Inputs.TryGetValue("itemName", out var itemNameNode))
        {
            variableName = VariableResolver.ResolveNode(itemNameNode, context.Variables, _evaluator, context.CredentialStore)?.ToString() ?? variableName;
        }

        string? indexName = null;
        if (step.Inputs.TryGetValue("indexName", out var indexNameNode))
        {
            indexName = VariableResolver.ResolveNode(indexNameNode, context.Variables, _evaluator, context.CredentialStore)?.ToString();
            if (string.IsNullOrWhiteSpace(indexName))
            {
                indexName = null;
            }
        }

        context.LoopDepth++;
        try
        {
            var index = 0;
            foreach (var item in items)
            {
                context.Variables[variableName] = item;
                if (indexName is not null)
                {
                    context.Variables[indexName] = index;
                }

                foreach (var child in step.BodySteps)
                {
                    await WaitForStepGateAsync(context, child.Id, cancellationToken);
                    var shouldStop = await ExecuteStepWithPolicyAsync(child, context, cancellationToken);
                    if (shouldStop)
                    {
                        return;
                    }

                    var signal = context.PeekControlSignal();
                    if (signal == FlowControlSignal.Break)
                    {
                        context.ConsumeControlSignal();
                        return;
                    }

                    if (signal == FlowControlSignal.Continue)
                    {
                        context.ConsumeControlSignal();
                        break;
                    }
                }

                index++;
            }
        }
        finally
        {
            context.LoopDepth--;
        }
    }

    private async Task ExecuteWhileAsync(FlowStep step, ExecutionContext context, CancellationToken cancellationToken)
    {
        if (!step.Inputs.TryGetValue("condition", out var conditionNode))
        {
            throw new InvalidOperationException("While step requires inputs.condition.");
        }

        var maxIterations = 10_000;
        if (step.Inputs.TryGetValue("maxIterations", out var maxNode))
        {
            var resolvedMax = VariableResolver.ResolveNode(maxNode, context.Variables, _evaluator, context.CredentialStore);
            maxIterations = Math.Max(1, Convert.ToInt32(resolvedMax));
        }

        context.LoopDepth++;
        try
        {
            var iterations = 0;
            while (true)
            {
                if (context.StopRequested || cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                if (!ConvertToBoolean(EvaluateConditionNode(conditionNode, context.Variables, context.CredentialStore)))
                {
                    break;
                }

                if (iterations >= maxIterations)
                {
                    throw new InvalidOperationException(
                        $"{ErrorCodes.MaxIterations}: While exceeded maxIterations={maxIterations}.");
                }

                iterations++;

                foreach (var child in step.BodySteps)
                {
                    await WaitForStepGateAsync(context, child.Id, cancellationToken);
                    var shouldStop = await ExecuteStepWithPolicyAsync(child, context, cancellationToken);
                    if (shouldStop)
                    {
                        return;
                    }

                    var signal = context.PeekControlSignal();
                    if (signal == FlowControlSignal.Break)
                    {
                        context.ConsumeControlSignal();
                        return;
                    }

                    if (signal == FlowControlSignal.Continue)
                    {
                        context.ConsumeControlSignal();
                        break;
                    }
                }
            }
        }
        finally
        {
            context.LoopDepth--;
        }
    }

    private async Task ExecuteTryCatchAsync(FlowStep step, ExecutionContext context, CancellationToken cancellationToken)
    {
        var shouldRunCatch = false;
        var tryOrigin = context.StepResults.Count;
        try
        {
            foreach (var child in step.TrySteps)
            {
                if (context.PeekControlSignal() != FlowControlSignal.None)
                {
                    break;
                }

                await WaitForStepGateAsync(context, child.Id, cancellationToken);
                var shouldStop = await ExecuteStepWithPolicyAsync(child, context, cancellationToken);
                if (shouldStop)
                {
                    shouldRunCatch = true;
                    break;
                }
            }
        }
        catch
        {
            shouldRunCatch = true;
        }

        if (shouldRunCatch)
        {
            var catchFailed = false;
            foreach (var child in step.CatchSteps)
            {
                if (context.PeekControlSignal() != FlowControlSignal.None)
                {
                    break;
                }

                await WaitForStepGateAsync(context, child.Id, cancellationToken);
                var shouldStop = await ExecuteStepWithPolicyAsync(child, context, cancellationToken);
                if (shouldStop)
                {
                    catchFailed = true;
                    break;
                }
            }

            if (!catchFailed)
            {
                for (var i = tryOrigin; i < context.StepResults.Count; i++)
                {
                    var result = context.StepResults[i];
                    if (result.Status is StepStatus.Failed or StepStatus.Timeout)
                    {
                        result.Handled = true;
                    }
                }
            }
        }
    }

    private async Task ExecuteInvokeFlowAsync(
        FlowStep step,
        ExecutionContext context,
        StepExecutionResult stepResult,
        CancellationToken cancellationToken)
    {
        if (context.FlowLoader is null)
        {
            stepResult.Status = StepStatus.Failed;
            stepResult.ErrorCode = ErrorCodes.FlowLoaderNotConfigured;
            stepResult.ErrorMessage = "ExecutionContext.FlowLoader is not configured.";
            return;
        }

        if (context.CallDepth >= ExecutionContext.MaxCallDepth)
        {
            stepResult.Status = StepStatus.Failed;
            stepResult.ErrorCode = ErrorCodes.FlowMaxDepth;
            stepResult.ErrorMessage =
                $"{ErrorCodes.FlowMaxDepth}: InvokeFlow exceeded max depth {ExecutionContext.MaxCallDepth}.";
            return;
        }

        if (!step.Inputs.TryGetValue("flowPath", out var flowPathNode) || flowPathNode is null)
        {
            throw new InvalidOperationException("InvokeFlow step requires inputs.flowPath.");
        }

        var flowPath = VariableResolver.ResolveNode(flowPathNode, context.Variables, _evaluator, context.CredentialStore)?.ToString();
        if (string.IsNullOrWhiteSpace(flowPath))
        {
            throw new InvalidOperationException("InvokeFlow inputs.flowPath resolved to empty.");
        }

        var parentDir = string.IsNullOrWhiteSpace(_currentFlowSourcePath)
            ? null
            : Path.GetDirectoryName(Path.GetFullPath(_currentFlowSourcePath));
        var resolvedPath = ResolveSubflowPath(flowPath, parentDir, context.FlowRoot);

        Dictionary<string, object?>? overrides = null;
        if (step.Inputs.TryGetValue("variables", out var variablesNode) && variablesNode is not null)
        {
            var resolved = VariableResolver.ResolveNode(variablesNode, context.Variables, _evaluator, context.CredentialStore);
            if (resolved is Dictionary<string, object?> dict)
            {
                overrides = dict;
            }
            else if (resolved is IDictionary<string, object?> idict)
            {
                overrides = new Dictionary<string, object?>(idict, StringComparer.OrdinalIgnoreCase);
            }
            else
            {
                throw new InvalidOperationException("InvokeFlow inputs.variables must be an object.");
            }
        }

        stepResult.InputSnapshot = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["flowPath"] = resolvedPath,
            ["variables"] = overrides
        };

        var childFlow = await context.FlowLoader(resolvedPath, cancellationToken);
        childFlow.SourcePath ??= Path.GetFullPath(resolvedPath);

        var childContext = new ExecutionContext
        {
            ParentRunId = context.RunId,
            SharedState = context.SharedState,
            StepResults = context.StepResults,
            Listeners = context.Listeners,
            StepMode = context.StepMode,
            StepGate = context.StepGate,
            CheckBreakpoint = context.CheckBreakpoint,
            OnBeforeStep = context.OnBeforeStep,
            OnBreakpointHit = context.OnBreakpointHit,
            OnStepCompleted = context.OnStepCompleted,
            FlowLoader = context.FlowLoader,
            FlowRoot = context.FlowRoot,
            CredentialStore = context.CredentialStore,
            VariableOverrides = overrides,
            CallDepth = context.CallDepth + 1,
            LoopDepth = context.LoopDepth
        };

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(1, step.TimeoutMs)));

        FlowRunResult childResult;
        try
        {
            childResult = await RunAsync(childFlow, childContext, timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            stepResult.Status = StepStatus.Timeout;
            stepResult.ErrorCode = ErrorCodes.Timeout;
            stepResult.ErrorMessage = "InvokeFlow timed out.";
            return;
        }

        foreach (var mapping in step.Outputs)
        {
            if (childContext.Variables.TryGetValue(mapping.Key, out var outputValue))
            {
                context.Variables[mapping.Value] = outputValue;
            }
        }

        stepResult.OutputSnapshot = step.Outputs.ToDictionary(
            kv => kv.Value,
            kv => context.Variables.TryGetValue(kv.Value, out var v) ? v : null,
            StringComparer.OrdinalIgnoreCase);

        if (childResult.Success)
        {
            stepResult.Status = StepStatus.Success;
            return;
        }

        var failed = childResult.Steps.FirstOrDefault(s =>
            s.Status is StepStatus.Failed or StepStatus.Timeout);
        stepResult.Status = StepStatus.Failed;
        stepResult.ErrorCode = ErrorCodes.SubflowFailed;
        stepResult.ErrorMessage =
            $"Subflow '{childFlow.Name}' failed" +
            (failed is null ? "." : $" at step '{failed.StepId}': {failed.ErrorMessage}");
    }

    private object? EvaluateConditionNode(
        JsonNode? conditionNode,
        IReadOnlyDictionary<string, object?> variables,
        ICredentialStore? credentialStore)
    {
        // D2: 含 {{ 走插值+真值旧逻辑；否则整体按表达式求值
        if (conditionNode is JsonValue jsonValue &&
            jsonValue.TryGetValue<string>(out var conditionText) &&
            !conditionText.Contains("{{", StringComparison.Ordinal))
        {
            return _evaluator.Evaluate(conditionText, variables);
        }

        return VariableResolver.ResolveNode(conditionNode, variables, _evaluator, credentialStore);
    }

    private static string ResolveSubflowPath(string flowPath, string? parentSourceDirectory, string? flowRoot)
    {
        if (Path.IsPathRooted(flowPath))
        {
            return Path.GetFullPath(flowPath);
        }

        if (!string.IsNullOrWhiteSpace(flowRoot))
        {
            var rooted = Path.GetFullPath(Path.Combine(flowRoot, flowPath));
            if (File.Exists(rooted))
            {
                return rooted;
            }
        }

        var baseDir = !string.IsNullOrWhiteSpace(parentSourceDirectory)
            ? parentSourceDirectory
            : Directory.GetCurrentDirectory();
        return Path.GetFullPath(Path.Combine(baseDir, flowPath));
    }

    private Dictionary<string, object?> ResolveInputs(
        Dictionary<string, JsonNode?> inputs,
        Dictionary<string, object?> variables,
        ICredentialStore? credentialStore)
    {
        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in inputs)
        {
            result[kv.Key] = VariableResolver.ResolveNode(kv.Value, variables, _evaluator, credentialStore);
        }

        return result;
    }

    private static void ApplyOutputs(FlowStep step, ActionResult actionResult, ExecutionContext context)
    {
        foreach (var mapping in step.Outputs)
        {
            if (actionResult.Outputs.TryGetValue(mapping.Key, out var outputValue))
            {
                context.Variables[mapping.Value] = outputValue;
            }
        }
    }

    private static bool ConvertToBoolean(object? value)
    {
        return value switch
        {
            null => false,
            bool b => b,
            string s when bool.TryParse(s, out var parsed) => parsed,
            string s when int.TryParse(s, out var i) => i != 0,
            int i => i != 0,
            long i => i != 0,
            _ => true
        };
    }
}
