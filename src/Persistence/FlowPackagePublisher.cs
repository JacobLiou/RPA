using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ActionSdk;
using FlowEngine;

namespace Persistence;

public sealed class FlowPackagePublishRequest
{
    public required FlowDefinition Flow { get; init; }
    public required string OutputDirectory { get; init; }
    public string? SourceFlowPath { get; init; }
    public string? PackageId { get; init; }
    public string? Name { get; init; }
    public string? Version { get; init; }
    public IReadOnlyList<string>? AssetSearchRoots { get; init; }
}

public sealed class FlowPackagePublisher
{
    private readonly IFlowRepository _flows;
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public FlowPackagePublisher(IFlowRepository flows)
    {
        _flows = flows;
        _jsonOptions.Converters.Add(new JsonStringEnumConverter());
    }

    public async Task PublishAsync(FlowPackagePublishRequest request, CancellationToken cancellationToken = default)
    {
        var output = Path.GetFullPath(request.OutputDirectory);
        var sourcePath = request.SourceFlowPath ?? request.Flow.SourcePath;
        var working = Clone(request.Flow);
        working.SourcePath = sourcePath;

        PackageSecretScanner.ThrowIfSecretsFound(working);

        if (Directory.Exists(output))
        {
            foreach (var leftover in Directory.EnumerateFileSystemEntries(output))
            {
                if (Directory.Exists(leftover))
                {
                    Directory.Delete(leftover, recursive: true);
                }
                else
                {
                    File.Delete(leftover);
                }
            }
        }

        Directory.CreateDirectory(output);
        Directory.CreateDirectory(Path.Combine(output, "flows"));
        Directory.CreateDirectory(Path.Combine(output, "assets"));

        var searchRoots = BuildSearchRoots(request, sourcePath);
        await CopyInvokeFlowChildrenAsync(working, sourcePath, output, searchRoots, cancellationToken);
        RewriteAssetPaths(working, output, searchRoots);

        var entryPath = Path.Combine(output, "flows", "main.json");
        await _flows.SaveAsync(working, entryPath, cancellationToken);

        var manifest = new FlowPackageManifest
        {
            PackageId = string.IsNullOrWhiteSpace(request.PackageId) ? working.FlowId : request.PackageId,
            Name = string.IsNullOrWhiteSpace(request.Name) ? working.Name : request.Name,
            Version = string.IsNullOrWhiteSpace(request.Version) ? working.Version : request.Version,
            EntryFlow = "flows/main.json",
            RequiredPacks = InferRequiredPacks(working),
            Parameters = InferParameters(working),
            Outputs = InferOutputs(working)
        };

        var manifestJson = JsonSerializer.Serialize(manifest, _jsonOptions);
        await File.WriteAllTextAsync(Path.Combine(output, "manifest.json"), manifestJson, cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(output, "README.md"), BuildReadme(manifest), cancellationToken);
    }

    private async Task CopyInvokeFlowChildrenAsync(
        FlowDefinition flow,
        string? sourcePath,
        string packageRoot,
        IReadOnlyList<string> searchRoots,
        CancellationToken cancellationToken)
    {
        var copied = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var step in EnumerateSteps(flow.Steps))
        {
            if (!step.Type.Equals("InvokeFlow", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!step.Inputs.TryGetValue("flowPath", out var pathNode) || pathNode is null)
            {
                throw new InvalidOperationException($"InvokeFlow step '{step.Id}' is missing flowPath.");
            }

            var relative = pathNode.ToString() ?? string.Empty;
            var resolved = ResolveExistingPath(relative, sourcePath, searchRoots)
                           ?? throw new FileNotFoundException($"Subflow '{relative}' was not found for publish.", relative);

            if (!copied.TryGetValue(resolved, out var packagedRelative))
            {
                var child = await _flows.LoadAsync(resolved, cancellationToken);
                PackageSecretScanner.ThrowIfSecretsFound(child);
                await CopyInvokeFlowChildrenAsync(child, resolved, packageRoot, searchRoots, cancellationToken);
                RewriteAssetPaths(child, packageRoot, searchRoots);

                var fileName = Path.GetFileName(resolved);
                packagedRelative = "flows/" + fileName;
                var destination = Path.Combine(packageRoot, "flows", fileName);
                if (File.Exists(destination) && !PathsEqual(destination, resolved))
                {
                    fileName = $"{child.FlowId}-{fileName}";
                    packagedRelative = "flows/" + fileName;
                    destination = Path.Combine(packageRoot, "flows", fileName);
                }

                await _flows.SaveAsync(child, destination, cancellationToken);
                copied[resolved] = packagedRelative;
            }

            step.Inputs["flowPath"] = JsonValue.Create(packagedRelative);
        }
    }

