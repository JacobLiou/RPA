using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlowRunnerGUI.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Persistence;
using Runtime;

namespace FlowRunnerGUI.ViewModels;

/// <summary>
/// 操作员主视图：选流程包 → 填运行参数 → 启动 → 看结果。
/// 不提供步骤编辑、选择器编辑、断点、单步或变量倾倒。
/// </summary>
public partial class MainViewModel : ObservableObject
{
    private readonly PackageCatalog _catalog;
    private readonly OperatorRunService _runService;
    private readonly RunnerPreflightService _preflightService;
    private readonly ILoggerFactory _loggerFactory;
    private readonly string _reportDir;
    private CancellationTokenSource? _runCts;
    private CancellationTokenSource? _preflightCts;

    public ObservableCollection<PackageViewModel> Packages { get; } = [];
    public ObservableCollection<ParameterFieldViewModel> Parameters { get; } = [];
    public ObservableCollection<string> OutputFiles { get; } = [];

    [ObservableProperty] private PackageViewModel? _selectedPackage;
    [ObservableProperty] private bool _hasSelection;
    [ObservableProperty] private bool _hasNoSelection = true;
    [ObservableProperty] private bool _hasParameters;
    [ObservableProperty] private bool _hasOutputFiles;
    [ObservableProperty] private string _packageDirectory = string.Empty;
    [ObservableProperty] private bool _hasNoPackages;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _statusMessage = "请选择要运行的流程";
    [ObservableProperty] private bool _hasResult;
    [ObservableProperty] private bool _lastRunSuccess;
    [ObservableProperty] private string _resultTitle = string.Empty;
    [ObservableProperty] private string _resultMessage = string.Empty;
    [ObservableProperty] private string? _reportPath;
    [ObservableProperty] private bool _hasPreflight;
    [ObservableProperty] private string _preflightSummary = string.Empty;

