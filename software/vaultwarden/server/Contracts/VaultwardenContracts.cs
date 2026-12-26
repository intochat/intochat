using IntoChat.Sdk.Secrets;

namespace Vaultwarden.Software.Server.Contracts;

public sealed class VaultwardenOptions
{
    public string ServerUrl { get; set; } = "http://localhost:8081/";
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IVaultwardenSource : IExternalSecretSource
{
    new const string TypeName = "secrets.source.vaultwarden";
}
