using System.Security.Cryptography;
using System.Text;
using IntoChat.Capabilities.Secrets;
using IntoChat.Host.Custody;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Secrets;

namespace IntoChat.Host.Vault;

public sealed class SecretEnvelope(IMasterKeyCustody custody) : ISecretSealer
{
    private const string LocalAccount = "local";
    private const string OwnerKeysContext = "DigitalBrain.OwnerKeys.v4";
    private const string BrainSecretContext = "brain-secret";
    private const string SecretContext = "secret";
    private const string LocalKeyPrefix = "mk4:";

    private readonly IMasterKeyCustody _custody = custody ?? throw new ArgumentNullException(nameof(custody));

    public SealedSecret Seal(string name, string plaintext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrEmpty(plaintext);
        return SealBytes(LocalAccount, OwnerKeysContext, SecretContext, Encoding.UTF8.GetBytes(plaintext), LocalKeyPrefix);
    }

    public string Open(SealedSecret secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        return Encoding.UTF8.GetString(OpenBytes(LocalAccount, OwnerKeysContext, SecretContext, secret, LocalKeyPrefix));
    }

    public Task<SealedSecret> Seal(string brainId, string name, string plaintext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrEmpty(plaintext);
        return Task.FromResult(SealBytes(brainId, BrainSecretContext, $"{BrainSecretContext}/{brainId}", Encoding.UTF8.GetBytes(plaintext), BrainSeal.KeyPrefixV2));
    }

    public Task<string> Open(string brainId, SealedSecret secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentNullException.ThrowIfNull(secret);
        if (!BrainSeal.IsBrainSealed(secret)) { throw new ArgumentException("A brain-sealed secret is required.", nameof(secret)); }
        var bytes = OpenBytes(brainId, BrainSecretContext, $"{BrainSecretContext}/{brainId}", secret, BrainSeal.KeyPrefixV2);
        return Task.FromResult(Encoding.UTF8.GetString(bytes));
    }

    public SealedSecret SealContext(string account, string context, ReadOnlySpan<byte> plaintext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        ArgumentException.ThrowIfNullOrWhiteSpace(context);
        return SealBytes(account, BrainSecretContext, $"{BrainSecretContext}/{account}/{context}", plaintext, BrainSeal.KeyPrefixV2);
    }

    public byte[] OpenContext(string account, string context, SealedSecret secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        ArgumentException.ThrowIfNullOrWhiteSpace(context);
        ArgumentNullException.ThrowIfNull(secret);
        return OpenBytes(account, BrainSecretContext, $"{BrainSecretContext}/{account}/{context}", secret, BrainSeal.KeyPrefixV2);
    }

    private SealedSecret SealBytes(string account, string wrapContext, string aad, ReadOnlySpan<byte> plaintext, string prefix)
    {
        var dek = Aead.NewKey();
        try
        {
            var wrapped = _custody.Wrap(account, wrapContext, dek);
            var cipher = Aead.Seal(dek, aad, plaintext);
            return new SealedSecret { KeyId = prefix + Convert.ToBase64String(wrapped), Cipher = Convert.ToBase64String(cipher) };
        }
        finally { CryptographicOperations.ZeroMemory(dek); }
    }

    private byte[] OpenBytes(string account, string wrapContext, string aad, SealedSecret secret, string prefix)
    {
        if (!secret.KeyId.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new CryptographicException($"Secret key is not wrapped with expected prefix '{prefix}'.");
        }
        var dek = _custody.Unwrap(account, wrapContext, Convert.FromBase64String(secret.KeyId[prefix.Length..]));
        try { return Aead.Open(dek, aad, Convert.FromBase64String(secret.Cipher)); }
        finally { CryptographicOperations.ZeroMemory(dek); }
    }
}
