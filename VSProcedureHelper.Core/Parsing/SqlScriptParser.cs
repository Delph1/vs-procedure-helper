using Microsoft.SqlServer.TransactSql.ScriptDom;
using VSProcedureHelper.Core.Models;

namespace VSProcedureHelper.Core.Parsing;

internal sealed record ParsedProcedureRaw(
    string FullName,
    string Schema,
    string Name,
    string? FilePath,
    int StartLine,
    IReadOnlyList<string> CalledProcedures,
    IReadOnlyList<TableAccessInfo> TableAccesses,
    int BeginTranCount,
    int CommitTranCount,
    int RollbackTranCount,
    bool HasTranCountCheck);

public sealed class SqlScriptParser
{
    public IReadOnlyList<ProcedureNode> ParseScript(string sql, string? filePath = null)
    {
        var graph = BuildGraph([new SqlSourceInput(sql, filePath)]);
        return graph.Procedures.Values.ToList();
    }

    public DependencyGraphResult BuildGraph(IEnumerable<SqlSourceInput> sources)
    {
        var rawProcedures = new Dictionary<string, ParsedProcedureRaw>(StringComparer.OrdinalIgnoreCase);

        foreach (var source in sources)
        {
            var parser = new TSql160Parser(initialQuotedIdentifiers: true);
            using var reader = new StringReader(source.Sql);
            var fragment = parser.Parse(reader, out var errors);

            if (errors.Count > 0)
            {
                var first = errors[0];
                throw new FormatException(
                    $"T-SQL syntaxfel ({source.FilePath ?? "skript"}, rad {first.Line}): {first.Message}");
            }

            var visitor = new ProcedureCollectorVisitor(source.FilePath);
            fragment.Accept(visitor);

            foreach (var proc in visitor.Procedures)
            {
                rawProcedures[proc.FullName] = proc;
            }
        }

        return GraphAndRuleAnalyzer.Analyze(rawProcedures);
    }

    private sealed class ProcedureCollectorVisitor : TSqlConcreteFragmentVisitor
    {
        private readonly string? _filePath;
        public List<ParsedProcedureRaw> Procedures { get; } = [];

        public ProcedureCollectorVisitor(string? filePath) => _filePath = filePath;

        public override void ExplicitVisit(CreateProcedureStatement node)
            => AddProcedure(node.ProcedureReference?.Name, node.StartLine, node.StatementList);

        public override void ExplicitVisit(AlterProcedureStatement node)
            => AddProcedure(node.ProcedureReference?.Name, node.StartLine, node.StatementList);

        private void AddProcedure(SchemaObjectName? nameObj, int startLine, StatementList? body)
        {
            if (nameObj is null || body is null)
                return;

            var schema = NormalizeSchema(nameObj.SchemaIdentifier?.Value);
            var name = nameObj.BaseIdentifier.Value;
            var fullName = $"{schema}.{name}";

            var bodyVisitor = new ProcedureBodyVisitor();
            body.Accept(bodyVisitor);

            Procedures.Add(new ParsedProcedureRaw(
                FullName: fullName,
                Schema: schema,
                Name: name,
                FilePath: _filePath,
                StartLine: startLine,
                CalledProcedures: bodyVisitor.CalledProcedures.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                TableAccesses: bodyVisitor.TableAccesses,
                BeginTranCount: bodyVisitor.BeginTranCount,
                CommitTranCount: bodyVisitor.CommitTranCount,
                RollbackTranCount: bodyVisitor.RollbackTranCount,
                HasTranCountCheck: bodyVisitor.HasTranCountCheck));
        }
    }

    private sealed class ProcedureBodyVisitor : TSqlConcreteFragmentVisitor
    {
        private int _activeTranDepth;
        private readonly Stack<string> _statementContext = new();

        public List<string> CalledProcedures { get; } = [];
        public List<TableAccessInfo> TableAccesses { get; } = [];
        public int BeginTranCount { get; private set; }
        public int CommitTranCount { get; private set; }
        public int RollbackTranCount { get; private set; }
        public bool HasTranCountCheck { get; private set; }

        public override void ExplicitVisit(ExecuteStatement node)
        {
            if (node.ExecuteSpecification?.ExecutableEntity is ExecutableProcedureReference procRef
                && procRef.ProcedureReference?.ProcedureReference?.Name is { } target)
            {
                var schema = NormalizeSchema(target.SchemaIdentifier?.Value);
                CalledProcedures.Add($"{schema}.{target.BaseIdentifier.Value}");
            }

            base.ExplicitVisit(node);
        }

        public override void ExplicitVisit(BeginTransactionStatement node)
        {
            BeginTranCount++;
            _activeTranDepth++;
            base.ExplicitVisit(node);
        }

        public override void ExplicitVisit(CommitTransactionStatement node)
        {
            CommitTranCount++;
            _activeTranDepth = Math.Max(0, _activeTranDepth - 1);
            base.ExplicitVisit(node);
        }

        public override void ExplicitVisit(RollbackTransactionStatement node)
        {
            RollbackTranCount++;
            _activeTranDepth = 0;
            base.ExplicitVisit(node);
        }

        public override void ExplicitVisit(GlobalVariableExpression node)
        {
            if (string.Equals(node.Name, "@@TRANCOUNT", StringComparison.OrdinalIgnoreCase))
                HasTranCountCheck = true;

            base.ExplicitVisit(node);
        }

        public override void ExplicitVisit(SelectStatement node)
        {
            _statementContext.Push("SELECT");
            base.ExplicitVisit(node);
            _statementContext.Pop();
        }

        public override void ExplicitVisit(InsertStatement node)
        {
            _statementContext.Push("INSERT");
            base.ExplicitVisit(node);
            _statementContext.Pop();
        }

        public override void ExplicitVisit(UpdateStatement node)
        {
            _statementContext.Push("UPDATE");
            base.ExplicitVisit(node);
            _statementContext.Pop();
        }

        public override void ExplicitVisit(DeleteStatement node)
        {
            _statementContext.Push("DELETE");
            base.ExplicitVisit(node);
            _statementContext.Pop();
        }

        public override void ExplicitVisit(MergeStatement node)
        {
            _statementContext.Push("MERGE");
            base.ExplicitVisit(node);
            _statementContext.Pop();
        }

        public override void ExplicitVisit(NamedTableReference node)
        {
            if (node.SchemaObject is not { } obj)
                return;

            var schema = NormalizeSchema(obj.SchemaIdentifier?.Value);
            var table = obj.BaseIdentifier.Value;
            var op = _statementContext.Count > 0 ? _statementContext.Peek() : "SELECT";
            var hasNoLock = node.TableHints.Any(h => h.HintKind == TableHintKind.NoLock);

            TableAccesses.Add(new TableAccessInfo(
                Schema: schema,
                TableName: table,
                Operation: op,
                HasNoLock: hasNoLock,
                InsideTransaction: _activeTranDepth > 0));

            base.ExplicitVisit(node);
        }
    }

    internal static string NormalizeSchema(string? schema)
        => string.IsNullOrWhiteSpace(schema) ? "dbo" : schema.Trim();
}

public sealed record SqlSourceInput(string Sql, string? FilePath = null);