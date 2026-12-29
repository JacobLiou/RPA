using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using IOPath = System.IO.Path;
using FlowEngine;
using Microsoft.Win32;
using Persistence;
using Runtime;

namespace FlowDesigner;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private const double NodeWidth = 190;
    private const double NodeHeight = 88;

    private readonly JsonSerializerOptions _jsonOptions;
    private readonly RuntimeHost _runtime;
    private readonly StudioPackagePublisher _publisher;
    private readonly StudioDebugSession _debug;
    private string? _currentFlowPath;
    private FlowDefinition? _loadedFlow;
    private GraphNodeViewModel? _selectedNode;
    private int _nodeCounter;

    private GraphNodeViewModel? _draggingNode;
    private Point _dragOffset;
    private bool _isDraggingNode;

    private bool _isDraggingLine;
    private string? _dragLineFromNodeId;
    private EdgeKind _dragLineKind;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;

        _jsonOptions = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
        _jsonOptions.Converters.Add(new JsonStringEnumConverter());

        _runtime = new RuntimeHost(new RuntimeOptions
        {
            SchemaPath = IOPath.Combine(AppContext.BaseDirectory, "flow.schema.json"),
            ManifestSchemaPath = IOPath.Combine(AppContext.BaseDirectory, "manifest.schema.json"),
            PythonCommand = "python",
            ScriptRoot = Directory.GetCurrentDirectory()
        });
        _publisher = new StudioPackagePublisher(_runtime);
        _debug = new StudioDebugSession(_runtime);
        _debug.BreakpointHit += OnStudioBreakpointHit;
        _debug.StepCompleted += OnStudioStepCompleted;
        ActionNames = ActionCatalog.Flatten(ActionCatalog.FromHandlers(_runtime.RegisteredActions));

        Nodes = [];
        Edges = [];
        NewFlow();
    }

    public ObservableCollection<GraphNodeViewModel> Nodes { get; }
    public ObservableCollection<GraphEdgeViewModel> Edges { get; }
    public IReadOnlyList<string> ActionNames { get; }

    public GraphNodeViewModel? SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (_selectedNode == value) return;
            if (_selectedNode is not null) _selectedNode.IsSelected = false;
            _selectedNode = value;
            if (_selectedNode is not null) _selectedNode.IsSelected = true;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? p = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));

    // ────────── Toolbar ──────────

    private void NewFlow_Click(object sender, RoutedEventArgs e) => NewFlow();
    private void AutoLayout_Click(object sender, RoutedEventArgs e)
    {
        AutoLayoutEngine.Layout(Nodes, Edges);
        RecalculateEdges();
        CanvasScroll.ScrollToHome();
        StatusText.Text = "自动布局完成";
    }

    private async void LoadFlow_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Flow JSON|*.json|All|*.*", InitialDirectory = IOPath.Combine(Directory.GetCurrentDirectory(), "samples") };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var flow = await CreateRepository().LoadAsync(dlg.FileName);
            BuildGraphFromFlow(flow);
            _loadedFlow = flow;
            _currentFlowPath = dlg.FileName;
            RenderFlowJson(flow);
            RenderVariables(flow);
            StatusText.Text = $"已加载: {_currentFlowPath}";
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "加载失败", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void SaveFlow_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var flow = BuildFlowFromGraph();
            _loadedFlow = flow;
            if (string.IsNullOrWhiteSpace(_currentFlowPath))
            {
                var dlg = new SaveFileDialog { Filter = "Flow JSON|*.json|All|*.*", FileName = $"{flow.FlowId}.json" };
                if (dlg.ShowDialog() != true) return;
                _currentFlowPath = dlg.FileName;
            }
            await CreateRepository().SaveAsync(flow, _currentFlowPath!);
            RenderFlowJson(flow);
            RenderVariables(flow);
            StatusText.Text = $"已保存: {_currentFlowPath}";
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "保存失败", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void PublishPackage_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var flow = BuildFlowFromGraph();
            _loadedFlow = flow;
            var dlg = new OpenFolderDialog
            {
                Title = "选择流程包输出目录",
                InitialDirectory = IOPath.Combine(Directory.GetCurrentDirectory(), "packages")
            };
            if (dlg.ShowDialog() != true) return;

            var package = await _publisher.PublishAsync(flow, dlg.FolderName, _currentFlowPath);
            StatusText.Text = $"已发布: {package.PackageDirectory}";
            MessageBox.Show($"目录包已发布到:\n{package.PackageDirectory}", "发布成功", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "发布失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ManageCredentials_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new CredentialDialog(new StudioCredentialService(_runtime.CredentialStore)) { Owner = this };
        dialog.ShowDialog();
        StatusText.Text = "凭据管理已关闭";
    }

    private async void RunFlow_Click(object sender, RoutedEventArgs e) => await RunStudioAsync(null, stepMode: false);

    private async void StepFlow_Click(object sender, RoutedEventArgs e)
    {
        if (_debug.State == StudioExecutionState.Paused)
        {
            _debug.StepOnce();
            StatusText.Text = "单步执行";
            return;
        }

        await RunStudioAsync(SelectedNode?.Id, stepMode: true);
    }

    private async void RunFromSelected_Click(object sender, RoutedEventArgs e) =>
        await RunStudioAsync(SelectedNode?.Id, stepMode: false);

    private void ToggleBreakpoint_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedNode is null) return;
        _debug.ToggleBreakpoint(SelectedNode.Id);
        SelectedNode.HasBreakpoint = _debug.HasBreakpoint(SelectedNode.Id);
        StatusText.Text = SelectedNode.HasBreakpoint ? $"已设置断点: {SelectedNode.Id}" : $"已取消断点: {SelectedNode.Id}";
    }

    private void PauseFlow_Click(object sender, RoutedEventArgs e)
    {
        _debug.Pause();
        StatusText.Text = "已暂停";
    }

    private void ContinueFlow_Click(object sender, RoutedEventArgs e)
    {
        _debug.Continue();
        StatusText.Text = "继续运行";
    }

    private void StopFlow_Click(object sender, RoutedEventArgs e)
    {
        _debug.Stop();
        StatusText.Text = "正在停止";
    }

    private async Task RunStudioAsync(string? startStepId, bool stepMode)
    {
        try
        {
            var flow = BuildFlowFromGraph();
            ApplyHeadedDebugDefaults(flow);
            var dir = IOPath.Combine(Directory.GetCurrentDirectory(), "designer-reports");
            RunLogTextBox.Text = "运行中...";
            DiagnosticsTextBox.Text = string.Empty;
            ClearCurrentStepHighlight();
            StatusText.Text = stepMode ? "单步调试" : "运行中";

            var run = await Task.Run(() => _debug.RunAsync(flow, new StudioDebugOptions
            {
                StartStepId = startStepId,
                StepMode = stepMode,
                ReportDirectory = dir
            }));

            var result = run.Result;
            RunLogTextBox.Text = FormatRunWatch(run);
            RenderDiagnostics(_debug.LastFailedStep);
            RenderFlowJson(flow);
            ClearCurrentStepHighlight();
            StatusText.Text = result.Success ? "运行完成" : "运行失败";
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "运行失败", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void SyncJson_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var flow = JsonSerializer.Deserialize<FlowDefinition>(FlowJsonTextBox.Text, _jsonOptions);
            if (flow is not null)
            {
                BuildGraphFromFlow(flow);
                _loadedFlow = flow;
                RenderVariables(flow);
                StatusText.Text = "JSON->画布 同步完成";
                return;
            }
        }
        catch { /* fallthrough */ }
        RenderFlowJson(BuildFlowFromGraph());
        StatusText.Text = "画布->JSON 同步完成";
    }

    private void DeleteNode_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedNode is null) return;
        var rid = SelectedNode.Id;
        Nodes.Remove(SelectedNode);
        for (var i = Edges.Count - 1; i >= 0; i--)
            if (Edges[i].FromId == rid || Edges[i].ToId == rid) Edges.RemoveAt(i);
        SelectedNode = Nodes.FirstOrDefault();
        RecalculateEdges();
        StatusText.Text = "节点已删除";
    }

    // ────────── Toolbox drag ──────────

    private void ToolboxList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || ToolboxList.SelectedItem is not ListBoxItem item) return;
        DragDrop.DoDragDrop(ToolboxList, item.Content?.ToString() ?? "CallMethod", DragDropEffects.Copy);
    }

    private void DesignerCanvas_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.Text) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void DesignerCanvas_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.Text)) return;
        var type = e.Data.GetData(DataFormats.Text)?.ToString() ?? "CallMethod";
        var pos = e.GetPosition(DesignerCanvas);
        AddNode(type, pos.X, pos.Y);
        StatusText.Text = $"节点 {type} 已添加";
    }

    // ────────── Canvas mouse (deselect + line preview + drop) ──────────

    private void Canvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource == DesignerCanvas) SelectedNode = null;
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDraggingLine) return;
        var pos = e.GetPosition(DesignerCanvas);
        PreviewLine.X2 = pos.X;
        PreviewLine.Y2 = pos.Y;
    }

    private void Canvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDraggingLine)
        {
            _isDraggingLine = false;
            PreviewLine.Visibility = Visibility.Collapsed;
            StatusText.Text = "连线取消";
        }
    }

    // ────────── Port dragging (start line from port) ──────────

    private void OutPort_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is Ellipse { Tag: GraphNodeViewModel node })
            StartLineDrag(node, EdgeKind.Sequence, node.OutPortX, node.OutPortY);
        e.Handled = true;
    }

    private void ThenPort_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is Ellipse { Tag: GraphNodeViewModel node })
            StartLineDrag(node, EdgeKind.Then, node.ThenPortX, node.ThenPortY);
        e.Handled = true;
    }

    private void ElsePort_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is Ellipse { Tag: GraphNodeViewModel node })
            StartLineDrag(node, EdgeKind.Else, node.ElsePortX, node.ElsePortY);
        e.Handled = true;
    }

    private void BodyPort_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is Ellipse { Tag: GraphNodeViewModel node })
            StartLineDrag(node, EdgeKind.Body, node.ElsePortX, node.ElsePortY);
        e.Handled = true;
    }

    private void TryPort_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is Ellipse { Tag: GraphNodeViewModel node })
            StartLineDrag(node, EdgeKind.Try, node.ThenPortX, node.ThenPortY);
        e.Handled = true;
    }

    private void CatchPort_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is Ellipse { Tag: GraphNodeViewModel node })
            StartLineDrag(node, EdgeKind.Catch, node.ElsePortX, node.ElsePortY);
        e.Handled = true;
    }

    private void InPort_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_isDraggingLine && sender is Ellipse { Tag: GraphNodeViewModel targetNode } && _dragLineFromNodeId != targetNode.Id)
        {
            AddOrReplaceEdge(_dragLineFromNodeId!, targetNode.Id, _dragLineKind);
            _isDraggingLine = false;
            PreviewLine.Visibility = Visibility.Collapsed;
            StatusText.Text = "连线已创建";
        }
        e.Handled = true;
    }

    private void StartLineDrag(GraphNodeViewModel from, EdgeKind kind, double startX, double startY)
    {
        _isDraggingLine = true;
        _dragLineFromNodeId = from.Id;
        _dragLineKind = kind;
        PreviewLine.X1 = startX;
        PreviewLine.Y1 = startY;
        PreviewLine.X2 = startX;
        PreviewLine.Y2 = startY;
        PreviewLine.Visibility = Visibility.Visible;
        SelectedNode = from;
        StatusText.Text = $"从 {from.Title} 拖线 ({kind})...";
    }

    // ────────── Node body dragging ──────────

    private void Node_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border border || border.DataContext is not GraphNodeViewModel node) return;
        SelectedNode = node;
        _draggingNode = node;
        _dragOffset = e.GetPosition(border);
        _isDraggingNode = true;
        border.CaptureMouse();
        e.Handled = true;
    }

    private void Node_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDraggingNode || _draggingNode is null) return;
        var pos = e.GetPosition(DesignerCanvas);
        _draggingNode.X = Math.Max(0, pos.X - _dragOffset.X);
        _draggingNode.Y = Math.Max(0, pos.Y - _dragOffset.Y);
        RecalculateEdges();
    }

    private void Node_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is Border border) border.ReleaseMouseCapture();
        _isDraggingNode = false;
        _draggingNode = null;
    }

    // ────────── Graph helpers ──────────

    private void AddNode(string type, double x, double y)
    {
        _nodeCounter++;
        var defaultAction = type is "If" or "Merge" or "ForEach" or "While" or "TryCatch" or "InvokeFlow"
            ? string.Empty
            : "SetVariable";
        var defaultInputs = type switch
        {
            "If" => "{\n  \"condition\": \"true\"\n}",
            "ForEach" => "{\n  \"items\": \"{{Rows}}\",\n  \"itemName\": \"Row\"\n}",
            "While" => "{\n  \"condition\": \"false\"\n}",
            "InvokeFlow" => "{\n  \"flowPath\": \"child.json\"\n}",
            "Merge" or "TryCatch" => "{}",
            _ => "{\n  \"value\": \"demo\"\n}"
        };
        var defaultOutputs = type is "CallMethod" ? "{\n  \"value\": \"Result\"\n}" : "{}";
        var node = new GraphNodeViewModel
        {
            Id = $"node_{_nodeCounter}",
            Title = $"{type} {_nodeCounter}",
            Type = type,
            Action = defaultAction,
            X = x,
            Y = y,
            InputsJson = defaultInputs,
            OutputsJson = defaultOutputs
        };
        Nodes.Add(node);
        SelectedNode = node;
    }

    private void AddOrReplaceEdge(string fromId, string toId, EdgeKind kind)
    {
        for (var i = Edges.Count - 1; i >= 0; i--)
            if (Edges[i].FromId == fromId && Edges[i].Kind == kind) Edges.RemoveAt(i);
        Edges.Add(new GraphEdgeViewModel { FromId = fromId, ToId = toId, Kind = kind });
        RecalculateEdges();
    }

    private void RecalculateEdges()
    {
        var map = Nodes.ToDictionary(n => n.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var edge in Edges)
        {
            if (!map.TryGetValue(edge.FromId, out var from) || !map.TryGetValue(edge.ToId, out var to)) continue;
            switch (edge.Kind)
            {
                case EdgeKind.Then:
                case EdgeKind.Try:
                    edge.X1 = from.ThenPortX; edge.Y1 = from.ThenPortY;
                    break;
                case EdgeKind.Else:
                case EdgeKind.Body:
                case EdgeKind.Catch:
                    edge.X1 = from.ElsePortX; edge.Y1 = from.ElsePortY;
                    break;
                default:
                    edge.X1 = from.OutPortX; edge.Y1 = from.OutPortY;
                    break;
            }
            edge.X2 = to.InPortX;
            edge.Y2 = to.InPortY;
        }
    }

    // ────────── Graph <-> FlowDefinition ──────────

    private void NewFlow()
    {
        _currentFlowPath = null;
        _loadedFlow = new FlowDefinition { FlowId = "designer_flow", Name = "Designer Flow", Version = "1.0.0" };
        _nodeCounter = 0;
        Nodes.Clear();
        Edges.Clear();
        VariablesTextBox.Text = "{}";
        AddNode("CallMethod", 160, 200);
        RunLogTextBox.Text = string.Empty;
        DiagnosticsTextBox.Text = string.Empty;
        var flow = BuildFlowFromGraph();
        RenderFlowJson(flow);
        RenderVariables(flow);
        StatusText.Text = "新建流程完成";
    }

    private FlowDefinition BuildFlowFromGraph()
    {
        ApplyVariablesFromEditor();
        return FlowGraphMapper.ToFlow(Nodes.ToList(), Edges.ToList(), _loadedFlow);
    }

    private void BuildGraphFromFlow(FlowDefinition flow)
    {
        Nodes.Clear();
        Edges.Clear();
        var graph = FlowGraphMapper.FromFlow(flow);
        foreach (var node in graph.Nodes)
        {
            node.HasBreakpoint = _debug.HasBreakpoint(node.Id);
            Nodes.Add(node);
        }

        foreach (var edge in graph.Edges)
        {
            Edges.Add(edge);
        }

        _nodeCounter = Nodes.Count;
        AutoLayoutEngine.Layout(Nodes, Edges);
        RecalculateEdges();
        CanvasScroll.ScrollToHome();
        SelectedNode = Nodes.FirstOrDefault();
        RenderVariables(flow);
    }

    // ────────── JSON helpers ──────────

    private Dictionary<string, JsonNode?> ParseObjectNode(string json, string field)
    {
        try
        {
            var obj = JsonNode.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json) as JsonObject
                      ?? throw new InvalidOperationException($"{field} 必须是 JSON 对象。");
            var r = new Dictionary<string, JsonNode?>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in obj) r[kv.Key] = kv.Value;
            return r;
        }
        catch (JsonException ex) { throw new InvalidOperationException($"{field} JSON 错误: {ex.Message}"); }
    }

    private Dictionary<string, string> ParseStringMap(string json, string field)
    {
        try
        {
            var obj = JsonNode.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json) as JsonObject
                      ?? throw new InvalidOperationException($"{field} 必须是 JSON 对象。");
            var r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in obj) r[kv.Key] = kv.Value?.ToString() ?? string.Empty;
            return r;
        }
        catch (JsonException ex) { throw new InvalidOperationException($"{field} JSON 错误: {ex.Message}"); }
    }

    private static OnErrorStrategy ParseOnError(string raw) => Enum.TryParse<OnErrorStrategy>(raw, true, out var v) ? v : OnErrorStrategy.Stop;
    private void RenderFlowJson(FlowDefinition flow) => FlowJsonTextBox.Text = JsonSerializer.Serialize(flow, _jsonOptions);
    private void RenderVariables(FlowDefinition flow) =>
        VariablesTextBox.Text = JsonSerializer.Serialize(flow.Variables, _jsonOptions);

    private void ApplyVariablesFromEditor()
    {
        if (_loadedFlow is null)
        {
            return;
        }

        try
        {
            var obj = JsonNode.Parse(string.IsNullOrWhiteSpace(VariablesTextBox.Text) ? "{}" : VariablesTextBox.Text) as JsonObject
                      ?? throw new InvalidOperationException("变量必须是 JSON 对象。");
            var variables = new Dictionary<string, JsonNode?>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in obj)
            {
                variables[kv.Key] = kv.Value;
            }

            _loadedFlow = new FlowDefinition
            {
                FlowId = _loadedFlow.FlowId,
                Name = _loadedFlow.Name,
                Version = _loadedFlow.Version,
                Variables = variables,
                Steps = _loadedFlow.Steps,
                SourcePath = _loadedFlow.SourcePath
            };
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"变量 JSON 错误: {ex.Message}");
        }
    }

    private static void ApplyHeadedDebugDefaults(FlowDefinition flow)
    {
        if (flow.Variables.ContainsKey("Headless"))
        {
            flow.Variables["Headless"] = JsonValue.Create(false);
        }
    }

    private void OnStudioBreakpointHit(string stepId)
    {
        Dispatcher.BeginInvoke(() =>
        {
            HighlightCurrentStep(stepId);
            StatusText.Text = $"断点命中: {stepId}";
            RenderLiveWatch($"断点命中: {stepId}");
        });
    }

    private void OnStudioStepCompleted(StepExecutionResult result)
    {
        Dispatcher.BeginInvoke(() =>
        {
            HighlightCurrentStep(result.StepId);
            if (_debug.State == StudioExecutionState.Paused)
            {
                StatusText.Text = $"已暂停: {result.StepId}";
            }

            RenderLiveWatch($"{result.StepId} | {result.Status} | {result.DurationMs}ms");
            if (result.Status != StepStatus.Success)
            {
                RenderDiagnostics(result);
            }
        });
    }

    private void HighlightCurrentStep(string stepId)
    {
        foreach (var node in Nodes)
        {
            node.IsCurrentStep = node.Id.Equals(stepId, StringComparison.OrdinalIgnoreCase);
        }
    }

    private void ClearCurrentStepHighlight()
    {
        foreach (var node in Nodes)
        {
            node.IsCurrentStep = false;
        }
    }

    private void RenderLiveWatch(string headline)
    {
        var lines = new List<string> { headline, "", "变量:" };
        lines.AddRange(_debug.VariableWatch.Select(kv => $"  {kv.Key} = {kv.Value}"));
        RunLogTextBox.Text = string.Join(Environment.NewLine, lines);
    }

    private string FormatRunWatch(RuntimeRunResult run)
    {
        var result = run.Result;
        var lines = new List<string>
        {
            $"RunId: {result.RunId}",
            $"Success: {result.Success}",
            $"Steps: {result.Steps.Count}",
            $"JSON: {run.JsonReportPath}",
            $"MD: {run.MarkdownReportPath}",
            "",
            "变量:"
        };
        lines.AddRange(_debug.VariableWatch.Select(kv => $"  {kv.Key} = {kv.Value}"));
        lines.Add("");
        lines.AddRange(result.Steps.Select(s => $"{s.StepId} | {s.Status} | {s.DurationMs}ms | {s.ErrorMessage}"));
        return string.Join(Environment.NewLine, lines);
    }

    private void RenderDiagnostics(StepExecutionResult? failed)
    {
        if (failed is null)
        {
            DiagnosticsTextBox.Text = "无失败步骤";
            return;
        }

        var lines = new List<string>
        {
            $"Step: {failed.StepId} {failed.StepName}",
            $"Error: {failed.ErrorCode} {failed.ErrorMessage}"
        };
        foreach (var kv in failed.Diagnostics)
        {
            lines.Add($"{kv.Key}: {kv.Value}");
        }

        DiagnosticsTextBox.Text = string.Join(Environment.NewLine, lines);
    }

    private FlowJsonRepository CreateRepository() => new(IOPath.Combine(AppContext.BaseDirectory, "flow.schema.json"));
}
