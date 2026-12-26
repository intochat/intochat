using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;

namespace IntoChat.Identity;

[SoftwarePackage("intochat", Id, "1.0.0")]
public sealed class IdentityModule : ISoftware
{
    public const string Id = "identity";

    public static SoftwareDescriptor Descriptor { get; } = new(new SoftwareId("intochat", Id), "1.0.0")
    {
        SoftwareType = typeof(IdentityModule),
        ContractsAssembly = typeof(IntoChat.Sdk.Identity.IIdentityClient).Assembly,
    };
}
