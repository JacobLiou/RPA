using Persistence;

namespace FlowRunnerGUI.Services;

/// <summary>manifest 参数在运行表单中的一个字段。</summary>
public sealed class PackageParameterField
{
    public required string Name { get; init; }
    public string Type { get; init; } = "string";
    public bool Required { get; init; }
    public string? Description { get; init; }
    public string? Value { get; set; }

    public bool HasValue => !string.IsNullOrWhiteSpace(Value);
}

/// <summary>从 manifest 生成运行参数表单，并收集操作员填写的覆盖值。</summary>
public static class PackageParameterForm
{
    public static List<PackageParameterField> FromManifest(FlowPackageManifest manifest)
    {
        return manifest.Parameters.Select(p => new PackageParameterField
        {
            Name = p.Name,
            Type = p.Type,
            Required = p.Required,
            Description = p.Description,
            Value = p.DefaultValue
        }).ToList();
    }

    /// <summary>第一个未填写的必填参数名；全部满足时为 null。</summary>
    public static string? FindMissingRequired(IEnumerable<PackageParameterField> fields)
    {
        return fields.FirstOrDefault(f => f.Required && !f.HasValue)?.Name;
    }

    /// <summary>收集非空值作为运行覆盖参数；空的可选字段省略，回落到 manifest 默认值。</summary>
    public static Dictionary<string, object?> BuildOverrides(IEnumerable<PackageParameterField> fields)
    {
        var overrides = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in fields)
        {
            if (field.HasValue)
            {
                overrides[field.Name] = field.Value!.Trim();
            }
        }

        return overrides;
    }
}
