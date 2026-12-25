using System.Text.Json;

namespace ActionBrowser;

public sealed class BrowserSelector
{
    public string By { get; init; } = "css";
    public string Value { get; init; } = string.Empty;
    public string? Frame { get; init; }
    public string? Name { get; init; }
    public int? TimeoutMs { get; init; }

    public static BrowserSelector Parse(object? raw)
    {
        if (raw is null)
        {
            throw new InvalidOperationException("selector is required.");
        }

        if (raw is string text)
        {
            return new BrowserSelector { By = "css", Value = text };
        }

        if (raw is IDictionary<string, object?> dict)
        {
            return new BrowserSelector
            {
                By = Read(dict, "by") ?? "css",
                Value = Read(dict, "value") ?? string.Empty,
                Frame = Read(dict, "frame"),
                Name = Read(dict, "name"),
                TimeoutMs = int.TryParse(Read(dict, "timeoutMs"), out var timeout) ? timeout : null
            };
        }

        if (raw is JsonElement element && element.ValueKind == JsonValueKind.Object)
        {
            var map = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in element.EnumerateObject())
            {
                map[property.Name] = property.Value.ValueKind == JsonValueKind.Number
                    ? property.Value.GetRawText()
                    : property.Value.ToString();
            }

            return Parse(map);
        }

        throw new InvalidOperationException("selector must be an object or css string.");
    }

    public string Describe()
    {
        return string.IsNullOrWhiteSpace(Frame)
            ? $"{By}={Value}"
            : $"{By}={Value};frame={Frame}";
    }

    private static string? Read(IDictionary<string, object?> dict, string key)
    {
        return dict.TryGetValue(key, out var value) ? value?.ToString() : null;
    }
}
