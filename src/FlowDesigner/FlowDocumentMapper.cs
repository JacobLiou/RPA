using System.Text.Json.Nodes;
using FlowEngine;

namespace FlowDesigner;

public static class FlowDocumentMapper
{
    public static FlowDefinition PreserveIdentity(FlowDefinition rebuilt, FlowDefinition? source)
    {
        if (source is null)
        {
            return rebuilt;
        }

        return new FlowDefinition
        {
            FlowId = source.FlowId,
            Name = source.Name,
            Version = source.Version,
            Variables = new Dictionary<string, JsonNode?>(source.Variables, StringComparer.OrdinalIgnoreCase),
            Steps = rebuilt.Steps,
            SourcePath = source.SourcePath ?? rebuilt.SourcePath
        };
    }
}
