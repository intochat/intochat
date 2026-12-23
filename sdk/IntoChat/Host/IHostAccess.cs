using IntoChat.Contracts;

namespace IntoChat.Host;

[NeuronAlias("host.access"), DefaultNeuronType("host.access")]
public interface IHostAccess
{
    Task<string[]> Roots();

    Task AllowRoot(string path);

    Task RevokeRoot(string path);
}
