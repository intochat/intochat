using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Host.Custody;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Secrets;

namespace IntoChat.Identity.Keys;

internal sealed record SealedBrainKeyRecord(
    byte[] WrappedSigningPkcs8,
    byte[] WrappedExchangePkcs8,
    byte[] SigningPublicSpki,
    byte[] ExchangePublicSpki);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(SealedBrainKeyRecord))]
internal sealed partial class BrainKeyRecordJson : JsonSerializerContext;

public sealed class BrainKeySigner(IMasterKeyCustody custody) : IBrainKeySigner
{
    private const string SigningCtx = "brain-keys/signing";
    private const string ExchangeCtx = "brain-keys/exchange";

    private readonly IMasterKeyCustody _custody = custody ?? throw new ArgumentNullException(nameof(custody));
    private readonly ConcurrentDictionary<string, SealedBrainKeyRecord> _records = new(StringComparer.Ordinal);

    public async ValueTask<BrainPublicKeys> GetPublicKeysAsync(BrainId brainId, CancellationToken ct = default)
    {
        var keys = await EnsureAsync(brainId, ct).ConfigureAwait(false);
        return new BrainPublicKeys(keys.SigningPublicSpki, keys.ExchangePublicSpki);
    }

    public async ValueTask<byte[]> SignDataAsync(BrainId brainId, ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        var keys = await EnsureAsync(brainId, ct).ConfigureAwait(false);
        var pkcs8 = _custody.Unwrap(brainId.Value, SigningCtx, keys.WrappedSigningPkcs8);
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportPkcs8PrivateKey(pkcs8, out _);
            return ecdsa.SignData(data.Span, HashAlgorithmName.SHA256);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pkcs8);
        }
    }

    public async ValueTask<byte[]> DeriveSharedSecretAsync(
        BrainId brainId,
        ReadOnlyMemory<byte> peerEphemeralPublicKeySpki,
        CancellationToken ct = default)
    {
        BrainPublicKeyValidation.ValidateNistP256ExchangeKey(peerEphemeralPublicKeySpki.Span);
        var keys = await EnsureAsync(brainId, ct).ConfigureAwait(false);
        var pkcs8 = _custody.Unwrap(brainId.Value, ExchangeCtx, keys.WrappedExchangePkcs8);
        try
        {
            using var ecdh = ECDiffieHellman.Create();
            ecdh.ImportPkcs8PrivateKey(pkcs8, out _);
            using var peer = ECDiffieHellman.Create();
            peer.ImportSubjectPublicKeyInfo(peerEphemeralPublicKeySpki.Span, out _);
            return ecdh.DeriveRawSecretAgreement(peer.PublicKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pkcs8);
        }
    }

    private ValueTask<SealedBrainKeyRecord> EnsureAsync(BrainId brainId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var record = _records.GetOrAdd(brainId.Value, Generate);
        return ValueTask.FromResult(record);
    }

    private SealedBrainKeyRecord Generate(string brainId)
    {
        using var signing = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var exchange = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var signingPkcs8 = signing.ExportPkcs8PrivateKey();
        var exchangePkcs8 = exchange.ExportPkcs8PrivateKey();
        try
        {
            return new SealedBrainKeyRecord(
                WrappedSigningPkcs8: _custody.Wrap(brainId, SigningCtx, signingPkcs8),
                WrappedExchangePkcs8: _custody.Wrap(brainId, ExchangeCtx, exchangePkcs8),
                SigningPublicSpki: signing.ExportSubjectPublicKeyInfo(),
                ExchangePublicSpki: exchange.ExportSubjectPublicKeyInfo());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(signingPkcs8);
            CryptographicOperations.ZeroMemory(exchangePkcs8);
        }
    }
}
