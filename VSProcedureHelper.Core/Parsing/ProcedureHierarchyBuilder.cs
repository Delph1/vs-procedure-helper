using System.Text.RegularExpressions;
using VSProcedureHelper.Core.Models;

namespace VSProcedureHelper.Core.Parsing;

public enum HierarchyDirection
{
    Downstream, // Vilka procedurer/tabeller denna procedur anropar
    Upstream    // Vilka procedurer som anropar denna procedur
}

public sealed record HierarchyTreeNode(
    string FullName,
    int Depth,
    string? FilePath,
    int StartLine,
    IReadOnlyList<RiskFinding> Risks,
    IReadOnlyList<HierarchyTreeNode> Children);

public partial class ProcedureHierarchyBuilder
{
    [GeneratedRegex(@"(\[?[A-Za-z0-9_]+\]?\s*\.\s*)?\[?[A-Za-z0-9_]+\]?")]
    private static partial Regex ProcedureNameRegex();
    public static string? ExtractProcedureNameAtOffset(string text, int caretOffset)
    {
        if (string.IsNullOrEmpty(text) || caretOffset < 0 || caretOffset > text.Length)
            return null;

        // Matchar ord/identifierare som [dbo].[usp_Test], dbo.usp_Test eller usp_Test
        var matches = ProcedureNameRegex().Matches(text);
        foreach (Match m in matches)
        {
            if (caretOffset >= m.Index && caretOffset <= m.Index + m.Length)
            {
                var cleaned = m.Value.Replace("[", "").Replace("]", "").Replace(" ", "");
                var parts = cleaned.Split('.', StringSplitOptions.RemoveEmptyEntries);
                return parts.Length == 2
                    ? $"{parts[0]}.{parts[1]}"
                    : parts.Length == 1
                        ? $"dbo.{parts[0]}"
                        : null;
            }
        }

        return null;
    }

    public static HierarchyTreeNode? BuildTree(
        DependencyGraphResult graph,
        string rootProcedureFullName,
        HierarchyDirection direction = HierarchyDirection.Downstream,
        int maxDepth = 8)
    {
        if (!graph.Procedures.TryGetValue(rootProcedureFullName, out var root))
            return null;

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return BuildNode(root, 0, visited);

        HierarchyTreeNode BuildNode(ProcedureNode current, int depth, HashSet<string> path)
        {
            var nextPath = new HashSet<string>(path, StringComparer.OrdinalIgnoreCase) { current.FullName };
            var children = new List<HierarchyTreeNode>();

            if (depth < maxDepth)
            {
                var targets = direction == HierarchyDirection.Downstream
                    ? current.CalledProcedures
                    : current.CallerProcedures;

                foreach (var targetName in targets)
                {
                    if (path.Contains(targetName))
                    {
                        // Markera cykel/rekursion utan oändlig loop
                        var cycleRisks = new List<RiskFinding>
                        {
                            new(
                                RiskKind.RecursiveCall,
                                "Warning",
                                "REC_CYCLE",
                                $"Cykel/rekursion detekterad vid {targetName}.",
                                targetName)
                        };

                        if (graph.Procedures.TryGetValue(targetName, out var cycleTarget))
                        {
                            children.Add(new HierarchyTreeNode(
                                FullName: cycleTarget.FullName,
                                Depth: depth + 1,
                                FilePath: cycleTarget.FilePath,
                                StartLine: cycleTarget.StartLine,
                                Risks: cycleRisks,
                                Children: []));
                        }
                        continue;
                    }

                    if (graph.Procedures.TryGetValue(targetName, out var nextProc))
                    {
                        children.Add(BuildNode(nextProc, depth + 1, nextPath));
                    }
                }
            }

            return new HierarchyTreeNode(
                FullName: current.FullName,
                Depth: depth,
                FilePath: current.FilePath,
                StartLine: current.StartLine,
                Risks: current.Risks,
                Children: children);
        }
    }
}