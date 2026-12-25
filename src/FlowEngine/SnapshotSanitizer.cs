using ActionSdk;

namespace FlowEngine;

public static class SnapshotSanitizer
{
    public static Dictionary<string, object?> Sanitize(Dictionary<string, object?> source)
    {
        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in source)
        {
            result[kv.Key] = SanitizeValue(kv.Key, kv.Value);
        }

        return result;
    }

    public static object? SanitizeValue(string? key, object? value)
    {
        if (value is SecretString || SensitiveKeys.IsSensitive(key))
        {
            return "***";
        }

        switch (value)
        {
            case Dictionary<string, object?> dict:
                return Sanitize(dict);
            case IDictionary<string, object?> generic:
                return Sanitize(new Dictionary<string, object?>(generic, StringComparer.OrdinalIgnoreCase));
            case IEnumerable<object?> list when value is not string:
                return list.Select(item => SanitizeValue(null, item)).ToList();
            default:
                return value;
        }
    }
}
