using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Identity.Model;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;

namespace DigitalBrain.Identity.Local.Directory;

[NeuronAlias(Type), DefaultNeuronType(Type)]
public interface ISessionStore
{
    public const string Type = "identity.sessions";
    public const string Key = "system/main";
    public static NeuronId Id(string brainId = "system") => new(new BrainId(brainId), Type, "main");
    Task<Session> Start(string tokenHash, string brainId, string principalId, DateTimeOffset expiresAt);
    Task End(string tokenHash);
    Task<Session?> Find(string tokenHash);
}
