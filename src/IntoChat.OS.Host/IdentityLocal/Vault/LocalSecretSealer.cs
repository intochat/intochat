using System.Security.Cryptography;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Identity.Local.Custody;

namespace DigitalBrain.Identity.Local.Vault;

public interface ILegacyBrainKeyReader
{
    Task<byte[]?> TryGetExistingAsync(string brainId, CancellationToken cancellationToken = default);
}

public sealed class LocalSecretSealer(
    IMasterKeyCustody custody,
    MasterKeyWrapper? keyWrapper = null,
    ILegacyBrainKeyReader? legacyBrainKeys = null) : ISecretSealer, IBrainSecretSealer
{
    private const string BrainSecretContext = "brain-secret";
    private const string LegacyV1Marker = "v1:";
    private const string SecretContext = "secret";

    private readonly IMasterKeyCustody _custody = custody ?? throw new ArgumentNullException(nameof(custody));
    private readonly MasterKeyWrapper _keys = keyWrapper ?? new MasterKeyWrapper(custody ?? throw new ArgumentNullException(nameof(custody)));
    private readonly ILegacyBrainKeyReader? _legacyBrainKeys = legacyBrainKeys;

    public SealedSecret Seal(string name, string plaintext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrEmpty(plaintext);
        var key = SecretCipher.NewKey();
        return new SealedSecret { KeyId = _keys.Wrap(key), Cipher = SecretCipher.Seal(key, SecretContext, plaintext) };
    }

    public string Open(SealedSecret secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        return SecretCipher.Open(_keys.Unwrap(secret.KeyId), SecretContext, secret.Cipher);
    }

    public Task<SealedSecret> Seal(string brainId, string name, string plaintext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrEmpty(plaintext);
        var dataKey = SecretCipher.NewKey();
        var wrappedKey = _custody.Wrap(brainId, BrainSecretContext, dataKey);
        return Task.FromResult(new SealedSecret
        {
            KeyId = BrainSeal.KeyPrefixV2 + Convert.ToBase64String(wrappedKey),
            Cipher = SecretCipher.Seal(dataKey, BrainContext(brainId), plaintext),
        });
    }

    public async Task<string> Open(string brainId, SealedSecret secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentNullException.ThrowIfNull(secret);
        if (!BrainSeal.IsBrainSealed(secret)) { throw new ArgumentException("A brain-sealed secret is required.", nameof(secret)); }
        if (secret.KeyId.StartsWith(BrainSeal.KeyPrefixV2, StringComparison.Ordinal))
        {
            var wrappedKey = Convert.FromBase64String(secret.KeyId[BrainSeal.KeyPrefixV2.Length..]);
            return SecretCipher.Open(_custody.Unwrap(brainId, BrainSecretContext, wrappedKey), BrainContext(brainId), secret.Cipher);
        }
        var payload = secret.KeyId[BrainSeal.KeyPrefix.Length..];
        if (payload.StartsWith(LegacyV1Marker, StringComparison.Ordinal))
        {
            return await OpenWithLegacyBrainKeyAsync(brainId, payload[LegacyV1Marker.Length..], secret.Cipher).ConfigureAwait(false);
        }
        try
        {
            var wrappedKey = Convert.FromBase64String(payload);
            return SecretCipher.Open(_custody.Unwrap(brainId, BrainSecretContext, wrappedKey), BrainContext(brainId), secret.Cipher);
        }
        catch (CryptographicException) when (_legacyBrainKeys is not null)
        {
            return await OpenWithLegacyBrainKeyAsync(brainId, payload, secret.Cipher).ConfigureAwait(false);
        }
    }

    private async Task<string> OpenWithLegacyBrainKeyAsync(string brainId, string sealedDataKey, string cipher)
    {
        if (_legacyBrainKeys is null) { throw new CryptographicException("No legacy brain key reader is configured to open this legacy brain-sealed secret."); }
        var brainKey = await _legacyBrainKeys.TryGetExistingAsync(brainId).ConfigureAwait(false)
            ?? throw new CryptographicException($"Legacy brain storage key for '{brainId}' does not exist.");
        var dataKey = Convert.FromBase64String(SecretCipher.Open(brainKey, BrainContext(brainId), sealedDataKey));
        return SecretCipher.Open(dataKey, BrainContext(brainId), cipher);
    }

    private static string BrainContext(string brainId) => $"{BrainSecretContext}/{brainId}";
}
