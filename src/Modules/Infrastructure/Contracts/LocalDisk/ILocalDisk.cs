using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.LocalDisk;

[NeuronAlias("local-disk"), DefaultNeuronType("local-disk"), DefaultNeuronKey("main")]
public interface ILocalDisk
{
    Task<string[]> Roots();

    Task AllowRoot(string path);

    Task RevokeRoot(string path);
}
