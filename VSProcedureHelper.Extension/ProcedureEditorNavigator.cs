using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Editor;

namespace VSProcedureHelper.Extension;

internal static class ProcedureEditorNavigator
{
    public static async Task<bool> NavigateToAsync(
        VisualStudioExtensibility extensibility,
        IClientContext context,
        string? filePath,
        int startLine,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        var targetUri = new Uri(filePath);
        var targetDoc = await extensibility.Documents().OpenTextDocumentAsync(
            targetUri,
            cancellationToken);

        var zeroBasedLine = Math.Clamp(startLine - 1, 0, Math.Max(0, targetDoc.Lines.Count - 1));
        var lineStart = targetDoc.Lines[zeroBasedLine].Text.Start;
        var caretRange = new TextRange(lineStart, 0);

        using var targetView = await context.GetActiveTextViewAsync(cancellationToken);
        if (targetView is not null && targetView.Document.Uri == targetUri)
        {
            await extensibility.Editor().EditAsync(batch =>
            {
                targetView.AsEditable(batch).SetSelections([new Selection(caretRange, isReversed: false)]);
            }, cancellationToken);
        }

        return true;
    }
}