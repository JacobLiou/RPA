using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FlowEngine;
using Json.Schema;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Persistence;

public interface IFlowRepository
{
    Task SaveAsync(FlowDefinition definition, string path, CancellationToken cancellationToken = default);
    Task<FlowDefinition> LoadAsync(string path, CancellationToken cancellationToken = default);
}

public sealed class FlowJsonRepository : IFlowRepository
{
    private readonly JsonSerializerOptions _serializerOptions;
    private readonly JsonSchema _schema;
    private readonly ILogger<FlowJsonRepository> _logger;

    public FlowJsonRepository(string schemaPath, ILogger<FlowJsonRepository>? logger = null)
    {
        if (!File.Exists(schemaPath))
        {
            throw new FileNotFoundException("Schema file was not found.", schemaPath);
        }

        _serializerOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true
        };
        _serializerOptions.Converters.Add(new JsonStringEnumConverter());
        _schema = JsonSchema.FromText(File.ReadAllText(schemaPath));
        _logger = logger ?? NullLoggerFactory.Instance.CreateLogger<FlowJsonRepository>();
    }

    public async Task SaveAsync(FlowDefinition definition, string path, CancellationToken cancellationToken = default)
    {
        var json = JsonSerializer.Serialize(definition, _serializerOptions);
        Validate(json);
        await File.WriteAllTextAsync(path, json, cancellationToken);
        _logger.LogInformation("Flow saved: {FlowId} -> {Path}", definition.FlowId, path);
    }

    public async Task<FlowDefinition> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        _logger.LogDebug("Loading flow from: {Path}", path);
        var json = await File.ReadAllTextAsync(path, cancellationToken);
        Validate(json);
        var flow = JsonSerializer.Deserialize<FlowDefinition>(json, _serializerOptions);
        if (flow is null)
        {
            throw new InvalidOperationException("Unable to deserialize flow definition.");
        }

        flow.SourcePath = Path.GetFullPath(path);
        _logger.LogInformation("Flow loaded: {FlowId}, Name={FlowName}, Steps={StepCount}, SourcePath={SourcePath}",
            flow.FlowId, flow.Name, flow.Steps.Count, flow.SourcePath);
        return flow;
    }

    private void Validate(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var result = _schema.Evaluate(doc.RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List });
        if (!result.IsValid)
        {
            var details = result.Details?.Select(d => d.InstanceLocation.ToString()) ?? [];
            var message = $"Schema validation failed: {string.Join("; ", details)}";
            _logger.LogError("Schema validation failed for flow: {Details}", string.Join("; ", details));
            throw new InvalidOperationException(message);
        }
    }
}

public sealed class RunRecord
{
    public required string RunId { get; init; }
    public required string FlowId { get; init; }
    public required string FlowName { get; init; }
    public required DateTimeOffset FinishedAt { get; init; }
    public bool Success { get; init; }
    public required List<StepExecutionResult> Steps { get; init; }
}

public interface IRunReportWriter
{
    Task<string> WriteJsonAsync(FlowRunResult result, string directory, CancellationToken cancellationToken = default);
    Task<string> WriteMarkdownAsync(FlowRunResult result, string directory, CancellationToken cancellationToken = default);
}

public sealed class RunReportWriter : IRunReportWriter
{
    private readonly JsonSerializerOptions _serializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private readonly ILogger<RunReportWriter> _logger;

    public RunReportWriter(ILogger<RunReportWriter>? logger = null)
    {
        _logger = logger ?? NullLoggerFactory.Instance.CreateLogger<RunReportWriter>();
    }

    public async Task<string> WriteJsonAsync(FlowRunResult result, string directory, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(directory);
        var record = new RunRecord
        {
            RunId = result.RunId,
            FlowId = result.FlowId,
            FlowName = result.FlowName,
            Success = result.Success,
            FinishedAt = DateTimeOffset.UtcNow,
            Steps = result.Steps.Select(SanitizeStep).ToList()
        };
        var path = Path.Combine(directory, $"{result.RunId}.json");
        var content = JsonSerializer.Serialize(record, _serializerOptions);
        await File.WriteAllTextAsync(path, content, cancellationToken);
        _logger.LogInformation("JSON report written: {ReportPath}, RunId={RunId}", path, result.RunId);
        return path;
    }

    public async Task<string> WriteMarkdownAsync(FlowRunResult result, string directory, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(directory);
        var builder = new StringBuilder();
        builder.AppendLine($"# Run Report - {result.FlowName}");
        builder.AppendLine();
        builder.AppendLine($"- RunId: `{result.RunId}`");
        builder.AppendLine($"- Success: `{result.Success}`");
        builder.AppendLine($"- Steps: `{result.Steps.Count}`");
        builder.AppendLine();
        builder.AppendLine("| StepId | Type | Status | DurationMs | Error |");
        builder.AppendLine("|---|---|---|---:|---|");

        foreach (var step in result.Steps.Select(SanitizeStep))
        {
            var error = step.ErrorMessage?.Replace("|", "\\|") ?? string.Empty;
            builder.AppendLine($"| {step.StepId} | {step.StepType} | {step.Status} | {step.DurationMs} | {error} |");
        }

        var path = Path.Combine(directory, $"{result.RunId}.md");
        await File.WriteAllTextAsync(path, builder.ToString(), cancellationToken);
        _logger.LogInformation("Markdown report written: {ReportPath}, RunId={RunId}", path, result.RunId);
        return path;
    }

    private static StepExecutionResult SanitizeStep(StepExecutionResult step)
    {
        return new StepExecutionResult
        {
            StepId = step.StepId,
            StepType = step.StepType,
            StepName = step.StepName,
            Status = step.Status,
            DurationMs = step.DurationMs,
            InputSnapshot = SnapshotSanitizer.Sanitize(step.InputSnapshot),
            OutputSnapshot = SnapshotSanitizer.Sanitize(step.OutputSnapshot),
            VariableSnapshot = SnapshotSanitizer.Sanitize(step.VariableSnapshot),
            ErrorCode = step.ErrorCode,
            ErrorMessage = step.ErrorMessage,
            Diagnostics = SnapshotSanitizer.Sanitize(step.Diagnostics),
            StartedAt = step.StartedAt,
            EndedAt = step.EndedAt,
            Handled = step.Handled
        };
    }
}
