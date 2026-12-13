using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.ToolWindows;
using Microsoft.VisualStudio.Extensibility.UI;
using Microsoft.VisualStudio.RpcContracts.RemoteUI;
using VSProcedureHelper.Core.Models;

namespace VSProcedureHelper.Extension;

[VisualStudioContribution]
public sealed class ProcedureHelperToolWindow : ToolWindow
{
    private readonly ProcedureHelperDataContext _dataContext = new();

    public ProcedureHelperToolWindow()
    {
        Title = "VS Procedure Helper";
    }

    public override ToolWindowConfiguration ToolWindowConfiguration => new();

    public override Task<IRemoteUserControl> GetContentAsync(CancellationToken cancellationToken)
        => Task.FromResult<IRemoteUserControl>(new ProcedureHelperRemoteControl(_dataContext));

    public void UpdateAnalysis(DependencyGraphResult graph, string rootProcedure)
        => _dataContext.UpdateFromGraph(graph, rootProcedure);
}

internal sealed class ProcedureHelperRemoteControl(ProcedureHelperDataContext dataContext)
    : RemoteUserControl(dataContext);