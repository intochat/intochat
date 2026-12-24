using IntoChat.Contracts;

namespace IntoChat.Modules.LocalDisk;

[NeuronAlias("local-disk"), DefaultNeuronType("local-disk"), DefaultNeuronKey("main")]
public interface ILocalDisk
{
    Task<string[]> Roots();

    Task AllowRoot(string path);

    Task RevokeRoot(string path);
}
