using System.IO;
using FlowEngine;
using Persistence;
using Runtime;

namespace FlowDesigner;

public sealed class StudioPackagePublisher
{
    private readonly RuntimeHost _runtime;

    public StudioPackagePublisher(RuntimeHost runtime)
    {
        _runtime = runtime;
    }

    public Task<FlowPackage> PublishAsync(
        FlowDefinition flow,
        string outputDirectory,
        string? sourceFlowPath,
        CancellationToken cancellationToken = default)
    {
        return _runtime.PublishPackageAsync(new FlowPackagePublishRequest
        {
            Flow = flow,
            SourceFlowPath = sourceFlowPath,
            OutputDirectory = outputDirectory,
            AssetSearchRoots = string.IsNullOrWhiteSpace(sourceFlowPath)
                ? [Directory.GetCurrentDirectory()]
                : [Directory.GetCurrentDirectory(), Path.GetDirectoryName(Path.GetFullPath(sourceFlowPath))!]
        }, cancellationToken);
    }
}
