using IntoChat.Modules;

namespace IntoChat.Modules.Identity;

[Module(Id)]
public sealed partial class IdentityModule : IModule
{
    public const string Id = "identity";

    private static ModuleDescriptor ConfigureDescriptor(ModuleDescriptor descriptor)
        => descriptor with
        {
            ContractsAssembly = typeof(Contracts.Accounts.IIdentityClient).Assembly,
            Needs = [Need.State("directory"), Need.State("vault")],
            SubModuleIds = ["authority", "local-directory", "local-vault"],
        };
}
