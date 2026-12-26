using IntoChat.Sdk.Identity.Keys;
using IntoChat.Invocation;
using System.Security.Cryptography;

namespace IntoChat.Sdk.Identity.Relay;

public sealed class BrainKeyPair : IDisposable
{
    private bool _disposed;

    public BrainKeyPair(ECDsa signingKey, ECDiffieHellman exchangeKey)
    {
        ArgumentNullException.ThrowIfNull(signingKey);
        ArgumentNullException.ThrowIfNull(exchangeKey);
        SigningKey = signingKey;
        ExchangeKey = exchangeKey;
    }

    public ECDsa SigningKey { get; }

    public ECDiffieHellman ExchangeKey { get; }

    public static BrainKeyPair Generate()
        => new(ECDsa.Create(ECCurve.NamedCurves.nistP256), ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256));

    public BrainPublicKeys ExportPublicKeys()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new(SigningKey.ExportSubjectPublicKeyInfo(), ExchangeKey.ExportSubjectPublicKeyInfo());
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        SigningKey.Dispose();
        ExchangeKey.Dispose();
    }
}

public sealed class BrainKeyPairSigner(BrainKeyPair keys) : IBrainKeySigner
{
    private readonly BrainKeyPair _keys = keys ?? throw new ArgumentNullException(nameof(keys));

    public ValueTask<BrainPublicKeys> GetPublicKeysAsync(BrainId brainId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_keys.ExportPublicKeys());
    }

    public ValueTask<byte[]> SignDataAsync(BrainId brainId, ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_keys.SigningKey.SignData(data.Span, HashAlgorithmName.SHA256));
    }

    public ValueTask<byte[]> DeriveSharedSecretAsync(BrainId brainId, ReadOnlyMemory<byte> peerEphemeralPublicKeySpki, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        using var peerPublic = ECDiffieHellman.Create();
        peerPublic.ImportSubjectPublicKeyInfo(peerEphemeralPublicKeySpki.Span, out _);
        return ValueTask.FromResult(_keys.ExchangeKey.DeriveRawSecretAgreement(peerPublic.PublicKey));
    }
}
