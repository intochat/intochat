using System.Security.Cryptography;
using DigitalBrain.Cryptography;
using DigitalBrain.Identity.Local.Custody;

namespace DigitalBrain.Identity.Local.Vault;

public sealed class MasterKeyWrapper
{
    public const string CurrentPrefix = "mk4:";
    public const string LegacyPrefix = "mk3:";
    private const string CustodyAccount = "local";
    private const string ContextNameV4 = "DigitalBrain.OwnerKeys.v4";
    private const string ContextNameV3 = "DigitalBrain.OwnerKeys.v3";

    private readonly IMasterKeyCustody _custody;
    private readonly byte[]? _legacyV3Key;

    internal static ReadOnlySpan<byte> OwnerKeysContext => "DigitalBrain.OwnerKeys.v3"u8;

    public MasterKeyWrapper(IMasterKeyCustody custody, ReadOnlySpan<byte> legacyMasterKey = default)
    {
        ArgumentNullException.ThrowIfNull(custody);
        _custody = custody;
        if (!legacyMasterKey.IsEmpty)
        {
            _legacyV3Key = HKDF.DeriveKey(HashAlgorithmName.SHA256, legacyMasterKey.ToArray(), 32, info: OwnerKeysContext.ToArray());
        }
    }

    public MasterKeyWrapper(ReadOnlySpan<byte> masterKey)
    {
        if (masterKey.IsEmpty) { throw new ArgumentException("The master key cannot be empty.", nameof(masterKey)); }
        var raw = masterKey.ToArray();
        _custody = new ConfiguredMasterKeyCustody(raw);
        _legacyV3Key = HKDF.DeriveKey(HashAlgorithmName.SHA256, raw, 32, info: OwnerKeysContext.ToArray());
    }

    public string Wrap(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return CurrentPrefix + Convert.ToBase64String(_custody.Wrap(CustodyAccount, ContextNameV4, key));
    }

    public byte[] Unwrap(string wrapped)
    {
        ArgumentNullException.ThrowIfNull(wrapped);
        if (wrapped.StartsWith(CurrentPrefix, StringComparison.Ordinal)) { return _custody.Unwrap(CustodyAccount, ContextNameV4, DecodeBase64(wrapped[CurrentPrefix.Length..])); }
        if (wrapped.StartsWith(LegacyPrefix, StringComparison.Ordinal)) { return UnwrapLegacyV3(DecodeBase64(wrapped[LegacyPrefix.Length..])); }
        throw new CryptographicException("Owner key is not wrapped by the configured master key (expected mk4: or mk3:).");
    }

    private byte[] UnwrapLegacyV3(byte[] payload)
    {
        try { return _custody.Unwrap(CustodyAccount, ContextNameV3, payload); }
        catch (CryptographicException) when (_legacyV3Key is not null) { return Aead.OpenLegacyTagFirst(_legacyV3Key, context: null, payload); }
    }

    private static byte[] DecodeBase64(string base64)
    {
        try { return Convert.FromBase64String(base64); }
        catch (FormatException error) { throw new CryptographicException("Malformed master-key wrapped owner key.", error); }
    }
}
