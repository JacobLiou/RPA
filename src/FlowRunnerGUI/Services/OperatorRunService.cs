using System.IO;
using FlowEngine;
using Persistence;
using Runtime;

namespace FlowRunnerGUI.Services;

/// <summary>一次操作员运行的结果摘要。</summary>
public sealed class OperatorRunOutcome
{
    public required bool Success { get; init; }
    public required string FlowName { get; init; }
    public string? RunId { get; init; }
    public List<string> OutputFiles { get; init; } = [];
    public string? OperatorMessage { get; init; }
    public string? ReportPath { get; init; }
}

/// <summary>
/// 操作员运行入口：加载已发布目录包、合并运行参数、执行并生成
/// 操作员可读的结果摘要（成功/失败、输出文件、可行动失败原因、诊断报告路径）。
/// </summary>
public sealed class OperatorRunService : IDisposable
{
    private readonly RuntimeHost _runtime;

    public OperatorRunService(RuntimeOptions options)
    {
        _runtime = new RuntimeHost(options);
    }

    public async Task<OperatorRunOutcome> RunPackageAsync(
        string packageDirectory,
        IReadOnlyDictionary<string, object?>? overrides,
        string reportDirectory,
        CancellationToken cancellationToken = default)
    {
        FlowPackage? package = null;
        try
        {
            package = await _runtime.LoadPackageAsync(packageDirectory, cancellationToken);
            var run = await _runtime.RunPackageAsync(packageDirectory, new RuntimeRunRequest
            {
                Parameters = overrides is null
                    ? null
                    : new Dictionary<string, object?>(overrides, StringComparer.OrdinalIgnoreCase),
                ReportDirectory = reportDirectory
            }, cancellationToken);

            return new OperatorRunOutcome
            {
                Success = run.Result.Success,
                FlowName = run.Result.FlowName,
                RunId = run.Result.RunId,
                OutputFiles = ResolveOutputFiles(package, run.Context),
                OperatorMessage = run.Result.Success ? null : BuildFailureMessage(run.Result),
                ReportPath = run.MarkdownReportPath ?? run.JsonReportPath
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new OperatorRunOutcome
            {
                Success = false,
                FlowName = package?.Manifest.Name ?? Path.GetFileName(packageDirectory),
                OperatorMessage = $"无法完成运行：{ex.Message}。请检查运行参数，或联系工程师处理。"
            };
        }
    }

    private static List<string> ResolveOutputFiles(FlowPackage package, FlowEngine.ExecutionContext context)
    {
        var files = new List<string>();
        foreach (var output in package.Manifest.Outputs)
        {
            if (!context.Variables.TryGetValue(output.Name, out var value))
            {
                continue;
            }

            var path = value?.ToString();
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            var fullPath = Path.IsPathRooted(path)
                ? path
                : Path.GetFullPath(Path.Combine(package.PackageDirectory, path));
            if (File.Exists(fullPath) && !files.Contains(fullPath, StringComparer.OrdinalIgnoreCase))
            {
                files.Add(fullPath);
            }
        }

        return files;
    }

    private static string BuildFailureMessage(FlowRunResult result)
    {
        var failed = result.Steps.FirstOrDefault(s => s.Status == StepStatus.Failed && !s.Handled);
        if (failed is null)
        {
            return $"「{result.FlowName}」未能完成。请联系工程师并附上本次报告。";
        }

        var reason = failed.ErrorMessage ?? failed.ErrorCode ?? "未知错误";
        return $"「{result.FlowName}」运行失败：步骤「{failed.StepName}」（{failed.StepId}）出错：{reason}。请联系工程师并附上本次报告。";
    }

    public void Dispose() => _runtime.Dispose();
}
