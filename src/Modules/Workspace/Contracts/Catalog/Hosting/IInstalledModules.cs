namespace IntoChat.Modules.Apps;

[IntoChat.Contracts.NeuronAlias("apps.installed-modules"), IntoChat.Contracts.DefaultNeuronType("apps.installed-modules")]
public interface IInstalledModules
{
    [IntoChat.Contracts.ReadOnlyCall]
    Task<InstalledModule[]> List();
}

[GenerateSerializer, Alias("apps.installed-module")]
public sealed record InstalledModule(
    [property: Id(0)] string Id,
    [property: Id(1)] string Name,
    [property: Id(2)] string Capabilities);