    public MainViewModel()
    {
        _loggerFactory = LoggerFactory.Create(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Information);
            builder.AddFile(Path.Combine(AppContext.BaseDirectory, "logs", "rpa-runner-{Date}.log"));
        });

        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .Build();

        var schemaPath = Path.Combine(AppContext.BaseDirectory, "flow.schema.json");
        var manifestSchemaPath = Path.Combine(AppContext.BaseDirectory, "manifest.schema.json");
        _catalog = new PackageCatalog(new FlowPackageRepository(new FlowJsonRepository(schemaPath), manifestSchemaPath));
        var runtimeOptions = new RuntimeOptions
        {
            SchemaPath = schemaPath,
            ManifestSchemaPath = manifestSchemaPath,
            PythonCommand = configuration["Script:PythonCommand"] ?? "python",
            ScriptRoot = Directory.GetCurrentDirectory(),
            LoggerFactory = _loggerFactory
        };
        _runService = new OperatorRunService(runtimeOptions);
        _preflightService = new RunnerPreflightService(runtimeOptions);

        PackageDirectory = ResolvePackageDirectory(configuration["Runner:PackageDirectory"]);
        _reportDir = Path.Combine(Directory.GetCurrentDirectory(), "run-reports");
        Directory.CreateDirectory(_reportDir);

        _ = RefreshPackagesCommand.ExecuteAsync(null);
    }

    partial void OnSelectedPackageChanged(PackageViewModel? value)
    {
        HasSelection = value is not null;
        HasNoSelection = value is null;
        RebuildParameterForm();
        ClearResult();
        HasPreflight = false;
        PreflightSummary = string.Empty;
        RunCommand.NotifyCanExecuteChanged();
        if (value is not null)
        {
            StatusMessage = $"已选择「{value.Name}」，填写参数后启动";
            _ = CheckEnvironmentAsync();
        }
    }

    partial void OnIsRunningChanged(bool value)
    {
        RunCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private async Task RefreshPackagesAsync()
    {
        var items = await _catalog.ListAsync(PackageDirectory);
        Packages.Clear();
        foreach (var item in items)
        {
            Packages.Add(new PackageViewModel(item));
        }

        HasNoPackages = Packages.Count == 0;
        if (HasNoPackages)
        {
            StatusMessage = "该目录下没有已发布的流程，请让工程师从 Studio 发布";
        }
        else if (SelectedPackage is null)
        {
            StatusMessage = "请选择要运行的流程";
        }
    }

    [RelayCommand]
    private void BrowsePackageDirectory()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "选择流程包发布目录",
            InitialDirectory = Directory.Exists(PackageDirectory) ? PackageDirectory : null
        };
        if (dialog.ShowDialog() == true)
        {
            PackageDirectory = dialog.FolderName;
            SelectedPackage = null;
            _ = RefreshPackagesCommand.ExecuteAsync(null);
        }
    }

    [RelayCommand]
    private async Task CheckEnvironmentAsync() => await RunPreflightAsync();

    private async Task<RunnerPreflightReport?> RunPreflightAsync()
    {
        var selected = SelectedPackage;
        if (selected is null)
        {
            return null;
        }

        _preflightCts?.Cancel();
        _preflightCts?.Dispose();
        var cts = new CancellationTokenSource();
        _preflightCts = cts;
        HasPreflight = false;
        PreflightSummary = "正在检查运行环境…";
        StatusMessage = $"正在检查「{selected.Name}」的运行环境…";

        try
        {
            var overrides = PackageParameterForm.BuildOverrides(Parameters.Select(p => p.Field));
            var report = await _preflightService.CheckAsync(selected.PackageDirectory, overrides, cts.Token);
            if (selected != SelectedPackage)
            {
                return null;
            }

            PreflightSummary = report.ToDisplayText();
            HasPreflight = true;
            StatusMessage = report.CanRun ? "环境预检通过，可以启动运行" : "环境预检未通过，请处理失败项";
            return report;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            PreflightSummary = $"[失败] 环境预检：{ex.Message}";
            HasPreflight = true;
            StatusMessage = "环境预检未通过，请处理失败项";
            return null;
        }
        finally
        {
            cts.Dispose();
            if (ReferenceEquals(_preflightCts, cts))
            {
                _preflightCts = null;
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        if (SelectedPackage is null)
        {
            return;
        }

        var fields = Parameters.Select(p => p.Field).ToList();
        var missing = PackageParameterForm.FindMissingRequired(fields);
        if (missing is not null)
        {
            StatusMessage = $"请先填写必填参数：{missing}";
            return;
        }

        var overrides = PackageParameterForm.BuildOverrides(fields);
        var preflight = await RunPreflightAsync();
        if (preflight?.CanRun != true)
        {
            HasResult = true;
            LastRunSuccess = false;
            ResultTitle = "环境预检未通过";
            ResultMessage = PreflightSummary;
            ReportPath = null;
            OutputFiles.Clear();
            HasOutputFiles = false;
            StatusMessage = "环境预检未通过，请处理失败项";
            return;
        }

        _runCts = new CancellationTokenSource();
        IsRunning = true;
        HasResult = false;
        OutputFiles.Clear();
        HasOutputFiles = false;
        StatusMessage = $"正在运行「{SelectedPackage.Name}」…";

        try
        {
            var outcome = await _runService.RunPackageAsync(
                SelectedPackage.PackageDirectory, overrides, _reportDir, _runCts.Token);

            HasResult = true;
            LastRunSuccess = outcome.Success;
            ResultTitle = outcome.Success ? "运行成功" : "运行失败";
            ResultMessage = outcome.Success
                ? $"「{outcome.FlowName}」已成功完成。"
                : outcome.OperatorMessage ?? "运行失败，请联系工程师。";
            ReportPath = outcome.ReportPath;
            foreach (var file in outcome.OutputFiles)
            {
                OutputFiles.Add(file);
            }

            HasOutputFiles = OutputFiles.Count > 0;

            StatusMessage = outcome.Success ? "运行成功" : "运行失败，详见下方结果";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "已停止";
            HasResult = false;
        }
        finally
        {
            IsRunning = false;
            _runCts.Dispose();
            _runCts = null;
        }
    }

    private bool CanRun() => SelectedPackage is not null && !IsRunning;

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Stop() => _runCts?.Cancel();

    [RelayCommand]
    private void OpenReportFolder()
    {
        if (!string.IsNullOrWhiteSpace(ReportPath) && File.Exists(ReportPath))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{ReportPath}\"") { UseShellExecute = true });
        }
        else if (Directory.Exists(_reportDir))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", _reportDir) { UseShellExecute = true });
        }
    }

    [RelayCommand]
    private void OpenOutputFile(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
    }

    private void RebuildParameterForm()
    {
        Parameters.Clear();
        if (SelectedPackage is null)
        {
            HasParameters = false;
            return;
        }

        foreach (var field in PackageParameterForm.FromManifest(SelectedPackage.Manifest))
        {
            Parameters.Add(new ParameterFieldViewModel(field));
        }

        HasParameters = Parameters.Count > 0;
    }

    private void ClearResult()
    {
        HasResult = false;
        ResultTitle = string.Empty;
        ResultMessage = string.Empty;
        ReportPath = null;
        OutputFiles.Clear();
        HasOutputFiles = false;
    }

    private static string ResolvePackageDirectory(string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "packages"));
        }

        return Path.GetFullPath(Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(Directory.GetCurrentDirectory(), configured));
    }
}
