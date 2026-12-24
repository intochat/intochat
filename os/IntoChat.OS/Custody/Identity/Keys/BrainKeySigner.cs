using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Host.Custody;
using IntoChat.Invocation;
using IntoChat.State;

namespace IntoChat.Modules.Identity.Keys;

internal sealed record SealedBrainKeyRecord(
    byte[] WrappedSigningPkcs8,
    byte[] WrappedExchangePkcs8,
    byte[] SigningPublicSpki,
    byte[] ExchangePublicSpki);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(SealedBrainKeyRecord))]
internal sealed partial class BrainKeyRecordJson : JsonSerializerContext;

public sealed class BrainKeySigner(
    IBrainStateStore stateStore,
    IMasterKeyCustody custody) : IBrainKeySigner
{
    private const string StoreName = "custody";
    private const string OwnerKey = "identity";
    private const string StateName = "brain-keys";
    private const string SigningCtx = "brain-keys/signing";
    private const string ExchangeCtx = "brain-keys/exchange";

    private readonly IBrainStateStore _stateStore = stateStore ?? throw new ArgumentNullException(nameof(stateStore));
    private readonly IMasterKeyCustody _custody = custody ?? throw new ArgumentNullException(nameof(custody));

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

    private async ValueTask<SealedBrainKeyRecord> EnsureAsync(BrainId brainId, CancellationToken ct)
    {
        if (await TryReadAsync(brainId, ct).ConfigureAwait(false) is { } existing)
        {
            return existing;
        }

        using var generated = BrainKeyPair.Generate();
        var signingPkcs8 = generated.SigningKey.ExportPkcs8PrivateKey();
        var exchangePkcs8 = generated.ExchangeKey.ExportPkcs8PrivateKey();
        try
        {
            var candidate = new SealedBrainKeyRecord(
                _custody.Wrap(brainId.Value, SigningCtx, signingPkcs8),
                _custody.Wrap(brainId.Value, ExchangeCtx, exchangePkcs8),
                generated.SigningKey.ExportSubjectPublicKeyInfo(),
                generated.ExchangeKey.ExportSubjectPublicKeyInfo());
            var payload = JsonSerializer.SerializeToUtf8Bytes(candidate, BrainKeyRecordJson.Default.SealedBrainKeyRecord);
            try
            {
                await _stateStore.WriteRecordAsync(
                    brainId,
                    StoreName,
                    OwnerKey,
                    StateName,
                    payload,
                    nameof(SealedBrainKeyRecord),
                    new BrainRecordStamp(false, 0, null),
                    ct).ConfigureAwait(false);
                return candidate;
            }
            catch (Exception ex) when (ex.GetType().Name is "InconsistentStateException" or "InvalidOperationException")
            {
                return await TryReadAsync(brainId, ct).ConfigureAwait(false)
                    ?? throw new CryptographicException($"Brain '{brainId.Value}' key record disappeared after write conflict.");
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(signingPkcs8);
            CryptographicOperations.ZeroMemory(exchangePkcs8);
        }
    }

    private async ValueTask<SealedBrainKeyRecord?> TryReadAsync(BrainId brainId, CancellationToken ct)
    {
        var record = await _stateStore.ReadRecordAsync(brainId, StoreName, OwnerKey, StateName, ct).ConfigureAwait(false);
        return record is null
            ? null
            : JsonSerializer.Deserialize(record.Bytes, BrainKeyRecordJson.Default.SealedBrainKeyRecord);
    }
}
