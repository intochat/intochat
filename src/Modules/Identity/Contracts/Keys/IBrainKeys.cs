using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;

namespace IntoChat.OS.Modules.Identity.Contracts.Keys;

[Internal, NeuronAlias(IBrainKeys.Type), DefaultNeuronType(IBrainKeys.Type)]
[DigitalBrain.Brains.RequiresCapability(DigitalBrain.Brains.BrainCapability.DurableSecrets)]
public interface IBrainKeys
{
    const string Type = "identity.brain-keys";
    const string KeyPart = "keys";
    const string RosterType = "friends.links";

    static NeuronId Id(BrainId brain) => new(brain, Type, KeyPart);

    Task<BrainPublicKeys?> PublicKeys(CancellationToken ct = default);
    Task<BrainPublicKeys> Ensure(CancellationToken ct = default);
    Task<BrainPublicKeys> Adopt(byte[] signingKeyPkcs8, byte[] exchangeKeyPkcs8, CancellationToken ct = default);
}

[Internal, DefaultNeuronType(IBrainKeys.Type)]
public interface IBrainKeysCrypto
{
    Task<BrainPublicKeys> EnsurePublicKeys(CancellationToken ct = default);
    Task<byte[]> SignData(byte[] data, CancellationToken ct = default);
    Task<byte[]> DeriveSharedSecret(byte[] peerEphemeralPublicKeySpki, CancellationToken ct = default);
}
