using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace VSProcedureHelper.Core;

public sealed record ProcedureInfo(
    string Schema,
    string Name,
    int StartLine,
    IReadOnlyList<string> CalledProcedures,
    IReadOnlyList<TableAccess> TableAccesses,
    bool HasTransactionStart,
    bool HasCommit,
    bool HasRollback,
    bool HasNoLock);

public sealed record TableAccess(
    string Schema,
    string TableName,
    string Operation);

public sealed class SqlScriptAnalyzer
{
    public IReadOnlyList<ProcedureInfo> AnalyzeScript(string sqlScript)
    {
        var parser = new TSql160Parser(initialQuotedIdentifiers: true);
        using var reader = new StringReader(sqlScript);
        var fragment = parser.Parse(reader, out var errors);

        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                $"T-SQL parse error on line {errors[0].Line}: {errors[0].Message}");
        }

        var visitor = new ProcedureVisitor();
        fragment.Accept(visitor);
        return visitor.Procedures;
    }

    private sealed class ProcedureVisitor : TSqlConcreteFragmentVisitor
    {
        public List<ProcedureInfo> Procedures { get; } = [];

        public override void ExplicitVisit(CreateProcedureStatement node)
            => ProcessProcedure(node.ProcedureReference?.Name, node.StartLine, node.StatementList);

        public override void ExplicitVisit(AlterProcedureStatement node)
            => ProcessProcedure(node.ProcedureReference?.Name, node.StartLine, node.StatementList);

        private void ProcessProcedure(SchemaObjectName? procName, int startLine, StatementList? body)
        {
            if (procName is null || body is null)
                return;

            var schema = string.IsNullOrWhiteSpace(procName.SchemaIdentifier?.Value)
                ? "dbo"
                : procName.SchemaIdentifier!.Value;
            var name = procName.BaseIdentifier.Value;

            var inner = new ProcedureBodyVisitor();
            body.Accept(inner);

            Procedures.Add(new ProcedureInfo(
                Schema: schema,
                Name: name,
                StartLine: startLine,
                CalledProcedures: inner.CalledProcedures.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                TableAccesses: inner.TableAccesses.Distinct().ToList(),
                HasTransactionStart: inner.HasTransactionStart,
                HasCommit: inner.HasCommit,
                HasRollback: inner.HasRollback,
                HasNoLock: inner.HasNoLock));
        }
    }

    private sealed class ProcedureBodyVisitor : TSqlConcreteFragmentVisitor
    {
        public List<string> CalledProcedures { get; } = [];
        public List<TableAccess> TableAccesses { get; } = [];
        public bool HasTransactionStart { get; private set; }
        public bool HasCommit { get; private set; }
        public bool HasRollback { get; private set; }
        public bool HasNoLock { get; private set; }

        public override void ExplicitVisit(ExecuteStatement node)
        {
            if (node.ExecuteSpecification?.ExecutableEntity is ExecutableProcedureReference procRef
                && procRef.ProcedureReference?.ProcedureReference?.Name is { } target)
            {
                var full = target.SchemaIdentifier is { Value: { Length: > 0 } s }
                    ? $"{s}.{target.BaseIdentifier.Value}"
                    : $"dbo.{target.BaseIdentifier.Value}";
                CalledProcedures.Add(full);
            }
        }

        public override void ExplicitVisit(BeginTransactionStatement node) => HasTransactionStart = true;
        public override void ExplicitVisit(CommitTransactionStatement node) => HasCommit = true;
        public override void ExplicitVisit(RollbackTransactionStatement node) => HasRollback = true;

        public override void ExplicitVisit(TableHint node)
        {
            if (node.HintKind == TableHintKind.NoLock)
                HasNoLock = true;
        }

        public override void ExplicitVisit(NamedTableReference node)
        {
            if (node.SchemaObject is not { } obj)
                return;

            var schema = string.IsNullOrWhiteSpace(obj.SchemaIdentifier?.Value)
                ? "dbo"
                : obj.SchemaIdentifier!.Value;
            var table = obj.BaseIdentifier.Value;

            // Förenklad klassificering beroende på förälder/kontext; förfinas i nästa steg
            TableAccesses.Add(new TableAccess(schema, table, "REFERENCE"));
        }
    }
}