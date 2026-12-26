using IntoChat.Host.Custody;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Secrets;
using IntoChat.Host.Custody.Ephemeral;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.Kernel.Platform;

public static class BrainStoreCustody
{
    public static void Validate(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var options = services.GetRequiredService<IOptions<OsBrainStoreOptions>>().Value;
        var custody = services.GetRequiredService<IMasterKeyCustody>();

        if (options.Custody == MasterKeyCustodyKind.EphemeralRam && custody is not EphemeralRamMasterKeyCustody)
        {
            throw new InvalidOperationException("EphemeralRam custody requires an active EphemeralRamMasterKeyCustody instance.");
        }
    }
}
