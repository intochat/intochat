using IntoChat.Modules;
using IntoChat.Software;

namespace IntoChat.Modules.Identity;

[SoftwarePackage("intochat", Id, "1.0.0")]
public sealed class IdentityModule : ISoftware
{
    public const string Id = "identity";

    public static SoftwareDescriptor Descriptor { get; } = new(new SoftwareId("intochat", Id), "1.0.0")
    {
        SoftwareType = typeof(IdentityModule),
        ContractsAssembly = typeof(IntoChat.Capabilities.Identity.IIdentityClient).Assembly,
        Needs = [Need.State("directory"), Need.State("vault")],
        SubModuleIds = ["authority", "local-directory", "local-vault"],
    };
}
