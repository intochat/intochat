using DigitalBrain;
using IntoChat.Access;
using IntoChat.Contracts;
using IntoChat.Invocation;

namespace IntoChat.Modules.Crypto.Contracts;

[Internal, Secret, NeuronAlias(IBrainKeys.Type), DefaultNeuronType(IBrainKeys.Type)]
[IntoChat.Brains.RequiresCapability(IntoChat.Brains.BrainCapability.DurableSecrets)]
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

[Internal, Secret, DefaultNeuronType(IBrainKeys.Type)]
public interface IBrainKeysCrypto
{
    Task<BrainPublicKeys> EnsurePublicKeys(CancellationToken ct = default);
    Task<byte[]> SignData(byte[] data, CancellationToken ct = default);
    Task<byte[]> DeriveSharedSecret(byte[] peerEphemeralPublicKeySpki, CancellationToken ct = default);
}
