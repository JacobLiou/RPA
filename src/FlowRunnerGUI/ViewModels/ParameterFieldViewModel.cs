using CommunityToolkit.Mvvm.ComponentModel;
using FlowRunnerGUI.Services;

namespace FlowRunnerGUI.ViewModels;

/// <summary>运行参数表单字段：绑定到单个 manifest 参数。</summary>
public partial class ParameterFieldViewModel : ObservableObject
{
    private readonly PackageParameterField _field;

    public ParameterFieldViewModel(PackageParameterField field)
    {
        _field = field;
    }

    public PackageParameterField Field => _field;
    public string Name => _field.Name;
    public string Type => _field.Type;
    public bool Required => _field.Required;
    public string? Description => _field.Description;
    public string Label => Required ? $"{Name} *" : Name;

    public string? Value
    {
        get => _field.Value;
        set => SetProperty(_field.Value, value, _field, (f, v) => f.Value = v);
    }
}
