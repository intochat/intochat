using IntoChat.Sdk.Secrets;

namespace OnePassword.Software.Connect.Contracts;

public sealed class OnePasswordOptions
{
    public string ConnectServerUrl { get; set; } = "http://localhost:8080/";
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IOnePasswordSource : IExternalSecretSource
{
    new const string TypeName = "secrets.source.1password";
}
