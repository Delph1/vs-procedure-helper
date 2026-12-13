using VSProcedureHelper.Core.Models;

namespace VSProcedureHelper.Core.Parsing;

internal static class GraphAndRuleAnalyzer
{
    public static DependencyGraphResult Analyze(
        IReadOnlyDictionary<string, ParsedProcedureRaw> rawProcedures)
    {
        var callersMap = rawProcedures.Keys.ToDictionary(
            k => k,
            _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            StringComparer.OrdinalIgnoreCase);

        foreach (var (caller, raw) in rawProcedures)
        {
            foreach (var callee in raw.CalledProcedures)
            {
                if (callersMap.TryGetValue(callee, out var callers))
                    callers.Add(caller);
            }
        }

        var sccs = FindStronglyConnectedComponents(rawProcedures);
        var procNodes = new Dictionary<string, ProcedureNode>(StringComparer.OrdinalIgnoreCase);

        foreach (var (procName, raw) in rawProcedures)
        {
            var risks = new List<RiskFinding>();

            // 1. Direkt rekursion
            if (raw.CalledProcedures.Contains(procName, StringComparer.OrdinalIgnoreCase))
            {
                risks.Add(new RiskFinding(
                    RiskKind.RecursiveCall,
                    "Warning",
                    "REC001",
                    $"Direkt rekursivt anrop: {procName} anropar sig själv.",
                    procName));
            }

            // 2. Cirkulära beroenden / indirekt cykel via SCC
            var scc = sccs.FirstOrDefault(c => c.Contains(procName, StringComparer.OrdinalIgnoreCase));
            if (scc is { Count: > 1 })
            {
                var members = string.Join(" -> ", scc.OrderBy(x => x)) + $" -> {scc.OrderBy(x => x).First()}";
                risks.Add(new RiskFinding(
                    RiskKind.CircularDependency,
                    "Warning",
                    "CYC001",
                    $"Cirkulärt beroende i procedurkedja: {members}.",
                    members));
            }

            // 3. Transaktionsgränser
            if (raw.BeginTranCount != raw.CommitTranCount + raw.RollbackTranCount && raw.BeginTranCount > 0)
            {
                risks.Add(new RiskFinding(
                    RiskKind.TransactionBoundary,
                    "Warning",
                    "TRN001",
                    $"Obalanserad transaktionshantering ({raw.BeginTranCount} BEGIN TRAN, {raw.CommitTranCount} COMMIT, {raw.RollbackTranCount} ROLLBACK).",
                    procName));
            }

            if (raw.CalledProcedures.Count > 0 && raw.BeginTranCount > 0 && !raw.HasTranCountCheck)
            {
                risks.Add(new RiskFinding(
                    RiskKind.TransactionBoundary,
                    "Info",
                    "TRN002",
                    "Transaktion startas i procedur som anropar underprocedurer utan @@TRANCOUNT-kontroll.",
                    procName));
            }

            // 4. Potentiella låsningsrisker
            var hasWriteInTran = raw.TableAccesses.Any(t =>
                t.InsideTransaction && t.Operation is "INSERT" or "UPDATE" or "DELETE" or "MERGE");
            var hasReadAfterWriteInTran = hasWriteInTran && raw.TableAccesses.Any(t =>
                t.InsideTransaction && t.Operation == "SELECT");

            if (hasReadAfterWriteInTran)
            {
                risks.Add(new RiskFinding(
                    RiskKind.LockRisk,
                    "Warning",
                    "LCK001",
                    "Läsning (SELECT) efter skrivoperation i aktiv transaktion kan förlänga lås och öka blockering/deadlock-risk.",
                    procName));
            }

            foreach (var noLockTable in raw.TableAccesses.Where(t => t.HasNoLock))
            {
                risks.Add(new RiskFinding(
                    RiskKind.LockRisk,
                    "Info",
                    "LCK002",
                    $"NOLOCK används på {noLockTable.Schema}.{noLockTable.TableName} ({noLockTable.Operation}).",
                    $"{noLockTable.Schema}.{noLockTable.TableName}"));
            }

            procNodes[procName] = new ProcedureNode(
                FullName: raw.FullName,
                Schema: raw.Schema,
                Name: raw.Name,
                FilePath: raw.FilePath,
                StartLine: raw.StartLine,
                CalledProcedures: raw.CalledProcedures,
                CallerProcedures: [.. callersMap[procName].OrderBy(x => x)], TableAccesses: raw.TableAccesses,
                BeginTranCount: raw.BeginTranCount,
                CommitTranCount: raw.CommitTranCount,
                RollbackTranCount: raw.RollbackTranCount,
                HasTranCountCheck: raw.HasTranCountCheck,
                Risks: risks);
        }

        // Aggregera tabellöversikt
        var tableGroups = procNodes.Values
            .SelectMany(p => p.TableAccesses.Select(t => (Proc: p, Access: t)))
            .GroupBy(x => $"{x.Access.Schema}.{x.Access.TableName}", StringComparer.OrdinalIgnoreCase);

        var tables = tableGroups
            .Select(g =>
            {
                var first = g.First().Access;
                var ops = g.Select(x => x.Access.Operation).Distinct().OrderBy(o => o).ToList();
                var procs = g.Select(x => x.Proc.FullName).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p).ToList();
                List<RiskFinding> tableRisks = [];

                if (g.Any(x => x.Access.HasNoLock) && ops.Any(o => o is "INSERT" or "UPDATE" or "DELETE" or "MERGE"))
                {
                    tableRisks.Add(new RiskFinding(
                        RiskKind.LockRisk,
                        "Warning",
                        "LCK003",
                        $"Tabellen {g.Key} läses med NOLOCK samtidigt som skrivoperationer förekommer i analysen.",
                        g.Key));
                }

                return new TableSummaryRow(
                    FullName: g.Key,
                    Schema: first.Schema,
                    TableName: first.TableName,
                    Operations: ops,
                    AccessedByProcedures: procs,
                    Risks: tableRisks);
            })
            .OrderBy(t => t.FullName)
            .ToList();

