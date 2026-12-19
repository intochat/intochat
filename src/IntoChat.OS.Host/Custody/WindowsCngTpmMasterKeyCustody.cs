using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Cryptography;
using DigitalBrain.Identity.Local.Custody;

namespace IntoChat.OS.Host.Custody;

[SupportedOSPlatform("windows")]
public sealed class WindowsCngTpmMasterKeyCustody(string prefix = WindowsCngTpmMasterKeyCustody.DefaultPrefix) : IHostMasterKeyCustody
{
    public const string DefaultPrefix = "intochat-os-";

    public static readonly CngProvider Provider = new("Microsoft Platform Crypto Provider");
    private const int WrappedKeyBytes = 256;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;
    private const int Header = WrappedKeyBytes + NonceBytes + TagBytes;

    public MasterKeyCustodyKind Kind => MasterKeyCustodyKind.Tpm;

    public static bool IsAvailable()
    {
        try
        {
            using var probe = CngKey.Create(CngAlgorithm.ECDsaP256, $"intochat-os-probe-{Guid.NewGuid():N}", new CngKeyCreationParameters { Provider = Provider });
            probe.Delete();
            return true;
        }
        catch (CryptographicException) { return false; }
        catch (PlatformNotSupportedException) { return false; }
    }

    public byte[] Wrap(string accountId, string context, byte[] secret)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(secret);
        using var key = OpenOrCreate(accountId, prefix);
        using var tpm = new RSACng(key);
        using var wrapper = RSA.Create(tpm.ExportParameters(includePrivateParameters: false));
        var dataKey = RandomNumberGenerator.GetBytes(32);
        try
        {
            var output = new byte[Header + secret.Length];
            wrapper.Encrypt(dataKey, RSAEncryptionPadding.OaepSHA256).CopyTo(output, 0);
            var nonce = output.AsSpan(WrappedKeyBytes, NonceBytes);
            RandomNumberGenerator.Fill(nonce);
            Aead.Encrypt(dataKey, nonce, secret, output.AsSpan(Header), output.AsSpan(WrappedKeyBytes + NonceBytes, TagBytes), Encoding.UTF8.GetBytes(context));
            return output;
        }
        finally { CryptographicOperations.ZeroMemory(dataKey); }
    }

    public byte[] Unwrap(string accountId, string context, byte[] wrapped)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(wrapped);
        if (wrapped.Length < Header) { throw new CryptographicException("The wrapped secret is truncated."); }
        using var key = Open(accountId, prefix) ?? throw new CryptographicException($"This machine's TPM holds no master key for '{accountId}'.");
        using var tpm = new RSACng(key);
        var dataKey = tpm.Decrypt(wrapped.AsSpan(0, WrappedKeyBytes).ToArray(), RSAEncryptionPadding.OaepSHA256);
        try
        {
            var secret = new byte[wrapped.Length - Header];
            Aead.Decrypt(dataKey, wrapped.AsSpan(WrappedKeyBytes, NonceBytes), wrapped.AsSpan(Header), wrapped.AsSpan(WrappedKeyBytes + NonceBytes, TagBytes),
                secret, Encoding.UTF8.GetBytes(context));
            return secret;
        }
        finally { CryptographicOperations.ZeroMemory(dataKey); }
    }

    internal static CngKey OpenOrCreate(string accountId, string prefix = DefaultPrefix)
    {
        if (Open(accountId, prefix) is { } existing) { return existing; }
        var parameters = new CngKeyCreationParameters
        {
            Provider = Provider,
            ExportPolicy = CngExportPolicies.None,
            KeyUsage = CngKeyUsages.Decryption,
        };
        parameters.Parameters.Add(new CngProperty("Length", BitConverter.GetBytes(2048), CngPropertyOptions.None));
        try { return CngKey.Create(CngAlgorithm.Rsa, NameOf(accountId, prefix), parameters); }
        catch (CryptographicException) when (Open(accountId, prefix) is { } raced) { return raced; }
    }

    internal static void Delete(string accountId, string prefix = DefaultPrefix) => Open(accountId, prefix)?.Delete();

    private static CngKey? Open(string accountId, string prefix) =>
        CngKey.Exists(NameOf(accountId, prefix), Provider) ? CngKey.Open(NameOf(accountId, prefix), Provider) : null;

    private static string NameOf(string accountId, string prefix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        return $"{prefix}{accountId}";
    }
}
