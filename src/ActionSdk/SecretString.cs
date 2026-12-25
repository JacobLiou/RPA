using System.Text.Json;
using System.Text.Json.Serialization;

namespace ActionSdk;

[JsonConverter(typeof(SecretStringJsonConverter))]
public sealed class SecretString
{
    private readonly string _value;

    public SecretString(string value) => _value = value ?? string.Empty;

    /// <summary>仅动作实现内部使用，例如注入 HTTP 头或脚本入参。</summary>
    public string Reveal() => _value;

    public override string ToString() => "***";
}

public sealed class SecretStringJsonConverter : JsonConverter<SecretString>
{
    public override SecretString Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return new SecretString(reader.GetString() ?? string.Empty);
    }

    public override void Write(Utf8JsonWriter writer, SecretString value, JsonSerializerOptions options)
    {
        writer.WriteStringValue("***");
    }
}

public static class SensitiveKeys
{
    public static readonly string[] All =
    [
        "password",
        "passwd",
        "token",
        "secret",
        "apikey",
        "api_key",
        "credential",
        "authorization"
    ];

    public static bool IsSensitive(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        return All.Any(item => key.Contains(item, StringComparison.OrdinalIgnoreCase));
    }
}

public static class SecretValue
{
    public static string? RevealOrString(object? value)
    {
        return value is SecretString secret ? secret.Reveal() : value?.ToString();
    }

    public static object? RevealForRuntime(object? value)
    {
        switch (value)
        {
            case SecretString secret:
                return secret.Reveal();
            case Dictionary<string, object?> dict:
                return dict.ToDictionary(kv => kv.Key, kv => RevealForRuntime(kv.Value), StringComparer.OrdinalIgnoreCase);
            case IDictionary<string, object?> generic:
                return generic.ToDictionary(kv => kv.Key, kv => RevealForRuntime(kv.Value), StringComparer.OrdinalIgnoreCase);
            case IEnumerable<object?> list when value is not string:
                return list.Select(RevealForRuntime).ToList();
            default:
                return value;
        }
    }
}
