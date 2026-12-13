using System.Text.RegularExpressions;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace VSProcedureHelper.Core;

public static partial class ProcedureCursorResolver
{
    [GeneratedRegex(@"\b(?:EXEC(?:UTE)?)\s+(?:@\w+\s*=\s*)?([\[\]\w]+(?:\.[\[\]\w]+)?)", RegexOptions.IgnoreCase)]
    private static partial Regex ExecLineRegex();

    [GeneratedRegex(@"[\[\]\w]+(?:\.[\[\]\w]+)?")]
    private static partial Regex IdentifierRegex();

    public static string? ResolveProcedureAtCursor(string sqlText, int caretOffset)
    {
        if (string.IsNullOrWhiteSpace(sqlText))
        {
            return null;
        }

        caretOffset = Math.Clamp(caretOffset, 0, sqlText.Length);

        // 1. Försök via ScriptDom på aktuell rad/offset (fångar EXEC och CREATE PROCEDURE)
        var parser = new TSql160Parser(initialQuotedIdentifiers: true);
        using var reader = new StringReader(sqlText);
        var fragment = parser.Parse(reader, out _);

        var visitor = new CursorProcedureVisitor(caretOffset);
        fragment?.Accept(visitor);
        if (!string.IsNullOrWhiteSpace(visitor.FoundProcedure))
        {
            return visitor.FoundProcedure;
        }

        // 2. Fallback: kontrollera aktuell rad för EXEC <proc>
        var lineStart = sqlText.LastIndexOf('\n', Math.Max(0, caretOffset - 1)) + 1;
        var lineEnd = sqlText.IndexOf('\n', caretOffset);
        if (lineEnd < 0) lineEnd = sqlText.Length;
        var currentLine = sqlText[lineStart..lineEnd];

        var execMatch = ExecLineRegex().Match(currentLine);
        if (execMatch.Success)
        {
            return NormalizeName(execMatch.Groups[1].Value);
        }

        // 3. Fallback: identifierare direkt under markören om den innehåller punkt (t.ex. dbo.usp_...)
        foreach (Match m in IdentifierRegex().Matches(currentLine))
        {
            var absStart = lineStart + m.Index;
            var absEnd = absStart + m.Length;
            if (caretOffset >= absStart && caretOffset <= absEnd && m.Value.Contains('.'))
            {
                return NormalizeName(m.Value);
            }
        }

        // 4. Sista utväg: första EXEC i skriptet (smidigt i testskript som ditt BookStore-exempel)
        return visitor.FirstExecInScript;
    }

    private static string NormalizeName(string raw) =>
        raw.Replace("[", string.Empty).Replace("]", string.Empty).Trim();

    private sealed class CursorProcedureVisitor(int caretOffset) : TSqlFragmentVisitor
    {
        public string? FoundProcedure { get; private set; }
        public string? FirstExecInScript { get; private set; }

        public override void ExplicitVisit(ExecuteStatement node)
        {
            if (node.ExecuteSpecification?.ExecutableEntity is ExecutableProcedureReference procRef &&
                procRef.ProcedureReference?.ProcedureReference?.Name is { } schemaObj)
            {
                var name = FormatSchemaObjectName(schemaObj);
                FirstExecInScript ??= name;

                if (ContainsOffset(node, caretOffset))
                {
                    FoundProcedure = name;
                }
            }

            base.ExplicitVisit(node);
        }

        public override void ExplicitVisit(CreateProcedureStatement node)
        {
            if (node.ProcedureReference?.Name is { } schemaObj && ContainsOffset(node, caretOffset))
            {
                FoundProcedure ??= FormatSchemaObjectName(schemaObj);
            }

            base.ExplicitVisit(node);
        }

        private static bool ContainsOffset(TSqlFragment fragment, int offset) =>
            offset >= fragment.StartOffset && offset <= fragment.StartOffset + fragment.FragmentLength;

        private static string FormatSchemaObjectName(SchemaObjectName name) =>
            name.SchemaIdentifier is not null
                ? $"{name.SchemaIdentifier.Value}.{name.BaseIdentifier.Value}"
                : name.BaseIdentifier.Value;
    }
}