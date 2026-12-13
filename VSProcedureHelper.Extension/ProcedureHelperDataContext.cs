using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.UI;
using VSProcedureHelper.Core;
using VSProcedureHelper.Core.Models;
using VSProcedureHelper.Core.Parsing;

namespace VSProcedureHelper.Extension;

public sealed class ProcedureHelperDataContext : INotifyPropertyChanged
{
    private VisualStudioExtensibility? _extensibility;
    private IClientContext? _clientContext;
    private string _statusText = "Öppna en .sql-fil och kör kommandot för att analysera vald procedur.";

    public ProcedureHelperDataContext()
    {
        NavigateToNodeCommand = new AsyncCommand(async (parameter, ct) =>
        {
            if (parameter is not ProcedureTreeRow { ExistsInGraph: true } row ||
                _extensibility is null ||
                _clientContext is null)
            {
                return;
            }

            await ProcedureEditorNavigator.NavigateToAsync(
                _extensibility,
                _clientContext,
                row.FilePath,
                row.StartLine,
                ct);
        });
    }

    public IAsyncCommand NavigateToNodeCommand { get; }

    public string StatusText
    {
        get => _statusText;
        set
        {
            if (_statusText == value) return;
            _statusText = value;
            OnPropertyChanged();
        }
    }

    public ObservableCollection<ProcedureTreeRow> HierarchyRows { get; } = [];
    public ObservableCollection<TableSummaryRow> Tables { get; } = [];
    public ObservableCollection<RiskFinding> Risks { get; } = [];

    public void SetNavigationContext(VisualStudioExtensibility extensibility, IClientContext clientContext)
    {
        _extensibility = extensibility;
        _clientContext = clientContext;
    }

    public void UpdateFromGraph(
        DependencyGraphResult graph,
        string rootProcedure,
        HierarchyDirection direction = HierarchyDirection.Downstream)
    {
        HierarchyRows.Clear();
        Tables.Clear();
        Risks.Clear();

        var rootNode = ProcedureHierarchyBuilder.BuildTree(graph, rootProcedure, direction);
        if (rootNode is null)
        {
            StatusText = $"Proceduren '{rootProcedure}' hittades inte i analysen.";
            return;
        }

        var summary = ProcedureAnalysisBuilder.Build(graph, rootProcedure);
        StatusText = $"Procedur: {rootNode.FullName} (rad {rootNode.StartLine}) • Riktning: {direction}";

        foreach (var row in summary.HierarchyRows)
        {
            HierarchyRows.Add(row);
        }

        foreach (var table in summary.Tables)
        {
            Tables.Add(table);
        }

        foreach (var risk in summary.Risks)
        {
            Risks.Add(risk);
        }
    }

    public void UpdateFromAnalysis(
        DependencyGraphResult graph,
        string rootProcedure,
        ProcedureNavigationTarget target,
        HierarchyDirection direction = HierarchyDirection.Downstream)
    {
        UpdateFromGraph(graph, rootProcedure, direction);

        if (target.ExistsInGraph)
        {
            var locationText = string.IsNullOrWhiteSpace(target.FilePath)
                ? $"rad {target.StartLine}"
                : $"{Path.GetFileName(target.FilePath)} : rad {target.StartLine}";
            StatusText = $"{StatusText} • Mål: {locationText}";
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}