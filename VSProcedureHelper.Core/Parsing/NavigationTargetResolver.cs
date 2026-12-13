using VSProcedureHelper.Core.Models;

namespace VSProcedureHelper.Core.Parsing;

public sealed record ProcedureNavigationTarget(
    string ProcedureFullName,
    string? FilePath,
    int StartLine,
    bool ExistsInGraph,
    IReadOnlyList<RiskFinding> Risks,
    IReadOnlyList<TableAccessInfo> TableAccesses);

public static class NavigationTargetResolver
{
    public static ProcedureNavigationTarget Resolve(
        DependencyGraphResult graph,
        string procedureFullName)
    {
        if (graph.Procedures.TryGetValue(procedureFullName, out var node))
        {
            return new ProcedureNavigationTarget(
                ProcedureFullName: node.FullName,
                FilePath: node.FilePath,
                StartLine: node.StartLine,
                ExistsInGraph: true,
                Risks: node.Risks,
                TableAccesses: node.TableAccesses);
        }

        return new ProcedureNavigationTarget(
            ProcedureFullName: procedureFullName,
            FilePath: null,
            StartLine: 1,
            ExistsInGraph: false,
            Risks: [],
            TableAccesses: []);
    }
}