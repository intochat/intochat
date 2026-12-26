using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;

namespace IntoChat.LocalDisk;

[NeuronAlias("local-disk"), DefaultNeuronType("local-disk"), DefaultNeuronKey("main")]
public interface ILocalDisk
{
    Task<string[]> Roots();

    Task AllowRoot(string path);

    Task RevokeRoot(string path);
}
