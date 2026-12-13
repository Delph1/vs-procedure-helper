using VSProcedureHelper.Core.Models;
using VSProcedureHelper.Core.Parsing;

namespace VSProcedureHelper.Core;

public sealed record ProcedureTreeRow(
    string ProcedureName,
    int Depth,
    string? FilePath,
    int StartLine,
    bool ExistsInGraph,
    IReadOnlyList<RiskFinding> Risks,
    IReadOnlyList<TableAccessInfo> TableAccesses);

public static class ProcedureTreeFlattener
{
    public static IReadOnlyList<ProcedureTreeRow> FlattenFromProcedure(
        DependencyGraphResult graph,
        string rootProcedureName,
        int maxDepth = 32)
    {
        if (string.IsNullOrWhiteSpace(rootProcedureName))
        {
            return [];
        }

        var result = new List<ProcedureTreeRow>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        AppendNode(graph, rootProcedureName, depth: 0, maxDepth, visited, result);
        return result;
    }

    private static void AppendNode(
        DependencyGraphResult graph,
        string procedureName,
        int depth,
        int maxDepth,
        HashSet<string> visited,
        List<ProcedureTreeRow> output)
    {
        if (depth > maxDepth)
        {
            return;
        }

        var node = FindProcedure(graph, procedureName);
        var navTarget = NavigationTargetResolver.Resolve(graph, procedureName);

        var resolvedName = node?.FullName ?? procedureName;
        var filePath = node?.FilePath ?? navTarget.FilePath;
        var startLine = node is { StartLine: > 0 } ? node.StartLine : navTarget.StartLine;
        var exists = node is not null || navTarget.ExistsInGraph;

        output.Add(new ProcedureTreeRow(
            ProcedureName: resolvedName,
            Depth: depth,
            FilePath: filePath,
            StartLine: startLine,
            ExistsInGraph: exists,
            Risks: node?.Risks ?? [],
            TableAccesses: node?.TableAccesses ?? []));

        if (node is null || node.CalledProcedures.Count == 0)
        {
            return;
        }

        // Bryt cykel om vi redan expanderat samma procedur i aktuell gren
        if (!visited.Add(node.FullName))
        {
            return;
        }

        foreach (var calledName in node.CalledProcedures)
        {
            AppendNode(graph, calledName, depth + 1, maxDepth, visited, output);
        }

        visited.Remove(node.FullName);
    }

    public static ProcedureNode? FindProcedure(DependencyGraphResult graph, string procedureName)
    {
        if (graph.Procedures.TryGetValue(procedureName, out var exact))
        {
            return exact;
        }

        var normalizedInput = NormalizeName(procedureName);

        foreach (var kvp in graph.Procedures)
        {
            if (string.Equals(kvp.Key, procedureName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(kvp.Value.FullName, procedureName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(NormalizeName(kvp.Value.FullName), normalizedInput, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(kvp.Value.Name, normalizedInput, StringComparison.OrdinalIgnoreCase))
            {
                return kvp.Value;
            }
        }

        return null;
    }

    private static string NormalizeName(string name) =>
        name.Replace("[", string.Empty).Replace("]", string.Empty).Trim();
}