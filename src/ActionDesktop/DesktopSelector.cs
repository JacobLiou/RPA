using System.Text.RegularExpressions;

namespace ActionDesktop;

public sealed class DesktopSelector
{
    public string? WindowTitle { get; init; }
    public string? ProcessName { get; init; }
    public IReadOnlyList<DesktopPathNode> Path { get; init; } = [];
    public int? TimeoutMs { get; init; }

    public static DesktopSelector Parse(object? raw)
    {
        if (raw is not IDictionary<string, object?> dict)
        {
            throw new InvalidOperationException("selector must be an object.");
        }

        string? title = null;
        string? processName = null;
        if (dict.TryGetValue("window", out var windowRaw) && windowRaw is IDictionary<string, object?> window)
        {
            title = Read(window, "title");
            processName = Read(window, "processName");
        }

        var path = new List<DesktopPathNode>();
        if (dict.TryGetValue("path", out var pathRaw) && pathRaw is IEnumerable<object?> nodes)
        {
            foreach (var node in nodes)
            {
                if (node is IDictionary<string, object?> item)
                {
                    path.Add(new DesktopPathNode
                    {
                        ControlType = Read(item, "controlType"),
                        AutomationId = Read(item, "automationId"),
                        Name = Read(item, "name")
                    });
                }
            }
        }

        return new DesktopSelector
        {
            WindowTitle = title,
            ProcessName = processName,
            Path = path,
            TimeoutMs = int.TryParse(Read(dict, "timeoutMs"), out var timeout) ? timeout : null
        };
    }

    public string Describe()
    {
        var window = $"title={WindowTitle};process={ProcessName}";
        var path = string.Join("/", Path.Select(p => p.AutomationId ?? p.Name ?? p.ControlType ?? "*"));
        return string.IsNullOrWhiteSpace(path) ? window : $"{window};path={path}";
    }

    public static bool MatchesWildcard(string? pattern, string? value)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        if (!pattern.Contains('*', StringComparison.Ordinal))
        {
            return string.Equals(pattern, value, StringComparison.OrdinalIgnoreCase);
        }

        var regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$";
        return Regex.IsMatch(value, regex, RegexOptions.IgnoreCase);
    }

    private static string? Read(IDictionary<string, object?> dict, string key)
    {
        return dict.TryGetValue(key, out var value) ? value?.ToString() : null;
    }
}

public sealed class DesktopPathNode
{
    public string? ControlType { get; init; }
    public string? AutomationId { get; init; }
    public string? Name { get; init; }
}
