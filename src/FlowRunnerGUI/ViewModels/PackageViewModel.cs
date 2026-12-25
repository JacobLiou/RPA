using FlowRunnerGUI.Services;
using Persistence;

namespace FlowRunnerGUI.ViewModels;

/// <summary>操作员列表中的一个已发布流程包。</summary>
public sealed class PackageViewModel
{
    private readonly PackageListItem _item;

    public PackageViewModel(PackageListItem item)
    {
        _item = item;
    }

    public string PackageDirectory => _item.PackageDirectory;
    public FlowPackageManifest Manifest => _item.Manifest;
    public string Name => _item.Manifest.Name;
    public string PackageId => _item.Manifest.PackageId;
    public string Version => _item.Manifest.Version;
    public int ParameterCount => _item.Manifest.Parameters.Count;
    public string Summary => $"v{Version} · {ParameterCount} 个运行参数";

    /// <summary>无障碍名称：让列表项读出包名而不是类型名。</summary>
    public override string ToString() => Name;
}
