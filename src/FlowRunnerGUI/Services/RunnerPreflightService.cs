using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using ActionSdk;
using FlowEngine;
using Persistence;
using Runtime;
using ScriptHost;

namespace FlowRunnerGUI.Services;

public enum PreflightCheckStatus
{
    Passed,
    Skipped,
    Failed
}

public sealed record PreflightCheck(string Name, PreflightCheckStatus Status, string Message);

public sealed class RunnerPreflightReport
{
    public required IReadOnlyList<PreflightCheck> Checks { get; init; }
    public bool CanRun => Checks.All(check => check.Status != PreflightCheckStatus.Failed);

    public string ToDisplayText() => string.Join(Environment.NewLine, Checks.Select(check =>
        $"[{check.Status switch { PreflightCheckStatus.Passed => "通过", PreflightCheckStatus.Failed => "失败", _ => "跳过" }}] {check.Name}：{check.Message}"));
}

public sealed class RunnerPreflightService
{
    private readonly RuntimeOptions _options;

    public RunnerPreflightService(RuntimeOptions options)
    {
        _options = options;
    }

    public async Task<RunnerPreflightReport> CheckAsync(
        string packageDirectory,
        IReadOnlyDictionary<string, object?>? overrides = null,
        CancellationToken cancellationToken = default)
    {
        var checks = new List<PreflightCheck> { CheckDotNet() };
        FlowPackage package;
        try
        {
            var repository = new FlowPackageRepository(
                new FlowJsonRepository(_options.SchemaPath),
                _options.ManifestSchemaPath);
            package = await repository.LoadAsync(packageDirectory, cancellationToken);
        }
        catch (Exception ex)
        {
            checks.Add(new PreflightCheck("流程包", PreflightCheckStatus.Failed, ex.Message));
            return new RunnerPreflightReport { Checks = checks };
        }

        Dictionary<string, object?> values;
        try
        {
            var allowed = package.Manifest.Parameters.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var unknown = overrides?.Keys.FirstOrDefault(key => !allowed.Contains(key));
            if (unknown is not null)
            {
                throw new InvalidOperationException($"Parameter '{unknown}' is not declared by the package manifest.");
            }

            values = ReadFlowVariables(package.EntryFlow);
            foreach (var parameter in package.CreateRunParameters(overrides))
            {
                values[parameter.Key] = parameter.Value;
            }
        }
        catch (Exception ex)
        {
            checks.Add(new PreflightCheck("运行参数", PreflightCheckStatus.Failed, ex.Message));
            return new RunnerPreflightReport { Checks = checks };
        }

        var steps = EnumerateSteps(package.EntryFlow.Steps).ToList();
        var writeTargets = steps
            .Where(step => step.Action is "WriteCsv" or "WriteExcel" or "WriteFile" or "WebScreenshot" or "DesktopScreenshot")
            .Select(step => ResolveInput(step, "path", values))
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        checks.Add(package.Manifest.RequiredPacks.Contains("ActionBrowser", StringComparer.OrdinalIgnoreCase)
            ? CheckEdge()
            : Skipped("Edge", "当前流程包不使用浏览器动作"));

        var scriptSteps = steps.Where(step => step.Action == "RunScript").ToList();
        checks.Add(scriptSteps.Count > 0
            ? await CheckPythonAsync(cancellationToken)
            : Skipped("Python", "当前流程包不包含 RunScript"));

        foreach (var step in steps)
        {
            switch (step.Action)
            {
                case "WebNavigate":
                    CheckInputFile(checks, step, "url", package.PackageDirectory, values, writeTargets, allowRemoteUrl: true);
                    break;
                case "ReadCsv" or "ReadExcel" or "ReadFile" or "RunScript":
                    CheckInputFile(checks, step, step.Action == "RunScript" ? "scriptPath" : "path", package.PackageDirectory, values, writeTargets);
                    break;
                case "DesktopLaunch":
                    CheckDesktopClient(checks, step, package.PackageDirectory, values);
                    break;
                case "GetCredential":
                    CheckCredential(checks, step, values);
                    break;
            }
        }

        foreach (var output in package.Manifest.Outputs)
        {
            CheckOutput(checks, output.Name, package.PackageDirectory, values);
        }

        return new RunnerPreflightReport { Checks = checks };
    }

    private static PreflightCheck CheckDotNet()
    {
        var version = Environment.Version;
        return version.Major >= 9
            ? new PreflightCheck(".NET Desktop Runtime", PreflightCheckStatus.Passed, $"当前运行时 {version}")
            : new PreflightCheck(".NET Desktop Runtime", PreflightCheckStatus.Failed,
                $"当前运行时 {version}，请安装 .NET 9 Desktop Runtime");
    }

