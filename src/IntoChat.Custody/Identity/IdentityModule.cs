using IntoChat.Modules.Options;

namespace IntoChat.Modules.Identity;

[Module(Id)]
public sealed class IdentityModule : IModule
{
    public const string Id = "identity";

    public static ModuleDescriptor Descriptor { get; } = new(new ModuleId(Id), typeof(IdentityModule))
    {
        ContractsAssembly = typeof(IntoChat.Capabilities.Identity.IIdentityClient).Assembly,
        Needs = [Need.State("directory"), Need.State("vault")],
        SubModuleIds = ["authority", "local-directory", "local-vault"],
    };
}
