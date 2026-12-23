using IntoChat.Contracts;

namespace IntoChat.Host;

[NeuronAlias("host.access"), DefaultNeuronType("host.access")]
public interface IHostAccess
{
    Task<string[]> Roots();

    Task AllowRoot(string path);

    Task RevokeRoot(string path);

    Task GrantSessionLease(string conversationId, string path, bool singleUseReadOnly);

    Task RevokeSessionLeases(string conversationId);

    Task<string[]> EffectiveRoots(string? conversationId, bool writeAccess = false);

    Task<string> AuthorizePath(string? conversationId, string path, bool writeAccess);
}
