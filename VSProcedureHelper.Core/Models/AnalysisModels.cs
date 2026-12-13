namespace VSProcedureHelper.Core.Models;

public enum RiskKind
{
    RecursiveCall,
    CircularDependency,
    TransactionBoundary,
    LockRisk
}

public sealed record RiskFinding(
    RiskKind Kind,
    string Severity,
    string Code,
    string Message,
    string? RelatedObject = null);

public sealed record TableAccessInfo(
    string Schema,
    string TableName,
    string Operation,
    bool HasNoLock,
    bool InsideTransaction);

public sealed record ProcedureNode(
    string FullName,
    string Schema,
    string Name,
    string? FilePath,
    int StartLine,
    IReadOnlyList<string> CalledProcedures,
    IReadOnlyList<string> CallerProcedures,
    IReadOnlyList<TableAccessInfo> TableAccesses,
    int BeginTranCount,
    int CommitTranCount,
    int RollbackTranCount,
    bool HasTranCountCheck,
    IReadOnlyList<RiskFinding> Risks);

public sealed record TableSummaryRow(
    string FullName,
    string Schema,
    string TableName,
    IReadOnlyList<string> Operations,
    IReadOnlyList<string> AccessedByProcedures,
    IReadOnlyList<RiskFinding> Risks);

public sealed record DependencyGraphResult(
    IReadOnlyDictionary<string, ProcedureNode> Procedures,
    IReadOnlyList<TableSummaryRow> Tables);