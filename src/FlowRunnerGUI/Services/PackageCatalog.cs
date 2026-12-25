using System.IO;
using Persistence;

namespace FlowRunnerGUI.Services;

/// <summary>已发布目录包列表项。</summary>
public sealed class PackageListItem
{
    public required string PackageDirectory { get; init; }
    public required FlowPackageManifest Manifest { get; init; }
}

/// <summary>
/// 扫描约定的本机发布目录，列出含 manifest.json 的有效目录包。
/// 没有 manifest 的原始 flow JSON 不出现在操作员列表中；损坏或不完整的包被跳过。
/// </summary>
public sealed class PackageCatalog
{
    private readonly FlowPackageRepository _packages;

    public PackageCatalog(FlowPackageRepository packages)
    {
        _packages = packages;
    }

    public async Task<IReadOnlyList<PackageListItem>> ListAsync(string publishRoot, CancellationToken cancellationToken = default)
    {
        var items = new List<PackageListItem>();
        if (string.IsNullOrWhiteSpace(publishRoot) || !Directory.Exists(publishRoot))
        {
            return items;
        }

        foreach (var directory in Directory.EnumerateDirectories(publishRoot).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(Path.Combine(directory, "manifest.json")))
            {
                continue;
            }

            try
            {
                var package = await _packages.LoadAsync(directory, cancellationToken);
                items.Add(new PackageListItem
                {
                    PackageDirectory = package.PackageDirectory,
                    Manifest = package.Manifest
                });
            }
            catch
            {
                // 损坏或不完整的包不展示给操作员；工程师仍可通过 Studio/CLI 处理。
            }
        }

        return items;
    }
}