    private static void RewriteAssetPaths(FlowDefinition flow, string packageRoot, IReadOnlyList<string> searchRoots)
    {
        var writeTargets = CollectWriteTargets(flow);
        var inputVariables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var step in EnumerateSteps(flow.Steps))
        {
            if (!IsReadSideAction(step.Action))
            {
                continue;
            }

            foreach (var key in step.Inputs.Keys.ToList())
            {
                if (!IsAssetInputKey(key) || step.Inputs[key] is not JsonValue value || !value.TryGetValue<string>(out var text))
                {
                    continue;
                }

                if (TryGetPlaceholderName(text, out var variableName))
                {
                    if (!writeTargets.Contains(variableName))
                    {
                        inputVariables.Add(variableName);
                    }

                    continue;
                }

                if (!writeTargets.Contains(text))
                {
                    step.Inputs[key] = JsonValue.Create(CopyAssetIfPresent(text, packageRoot, searchRoots, flow.SourcePath));
                }
            }
        }

        foreach (var key in inputVariables)
        {
            if (flow.Variables.TryGetValue(key, out var node) &&
                node is JsonValue value &&
                value.TryGetValue<string>(out var text))
            {
                flow.Variables[key] = JsonValue.Create(CopyAssetIfPresent(text, packageRoot, searchRoots, flow.SourcePath));
            }
        }
    }

    private static HashSet<string> CollectWriteTargets(FlowDefinition flow)
    {
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var step in EnumerateSteps(flow.Steps))
        {
            if (step.Action is not ("WriteCsv" or "WriteExcel" or "WriteFile" or "WebScreenshot" or "DesktopScreenshot"))
            {
                continue;
            }

            if (step.Inputs.TryGetValue("path", out var node) &&
                node is JsonValue value &&
                value.TryGetValue<string>(out var text))
            {
                if (TryGetPlaceholderName(text, out var variableName))
                {
                    targets.Add(variableName);
                }
                else
                {
                    targets.Add(text);
                }
            }
        }

        return targets;
    }

    private static bool IsReadSideAction(string? action)
    {
        if (string.IsNullOrWhiteSpace(action))
        {
            return false;
        }

        return action is "ReadCsv" or "ReadExcel" or "ReadFile" or "RunScript" or "DesktopLaunch" or "WebNavigate";
    }

    private static bool IsAssetInputKey(string key) =>
        key.Equals("path", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("scriptPath", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("fileName", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("url", StringComparison.OrdinalIgnoreCase);

    private static bool TryGetPlaceholderName(string text, out string name)
    {
        name = string.Empty;
        if (text.StartsWith("{{", StringComparison.Ordinal) && text.EndsWith("}}", StringComparison.Ordinal) && text.Length > 4)
        {
            name = text[2..^2].Trim();
            return name.Length > 0 && !name.Contains('.', StringComparison.Ordinal);
        }

        return false;
    }

    private static string CopyAssetIfPresent(string value, string packageRoot, IReadOnlyList<string> searchRoots, string? sourcePath)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Contains("{{", StringComparison.Ordinal) || value.StartsWith('='))
        {
            return value;
        }

        var resolved = ResolveExistingPath(value, sourcePath, searchRoots);
        if (resolved is null || Directory.Exists(resolved))
        {
            return value;
        }

        var fileName = Path.GetFileName(resolved);
        var destination = Path.Combine(packageRoot, "assets", fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        if (!File.Exists(destination))
        {
            File.Copy(resolved, destination);
        }

        if (resolved.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var suffix in new[] { ".dll", ".deps.json", ".runtimeconfig.json" })
            {
                var companion = Path.ChangeExtension(resolved, suffix);
                var companionDestination = Path.Combine(packageRoot, "assets", Path.GetFileName(companion));
                if (File.Exists(companion) && !File.Exists(companionDestination))
                {
                    File.Copy(companion, companionDestination);
                }
            }
        }

        return "assets/" + fileName;
    }

    private static string? ResolveExistingPath(string path, string? sourcePath, IReadOnlyList<string> searchRoots)
    {
        if (Path.IsPathRooted(path) && File.Exists(path))
        {
            return Path.GetFullPath(path);
        }

        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(sourcePath))
        {
            var sourceDir = Path.GetDirectoryName(Path.GetFullPath(sourcePath));
            if (!string.IsNullOrWhiteSpace(sourceDir))
            {
                candidates.Add(Path.GetFullPath(Path.Combine(sourceDir, path)));
            }
        }

        foreach (var root in searchRoots)
        {
            candidates.Add(Path.GetFullPath(Path.Combine(root, path)));
        }

        candidates.Add(Path.GetFullPath(path));
        return candidates.FirstOrDefault(File.Exists);
    }

    private static List<string> InferRequiredPacks(FlowDefinition flow)
    {
        var packs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ActionBuiltin" };
        foreach (var step in EnumerateSteps(flow.Steps))
        {
            var action = step.Action ?? string.Empty;
            if (action.StartsWith("Browser", StringComparison.OrdinalIgnoreCase) ||
                action.StartsWith("Web", StringComparison.OrdinalIgnoreCase))
            {
                packs.Add("ActionBrowser");
            }
            else if (action is "ReadCsv" or "WriteCsv" or "ReadExcel" or "WriteExcel")
            {
                packs.Add("ActionData");
            }
            else if (action.StartsWith("Desktop", StringComparison.OrdinalIgnoreCase))
            {
                packs.Add("ActionDesktop");
            }
            else if (action.Equals("RunScript", StringComparison.OrdinalIgnoreCase))
            {
                packs.Add("ScriptHost");
            }
        }

        return packs.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<FlowPackageParameter> InferParameters(FlowDefinition flow)
    {
        var parameters = new List<FlowPackageParameter>();
        foreach (var kv in flow.Variables)
        {
            if (SensitiveKeys.IsSensitive(kv.Key) || kv.Value is not JsonValue value)
            {
                continue;
            }

            string? defaultValue = null;
            if (value.TryGetValue<string>(out var text))
            {
                defaultValue = text;
            }
            else if (value.TryGetValue<bool>(out var flag))
            {
                defaultValue = flag ? "true" : "false";
            }
            else if (value.TryGetValue<long>(out var integer))
            {
                defaultValue = integer.ToString();
            }
            else if (value.TryGetValue<double>(out var number))
            {
                defaultValue = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            if (defaultValue is not null)
            {
                parameters.Add(new FlowPackageParameter
                {
                    Name = kv.Key,
                    Type = "string",
                    Required = false,
                    Description = kv.Key,
                    DefaultValue = defaultValue
                });
            }
        }

        return parameters;
    }

    private static List<FlowPackageOutput> InferOutputs(FlowDefinition flow)
    {
        return flow.Variables.Keys
            .Where(name => name.Contains("Output", StringComparison.OrdinalIgnoreCase) ||
                           name.Contains("Export", StringComparison.OrdinalIgnoreCase) ||
                           name.Contains("Report", StringComparison.OrdinalIgnoreCase) ||
                           name.Contains("Screenshot", StringComparison.OrdinalIgnoreCase))
            .Select(name => new FlowPackageOutput { Name = name, Description = name })
            .ToList();
    }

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

    private static List<string> BuildSearchRoots(FlowPackagePublishRequest request, string? sourcePath)
    {
        var roots = new List<string>();
        if (request.AssetSearchRoots is not null)
        {
            roots.AddRange(request.AssetSearchRoots.Where(r => !string.IsNullOrWhiteSpace(r)));
        }

        if (!string.IsNullOrWhiteSpace(sourcePath))
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(sourcePath));
            if (!string.IsNullOrWhiteSpace(dir))
            {
                roots.Add(dir);
            }
        }

        roots.Add(Directory.GetCurrentDirectory());
        return roots.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private FlowDefinition Clone(FlowDefinition flow)
    {
        var json = JsonSerializer.Serialize(flow, _jsonOptions);
        return JsonSerializer.Deserialize<FlowDefinition>(json, _jsonOptions)
               ?? throw new InvalidOperationException("Unable to clone flow for publish.");
    }

    private static string BuildReadme(FlowPackageManifest manifest)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"# {manifest.Name}");
        builder.AppendLine();
        builder.AppendLine($"Package: `{manifest.PackageId}`  ");
        builder.AppendLine($"Version: `{manifest.Version}`");
        builder.AppendLine();
        builder.AppendLine("操作员使用 Runner 或 CLI 运行本目录包，填写 manifest 声明的参数后启动。");
        builder.AppendLine();
        builder.AppendLine("```powershell");
        builder.AppendLine($"FlowRunnerCli run-package <this-directory>");
        builder.AppendLine("```");
        return builder.ToString();
    }

    private static bool PathsEqual(string left, string right) =>
        string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
}

