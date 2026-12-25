using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using FlowEngine;

namespace FlowDesigner;

public sealed class StudioGraph
{
    public List<GraphNodeViewModel> Nodes { get; init; } = [];
    public List<GraphEdgeViewModel> Edges { get; init; } = [];
}

public static class FlowGraphMapper
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static StudioGraph FromFlow(FlowDefinition flow)
    {
        var graph = new StudioGraph();
        AddSteps(graph, flow.Steps, 160, 200);
        return graph;
    }

    public static FlowDefinition ToFlow(
        IReadOnlyList<GraphNodeViewModel> nodes,
        IReadOnlyList<GraphEdgeViewModel> edges,
        FlowDefinition? identity)
    {
        if (nodes.Count == 0)
        {
            throw new InvalidOperationException("至少添加一个节点。");
        }

        var incoming = nodes.ToDictionary(n => n.Id, _ => 0, StringComparer.OrdinalIgnoreCase);
        foreach (var edge in edges)
        {
            if (incoming.ContainsKey(edge.ToId))
            {
                incoming[edge.ToId]++;
            }
        }

        var entry = nodes.Where(n => incoming[n.Id] == 0).OrderBy(n => n.X).ThenBy(n => n.Y).FirstOrDefault()
                    ?? nodes.OrderBy(n => n.X).ThenBy(n => n.Y).First();

        var rebuilt = new FlowDefinition
        {
            FlowId = identity?.FlowId ?? "designer_flow",
            Name = identity?.Name ?? "Designer Flow",
            Version = identity?.Version ?? "1.0.0",
            Variables = identity is null
                ? new Dictionary<string, JsonNode?>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, JsonNode?>(identity.Variables, StringComparer.OrdinalIgnoreCase),
            Steps = BuildStepChain(entry.Id, nodes, edges, new HashSet<string>(StringComparer.OrdinalIgnoreCase)),
            SourcePath = identity?.SourcePath
        };

        return FlowDocumentMapper.PreserveIdentity(rebuilt, identity);
    }

    private static string? AddSteps(StudioGraph graph, List<FlowStep> steps, double x, double y)
    {
        GraphNodeViewModel? prev = null;
        GraphNodeViewModel? first = null;
        foreach (var step in steps)
        {
            var node = new GraphNodeViewModel
            {
                Id = step.Id,
                Title = string.IsNullOrWhiteSpace(step.Name) ? step.Id : step.Name,
                Type = step.Type,
                Action = step.Action ?? string.Empty,
                X = x,
                Y = y,
                TimeoutMs = step.TimeoutMs,
                Retry = step.Retry,
                OnError = step.OnError.ToString(),
                InputsJson = JsonSerializer.Serialize(step.Inputs, JsonOptions),
                OutputsJson = JsonSerializer.Serialize(step.Outputs, JsonOptions)
            };
            graph.Nodes.Add(node);
            first ??= node;
            if (prev is not null)
            {
                graph.Edges.Add(new GraphEdgeViewModel { FromId = prev.Id, ToId = node.Id, Kind = EdgeKind.Sequence });
            }

            if (step.Type.Equals("If", StringComparison.OrdinalIgnoreCase))
            {
                ConnectBranch(graph, node.Id, step.ThenSteps, x + 260, y - 150, EdgeKind.Then);
                ConnectBranch(graph, node.Id, step.ElseSteps, x + 260, y + 150, EdgeKind.Else);
            }
            else if (step.Type.Equals("ForEach", StringComparison.OrdinalIgnoreCase) ||
                     step.Type.Equals("While", StringComparison.OrdinalIgnoreCase))
            {
                ConnectBranch(graph, node.Id, step.BodySteps, x + 260, y + 140, EdgeKind.Body);
            }
            else if (step.Type.Equals("TryCatch", StringComparison.OrdinalIgnoreCase))
            {
                ConnectBranch(graph, node.Id, step.TrySteps, x + 260, y - 150, EdgeKind.Try);
                ConnectBranch(graph, node.Id, step.CatchSteps, x + 260, y + 150, EdgeKind.Catch);
            }

            prev = node;
            x += 240;
        }

        return first?.Id;
    }

    private static void ConnectBranch(
        StudioGraph graph,
        string fromId,
        List<FlowStep> steps,
        double x,
        double y,
        EdgeKind kind)
    {
        var childId = AddSteps(graph, steps, x, y);
        if (childId is not null)
        {
            graph.Edges.Add(new GraphEdgeViewModel { FromId = fromId, ToId = childId, Kind = kind });
        }
    }

    private static List<FlowStep> BuildStepChain(
        string? startId,
        IReadOnlyList<GraphNodeViewModel> nodes,
        IReadOnlyList<GraphEdgeViewModel> edges,
        HashSet<string> visited)
    {
        var map = nodes.ToDictionary(n => n.Id, StringComparer.OrdinalIgnoreCase);
        var steps = new List<FlowStep>();
        var current = startId;
        while (!string.IsNullOrWhiteSpace(current) && map.TryGetValue(current, out var node) && visited.Add(current))
        {
            if (node.Type.Equals("Merge", StringComparison.OrdinalIgnoreCase))
            {
                current = Next(edges, current, EdgeKind.Sequence);
                continue;
            }

            var thenSteps = Branch(node, edges, nodes, visited, EdgeKind.Then);
            var elseSteps = Branch(node, edges, nodes, visited, EdgeKind.Else);
            var bodySteps = Branch(node, edges, nodes, visited, EdgeKind.Body);
            var trySteps = Branch(node, edges, nodes, visited, EdgeKind.Try);
            var catchSteps = Branch(node, edges, nodes, visited, EdgeKind.Catch);

            steps.Add(new FlowStep
            {
                Id = node.Id,
                Name = node.Title,
                Type = node.Type,
                Action = string.IsNullOrWhiteSpace(node.Action) ? null : node.Action,
                Inputs = ParseObject(node.InputsJson),
                Outputs = ParseStringMap(node.OutputsJson),
                TimeoutMs = node.TimeoutMs,
                Retry = node.Retry,
                OnError = Enum.TryParse<OnErrorStrategy>(node.OnError, true, out var onError) ? onError : OnErrorStrategy.Stop,
                ThenSteps = thenSteps,
                ElseSteps = elseSteps,
                BodySteps = bodySteps,
                TrySteps = trySteps,
                CatchSteps = catchSteps
            });

            current = Next(edges, current, EdgeKind.Sequence);
        }

        return steps;
    }

    private static List<FlowStep> Branch(
        GraphNodeViewModel node,
        IReadOnlyList<GraphEdgeViewModel> edges,
        IReadOnlyList<GraphNodeViewModel> nodes,
        HashSet<string> visited,
        EdgeKind kind)
    {
        var childId = Next(edges, node.Id, kind);
        return string.IsNullOrWhiteSpace(childId)
            ? []
            : BuildStepChain(childId, nodes, edges, new HashSet<string>(visited, StringComparer.OrdinalIgnoreCase));
    }

    private static string? Next(IReadOnlyList<GraphEdgeViewModel> edges, string fromId, EdgeKind kind) =>
        edges.FirstOrDefault(e => e.FromId == fromId && e.Kind == kind)?.ToId;

    private static Dictionary<string, JsonNode?> ParseObject(string json)
    {
        var obj = JsonNode.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json) as JsonObject
                  ?? throw new InvalidOperationException("Inputs 必须是 JSON 对象。");
        var result = new Dictionary<string, JsonNode?>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in obj)
        {
            result[kv.Key] = kv.Value;
        }

        return result;
    }

    private static Dictionary<string, string> ParseStringMap(string json)
    {
        var obj = JsonNode.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json) as JsonObject
                  ?? throw new InvalidOperationException("Outputs 必须是 JSON 对象。");
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in obj)
        {
            result[kv.Key] = kv.Value?.ToString() ?? string.Empty;
        }

        return result;
    }
}
