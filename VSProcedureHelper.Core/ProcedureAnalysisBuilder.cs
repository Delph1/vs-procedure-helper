using VSProcedureHelper.Core.Models;

namespace VSProcedureHelper.Core;

public sealed record ProcedureAnalysisSummary(
    string RootProcedureName,
    IReadOnlyList<ProcedureTreeRow> HierarchyRows,
    IReadOnlyList<TableSummaryRow> Tables,
    IReadOnlyList<RiskFinding> Risks);

public static class ProcedureAnalysisBuilder
{
    public static ProcedureAnalysisSummary Build(DependencyGraphResult graph, string rootProcedureName)
    {
        var rows = ProcedureTreeFlattener.FlattenFromProcedure(graph, rootProcedureName);

        var procedureNamesInTree = new HashSet<string>(
            rows.Select(r => r.ProcedureName),
            StringComparer.OrdinalIgnoreCase);

        // Filtrera tabeller till de som används i hierarkin (fallback till alla om ingen matchar)
        var scopedTables = graph.Tables
            .Where(t => t.AccessedByProcedures.Any(p => procedureNamesInTree.Contains(p)))
            .ToList();

        var tables = scopedTables.Count > 0 ? scopedTables : graph.Tables.ToList();

        // Samla unika risker från procedurerna i trädet samt från tabellerna
        var riskMap = new Dictionary<string, RiskFinding>(StringComparer.OrdinalIgnoreCase);

        foreach (var risk in rows.SelectMany(r => r.Risks).Concat(tables.SelectMany(t => t.Risks)))
        {
            var key = $"{risk.Kind}|{risk.Severity}|{risk.Code}|{risk.RelatedObject}|{risk.Message}";
            riskMap.TryAdd(key, risk);
        }

        return new ProcedureAnalysisSummary(
            RootProcedureName: rootProcedureName,
            HierarchyRows: rows,
            Tables: tables,
            Risks: riskMap.Values.ToList());
    }
}