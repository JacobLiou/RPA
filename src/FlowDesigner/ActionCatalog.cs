using ActionSdk;

namespace FlowDesigner;

public sealed class ActionCatalogGroup
{
    public required string Group { get; init; }
    public required IReadOnlyList<string> Actions { get; init; }
}

public static class ActionCatalog
{
    public static IReadOnlyList<ActionCatalogGroup> FromHandlers(IEnumerable<IActionHandler> handlers)
    {
        var groups = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Browser"] = [],
            ["Desktop"] = [],
            ["Data"] = [],
            ["File"] = [],
            ["Assert"] = [],
            ["Script"] = [],
            ["Flow"] = []
        };

        foreach (var handler in handlers.OrderBy(h => h.Name, StringComparer.OrdinalIgnoreCase))
        {
            groups[Classify(handler.Name)].Add(handler.Name);
        }

        return groups
            .Where(g => g.Value.Count > 0)
            .Select(g => new ActionCatalogGroup { Group = g.Key, Actions = g.Value })
            .ToList();
    }

    public static IReadOnlyList<string> Flatten(IEnumerable<ActionCatalogGroup> groups) =>
        groups.SelectMany(g => g.Actions).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n).ToList();

    private static string Classify(string name)
    {
        if (name.StartsWith("Web", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Browser", StringComparison.OrdinalIgnoreCase))
        {
            return "Browser";
        }

        if (name.StartsWith("Desktop", StringComparison.OrdinalIgnoreCase))
        {
            return "Desktop";
        }

        if (name.Contains("Csv", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Excel", StringComparison.OrdinalIgnoreCase))
        {
            return "Data";
        }

        if (name.Contains("File", StringComparison.OrdinalIgnoreCase) ||
            name is "HttpRequest" or "LaunchProcess")
        {
            return "File";
        }

        if (name.StartsWith("Assert", StringComparison.OrdinalIgnoreCase))
        {
            return "Assert";
        }

        if (name.Equals("RunScript", StringComparison.OrdinalIgnoreCase))
        {
            return "Script";
        }

        return "Flow";
    }
}
