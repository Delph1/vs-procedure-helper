using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.Extensibility;

namespace VSProcedureHelper.Extension;

[VisualStudioContribution]
public class VSProcedureHelperExtension : Microsoft.VisualStudio.Extensibility.Extension
{
    public override ExtensionConfiguration ExtensionConfiguration => new()
    {
        Metadata = new(
            id: "VSProcedureHelper.b6c8d2a1-4e7f-4a2b-9c3d-1e5f6a7b8c9d",
            version: new Version(0, 3, 0),
            publisherName: "Andreas Galistel",
            displayName: "VS Procedure Helper",
            description: "Navigera till procedurer, visa beroendeträd, risker och tabeller.")
    };

    protected override void InitializeServices(IServiceCollection services)
    {
        base.InitializeServices(services);
    }
}