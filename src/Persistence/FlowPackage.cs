using System.Text.Json;
using System.Text.Json.Serialization;
using FlowEngine;
using Json.Schema;

namespace Persistence;

public sealed class FlowPackageManifest
{
    public required string PackageId { get; init; }
    public required string Name { get; init; }
    public required string Version { get; init; }
    public required string EntryFlow { get; init; }
    public List<string> RequiredPacks { get; init; } = [];
    public List<FlowPackageParameter> Parameters { get; init; } = [];
    public List<FlowPackageOutput> Outputs { get; init; } = [];
}

public sealed class FlowPackageParameter
{
    public required string Name { get; init; }
    public string Type { get; init; } = "string";
    public bool Required { get; init; }
    public string? Description { get; init; }
    public string? DefaultValue { get; init; }
}

public sealed class FlowPackageOutput
{
    public required string Name { get; init; }
    public string? Description { get; init; }
}

public sealed class FlowPackage
{
    public required string PackageDirectory { get; init; }
    public required FlowPackageManifest Manifest { get; init; }
    public required FlowDefinition EntryFlow { get; init; }

    public Dictionary<string, object?> CreateRunParameters(IReadOnlyDictionary<string, object?>? overrides = null)
    {
        var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var parameter in Manifest.Parameters)
        {
            if (!string.IsNullOrWhiteSpace(parameter.DefaultValue))
            {
                values[parameter.Name] = parameter.DefaultValue;
            }
        }

        if (overrides is not null)
        {
            foreach (var kv in overrides)
            {
                values[kv.Key] = kv.Value;
            }
        }

        foreach (var parameter in Manifest.Parameters.Where(p => p.Required))
        {
            if (!values.TryGetValue(parameter.Name, out var value) || value is null || string.IsNullOrWhiteSpace(value.ToString()))
            {
                throw new InvalidOperationException($"Package parameter '{parameter.Name}' is required.");
            }
        }

        return values;
    }
}

public sealed class FlowPackageRepository
{
    private readonly IFlowRepository _flows;
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly JsonSchema? _manifestSchema;

    public FlowPackageRepository(IFlowRepository flows, string? manifestSchemaPath = null)
    {
        _flows = flows;
        _jsonOptions.Converters.Add(new JsonStringEnumConverter());
        if (!string.IsNullOrWhiteSpace(manifestSchemaPath) && File.Exists(manifestSchemaPath))
        {
            _manifestSchema = JsonSchema.FromText(File.ReadAllText(manifestSchemaPath));
        }
    }

    public async Task<FlowPackage> LoadAsync(string packageDirectory, CancellationToken cancellationToken = default)
    {
        var root = Path.GetFullPath(packageDirectory);
        var manifestPath = Path.Combine(root, "manifest.json");
        if (!File.Exists(manifestPath))
        {
            throw new FileNotFoundException("Package manifest was not found.", manifestPath);
        }

        var json = await File.ReadAllTextAsync(manifestPath, cancellationToken);
        ValidateManifest(json);
        var manifest = JsonSerializer.Deserialize<FlowPackageManifest>(json, _jsonOptions)
                       ?? throw new InvalidOperationException("Unable to deserialize package manifest.");

        if (string.IsNullOrWhiteSpace(manifest.PackageId) ||
            string.IsNullOrWhiteSpace(manifest.Name) ||
            string.IsNullOrWhiteSpace(manifest.Version) ||
            string.IsNullOrWhiteSpace(manifest.EntryFlow))
        {
            throw new InvalidOperationException("Package manifest is missing required fields.");
        }

        var entryPath = Path.GetFullPath(Path.Combine(root, manifest.EntryFlow));
        if (!entryPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Package entry flow must stay inside the package directory.");
        }

        var entryFlow = await _flows.LoadAsync(entryPath, cancellationToken);
        PackageSecretScanner.ThrowIfSecretsFound(entryFlow);
        return new FlowPackage
        {
            PackageDirectory = root,
            Manifest = manifest,
            EntryFlow = entryFlow
        };
    }

    private void ValidateManifest(string json)
    {
        if (_manifestSchema is null)
        {
            return;
        }

        using var doc = JsonDocument.Parse(json);
        var result = _manifestSchema.Evaluate(doc.RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List });
        if (!result.IsValid)
        {
            var details = result.Details?.Select(d => d.InstanceLocation.ToString()) ?? [];
            throw new InvalidOperationException($"Package manifest schema validation failed: {string.Join("; ", details)}");
        }
    }
}
