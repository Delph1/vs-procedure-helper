using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Commands;
using Microsoft.VisualStudio.Extensibility.Editor;
using Microsoft.VisualStudio.Extensibility.Shell;
using System.Text;
using VSProcedureHelper.Core;
using VSProcedureHelper.Core.Parsing;

namespace VSProcedureHelper.Extension;

[VisualStudioContribution]
public class InspectProcedureHierarchyCommand : Command
{
    public override CommandConfiguration CommandConfiguration => new(
        displayName: "Visa procedurhierarki och risker")
    {
        Placements = [CommandPlacement.KnownPlacements.ToolsMenu],
    };

    public override async Task ExecuteCommandAsync(
        IClientContext context,
        CancellationToken cancellationToken)
    {
        using var textView = await context.GetActiveTextViewAsync(cancellationToken);
        if (textView is null)
        {
            await this.Extensibility.Shell().ShowPromptAsync(
                "Öppna en .sql-fil med en procedur först.",
                PromptOptions.OK,
                cancellationToken);
            return;
        }

        var doc = textView.Document;
        var fullText = doc.Text.CopyToString();
        var caretPos = textView.Selection.ActivePosition.Offset;

        var procName = ProcedureHierarchyBuilder.ExtractProcedureNameAtOffset(fullText, caretPos)
                       ?? ProcedureCursorResolver.ResolveProcedureAtCursor(fullText, caretPos);

        if (procName is null)
        {
            await this.Extensibility.Shell().ShowPromptAsync(
                "Kunde inte hitta något procedurnamn vid markören.",
                PromptOptions.OK,
                cancellationToken);
            return;
        }

        // 1. Läs in samtliga .sql-filer i repositoryt/solutionen
        var inputs = SqlWorkspaceScanner.LoadAllSqlFiles(doc.Uri.LocalPath, fullText);
        var parser = new SqlScriptParser();
        var graph = parser.BuildGraph(inputs);

        var target = NavigationTargetResolver.Resolve(graph, procName);
        var tree = ProcedureHierarchyBuilder.BuildTree(graph, procName);

        // 2. Hoppa direkt till procedurdefinitionen om den hittades i en fil i repot
        if (target.ExistsInGraph && !string.IsNullOrWhiteSpace(target.FilePath))
        {
            var targetUri = new Uri(target.FilePath);
            var targetDoc = await this.Extensibility.Documents().OpenTextDocumentAsync(
                targetUri,
                cancellationToken);

            var zeroBasedLine = Math.Clamp(target.StartLine - 1, 0, Math.Max(0, targetDoc.Lines.Count - 1));
            var lineStart = targetDoc.Lines[zeroBasedLine].Text.Start;
            var caretRange = new TextRange(lineStart, 0);

            using var targetView = await context.GetActiveTextViewAsync(cancellationToken);
            if (targetView is not null && targetView.Document.Uri == targetUri)
            {
                await this.Extensibility.Editor().EditAsync(batch =>
                {
                    targetView.AsEditable(batch).SetSelections([new Selection(caretRange, isReversed: false)]);
                }, cancellationToken);
            }
        }

        // 3. Visa analysresultat för proceduren
        var sb = new StringBuilder();
        sb.AppendLine($"Procedur: {procName}");
        sb.AppendLine($"Hittade procedurer i repot: {graph.Procedures.Count}");
        sb.AppendLine($"Tabeller i översikten: {graph.Tables.Count}");

        if (!target.ExistsInGraph)
        {
            sb.AppendLine("Definition: Hittades inte i någon .sql-fil i repositoryt.");
        }
        else if (!string.IsNullOrWhiteSpace(target.FilePath))
        {
            sb.AppendLine($"Hoppade till: {Path.GetFileName(target.FilePath)} (rad {target.StartLine})");
        }

        if (tree is { Risks.Count: > 0 })
        {
            sb.AppendLine("Riskmarkeringar:");
            foreach (var r in tree.Risks)
                sb.AppendLine($"- [{r.Severity}] {r.Code}: {r.Message}");
        }

        await this.Extensibility.Shell().ShowPromptAsync(
            sb.ToString(),
            PromptOptions.OK,
            cancellationToken);
    }
}