        return new DependencyGraphResult(procNodes, tables);
    }

    // Tarjans algoritm för starkt sammanhängande komponenter (cykeldetektering)
    private static List<List<string>> FindStronglyConnectedComponents(
        IReadOnlyDictionary<string, ParsedProcedureRaw> procedures)
    {
        int index = 0;
        var indices = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var lowLink = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var onStack = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stack = new Stack<string>();
        var result = new List<List<string>>();

        void StrongConnect(string v)
        {
            indices[v] = index;
            lowLink[v] = index;
            index++;
            stack.Push(v);
            onStack.Add(v);

            if (procedures.TryGetValue(v, out var raw))
            {
                foreach (var w in raw.CalledProcedures)
                {
                    if (!procedures.ContainsKey(w))
                        continue;

                    if (procedures.TryGetValue(w, out var targetProc))
                    {
                        foreach (var wNext in targetProc.CalledProcedures)
                        {
                            if (!procedures.ContainsKey(wNext))
                                continue;

                            if (!indices.ContainsKey(wNext))
                            {
                                StrongConnect(wNext);
                                lowLink[v] = Math.Min(lowLink[v], lowLink[wNext]);
                            }
                            else if (onStack.Contains(wNext) && indices.TryGetValue(wNext, out var wIndex))
                            {
                                lowLink[v] = Math.Min(lowLink[v], wIndex);
                            }
                        }
                    }
                }
            }

            if (lowLink[v] == indices[v])
            {
                var component = new List<string>();
                string w;
                do
                {
                    w = stack.Pop();
                    onStack.Remove(w);
                    component.Add(w);
                } while (!string.Equals(w, v, StringComparison.OrdinalIgnoreCase));

                result.Add(component);
            }
        }

        foreach (var key in procedures.Keys)
        {
            if (!indices.ContainsKey(key))
                StrongConnect(key);
        }

        return result;
    }
}