internal static class PackageSecretScanner
{
    public static void ThrowIfSecretsFound(FlowDefinition flow)
    {
        foreach (var kv in flow.Variables)
        {
            Check(kv.Key, kv.Value, $"variables.{kv.Key}");
        }

        foreach (var step in Enumerate(flow.Steps))
        {
            foreach (var kv in step.Inputs)
            {
                Check(kv.Key, kv.Value, $"{step.Id}.{kv.Key}");
            }
        }
    }

    private static void Check(string key, JsonNode? node, string location)
    {
        if (node is JsonObject obj)
        {
            foreach (var kv in obj)
            {
                Check(kv.Key, kv.Value, $"{location}.{kv.Key}");
            }

            return;
        }

        if (node is JsonArray array)
        {
            for (var i = 0; i < array.Count; i++)
            {
                Check(key, array[i], $"{location}[{i}]");
            }

            return;
        }

        if (!SensitiveKeys.IsSensitive(key) || node is null)
        {
            return;
        }

        var text = node is JsonValue jsonValue && jsonValue.TryGetValue<string>(out var stringValue)
            ? stringValue
            : node.ToJsonString().Trim('"');
        if (string.IsNullOrWhiteSpace(text) || text.StartsWith("credential:", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        throw new InvalidOperationException($"Package publish rejected plaintext secret at '{location}'.");
    }

    private static IEnumerable<FlowStep> Enumerate(IEnumerable<FlowStep> steps)
    {
        foreach (var step in steps)
        {
            yield return step;
            foreach (var child in Enumerate(step.ThenSteps)
                         .Concat(Enumerate(step.ElseSteps))
                         .Concat(Enumerate(step.BodySteps))
                         .Concat(Enumerate(step.TrySteps))
                         .Concat(Enumerate(step.CatchSteps)))
            {
                yield return child;
            }
        }
    }
}