    private static PreflightCheck CheckEdge()
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        };
        var path = roots
            .Where(root => !string.IsNullOrWhiteSpace(root))
            .Select(root => Path.Combine(root, "Microsoft", "Edge", "Application", "msedge.exe"))
            .FirstOrDefault(File.Exists);
        return path is null
            ? new PreflightCheck("Microsoft Edge", PreflightCheckStatus.Failed, "未找到 msedge.exe，网页流需要安装 Edge")
            : new PreflightCheck("Microsoft Edge", PreflightCheckStatus.Passed, path);
    }

    private async Task<PreflightCheck> CheckPythonAsync(CancellationToken cancellationToken)
    {
        var command = PythonCommandResolver.Resolve(_options.PythonCommand);
        return await Task.Run(() =>
        {
            try
            {
                using var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = command,
                        Arguments = "--version",
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    }
                };
                process.Start();
                if (!process.WaitForExit(5000))
                {
                    process.Kill(true);
                    return new PreflightCheck("Python", PreflightCheckStatus.Failed, $"命令 {command} 检查超时");
                }

                var output = process.StandardOutput.ReadToEnd().Trim();
                var error = process.StandardError.ReadToEnd().Trim();
                return process.ExitCode == 0
                    ? new PreflightCheck("Python", PreflightCheckStatus.Passed,
                        string.IsNullOrWhiteSpace(output) ? command : output)
                    : new PreflightCheck("Python", PreflightCheckStatus.Failed,
                        string.IsNullOrWhiteSpace(error) ? $"命令 {command} 返回 {process.ExitCode}" : error);
            }
            catch (Exception ex)
            {
                return new PreflightCheck("Python", PreflightCheckStatus.Failed,
                    $"无法执行 {command}：{ex.Message}");
            }
        }, cancellationToken);
    }

    private void CheckCredential(
        List<PreflightCheck> checks,
        FlowStep step,
        IReadOnlyDictionary<string, object?> values)
    {
        var target = ResolveInput(step, "target", values);
        if (string.IsNullOrWhiteSpace(target))
        {
            checks.Add(new PreflightCheck($"凭据 ({step.Id})", PreflightCheckStatus.Failed, "无法解析 target"));
            return;
        }

        try
        {
            var store = _options.CredentialStore ?? new WindowsCredentialStore();
            _ = store.Get(target);
            checks.Add(new PreflightCheck($"凭据 ({step.Id})", PreflightCheckStatus.Passed, $"目标 {target} 可用"));
        }
        catch (CredentialStoreException ex)
        {
            checks.Add(new PreflightCheck($"凭据 ({step.Id})", PreflightCheckStatus.Failed, $"{ex.ErrorCode}: {ex.Message}"));
        }
        catch (Exception ex)
        {
            checks.Add(new PreflightCheck($"凭据 ({step.Id})", PreflightCheckStatus.Failed, ex.Message));
        }
    }

    private static void CheckDesktopClient(
        List<PreflightCheck> checks,
        FlowStep step,
        string packageRoot,
        IReadOnlyDictionary<string, object?> values)
    {
        var raw = ResolveInput(step, "fileName", values);
        var path = ResolveLocalPath(raw, packageRoot, allowRemoteUrl: false);
        if (path is null || !File.Exists(path))
        {
            checks.Add(new PreflightCheck($"客户端 ({step.Id})", PreflightCheckStatus.Failed,
                path is null ? "无法解析客户端路径" : $"文件不存在：{path}"));
            return;
        }

        checks.Add(new PreflightCheck($"客户端 ({step.Id})", PreflightCheckStatus.Passed, path!));
        var companions = new[]
        {
            Path.ChangeExtension(path, ".dll")!,
            Path.ChangeExtension(path, ".deps.json")!,
            Path.ChangeExtension(path, ".runtimeconfig.json")!
        };
        if (!companions.Any(File.Exists))
        {
            return;
        }

        foreach (var companion in companions)
        {
            checks.Add(new PreflightCheck(
                $"客户端依赖 ({Path.GetFileName(companion)})",
                File.Exists(companion) ? PreflightCheckStatus.Passed : PreflightCheckStatus.Failed,
                File.Exists(companion) ? companion : $"文件不存在：{companion}"));
        }
    }

    private static void CheckInputFile(
        List<PreflightCheck> checks,
        FlowStep step,
        string inputName,
        string packageRoot,
        IReadOnlyDictionary<string, object?> values,
        IReadOnlySet<string> writeTargets,
        bool allowRemoteUrl = false)
    {
        var raw = ResolveInput(step, inputName, values);
        if (raw is not null && writeTargets.Contains(raw))
        {
            checks.Add(Skipped($"输入 ({step.Id})", "由当前流程的前序步骤生成"));
            return;
        }

        if (allowRemoteUrl && Uri.TryCreate(raw, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "data")
        {
            checks.Add(new PreflightCheck($"输入 ({step.Id})", PreflightCheckStatus.Passed, $"使用 {uri.Scheme} 地址"));
            return;
        }

        var path = ResolveLocalPath(raw, packageRoot, allowRemoteUrl);
        checks.Add(path is not null && File.Exists(path)
            ? new PreflightCheck($"输入 ({step.Id})", PreflightCheckStatus.Passed, path!)
            : new PreflightCheck($"输入 ({step.Id})", PreflightCheckStatus.Failed,
                path is null ? $"无法解析 {inputName}" : $"文件不存在：{path}"));
    }

    private static void CheckOutput(
        List<PreflightCheck> checks,
        string name,
        string packageRoot,
        IReadOnlyDictionary<string, object?> values)
    {
        if (!values.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value?.ToString()))
        {
            checks.Add(new PreflightCheck($"输出 ({name})", PreflightCheckStatus.Failed, "未声明输出路径"));
            return;
        }

        try
        {
            var path = Path.GetFullPath(Path.IsPathRooted(value!.ToString()!)
                ? value.ToString()!
                : Path.Combine(packageRoot, value.ToString()!));
            if (Directory.Exists(path))
            {
                checks.Add(new PreflightCheck($"输出 ({name})", PreflightCheckStatus.Failed, $"输出路径是目录：{path}"));
                return;
            }

            var root = Path.GetPathRoot(path);
            checks.Add(!string.IsNullOrWhiteSpace(root) && Directory.Exists(root)
                ? new PreflightCheck($"输出 ({name})", PreflightCheckStatus.Passed, path)
                : new PreflightCheck($"输出 ({name})", PreflightCheckStatus.Failed, $"输出驱动器不可用：{path}"));
        }
        catch (Exception ex)
        {
            checks.Add(new PreflightCheck($"输出 ({name})", PreflightCheckStatus.Failed, ex.Message));
        }
    }

    private static Dictionary<string, object?> ReadFlowVariables(FlowDefinition flow)
    {
        var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var variable in flow.Variables)
        {
            if (variable.Value is JsonValue jsonValue && jsonValue.TryGetValue<string>(out var text))
            {
                values[variable.Key] = text;
            }
        }

        return values;
    }

    private static string? ResolveInput(
        FlowStep step,
        string inputName,
        IReadOnlyDictionary<string, object?> values)
    {
        if (!step.Inputs.TryGetValue(inputName, out var node) || node is null)
        {
            return null;
        }

        var text = node.ToString();
        if (text.StartsWith("{{", StringComparison.Ordinal) &&
            text.EndsWith("}}", StringComparison.Ordinal) &&
            text.Length > 4)
        {
            var name = text[2..^2].Trim();
            return values.TryGetValue(name, out var value) ? value?.ToString() : null;
        }

        return text.Contains("{{", StringComparison.Ordinal) ? null : text;
    }

    private static string? ResolveLocalPath(string? raw, string packageRoot, bool allowRemoteUrl)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        try
        {
            if (allowRemoteUrl && Uri.TryCreate(raw, UriKind.Absolute, out var uri) && uri.IsFile)
            {
                return uri.LocalPath;
            }

            return Path.GetFullPath(Path.IsPathRooted(raw)
                ? raw
                : Path.Combine(packageRoot, raw));
        }
        catch
        {
            return null;
        }
    }

    private static PreflightCheck Skipped(string name, string message) =>
        new(name, PreflightCheckStatus.Skipped, message);

    private static IEnumerable<FlowStep> EnumerateSteps(IEnumerable<FlowStep> steps)
    {
        foreach (var step in steps)
        {
            yield return step;
            foreach (var child in EnumerateSteps(step.ThenSteps)
                         .Concat(EnumerateSteps(step.ElseSteps))
                         .Concat(EnumerateSteps(step.BodySteps))
                         .Concat(EnumerateSteps(step.TrySteps))
                         .Concat(EnumerateSteps(step.CatchSteps)))
            {
                yield return child;
            }
        }
    }
}
