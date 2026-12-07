using DigitalBrain.Identity.Local.Custody;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Kernel.Platform;

// The brain store's custody rules, checked when the silo starts (the kernel composition runs them).
public static class BrainStoreCustody
{
    public static void Validate(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var options = services.GetRequiredService<IOptions<OsBrainStoreOptions>>().Value;
        var configured = services.GetRequiredService<IMasterKeyCustody>() is ConfiguredMasterKeyCustody;
        if (options.Custody == MasterKeyCustodyKind.Tpm && configured)
        { throw new InvalidOperationException("TPM custody requires the Windows connector and an available TPM."); }
    }
}
