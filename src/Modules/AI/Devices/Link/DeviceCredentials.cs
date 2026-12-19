using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Identity.Local.Custody;

namespace IntoChat.OS.Modules.Devices.Link;

internal sealed record LinkSecrets(
    Uri Server,
    string CredentialId,
    string AccessToken,
    DateTimeOffset AccessExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshExpiresAt,
    byte[] PrivateKeyPkcs8);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(LinkSecrets))]
[JsonSerializable(typeof(DeviceLinkRecord))]
internal sealed partial class DeviceLinkJson : JsonSerializerContext;

internal sealed class DeviceCredentials(IMachineKeyProtector protector, string file)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile bool _revoked;

    public string FilePath => file;
    public bool IsRevoked => _revoked;

    public Uri? TryReadServerUri()
    {
        if (_revoked || !File.Exists(file)) { return null; }

        _gate.Wait();
        try
        {
            if (_revoked || !File.Exists(file)) { return null; }
            var stored = File.ReadAllBytes(file);
            if (stored.Length == 0) { return null; }
            return UnprotectServerUri(stored);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or CryptographicException)
        {
            return null;
        }
        finally { _gate.Release(); }
    }

    private Uri? UnprotectServerUri(byte[] stored)
    {
        var plain = protector.Unprotect(stored);
        try
        {
            return JsonSerializer.Deserialize(plain, DeviceLinkJson.Default.LinkSecrets)?.Server;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    public async Task<LinkSecrets?> Read(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(file)) { return null; }
            var stored = await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false);
            if (stored.Length == 0) { return null; }
            var plain = protector.Unprotect(stored);
            return JsonSerializer.Deserialize(plain, DeviceLinkJson.Default.LinkSecrets);
        }
        finally { _gate.Release(); }
    }

    public async Task Write(LinkSecrets secrets, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(directory)) { Directory.CreateDirectory(directory); }

            var stored = protector.Protect(JsonSerializer.SerializeToUtf8Bytes(secrets, DeviceLinkJson.Default.LinkSecrets));
            var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            var options = CreateSecretFileOptions();

            await using (var stream = new FileStream(temp, options))
            {
                await stream.WriteAsync(stored, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
            }

            File.Move(temp, file, overwrite: true);
            _revoked = false;
        }
        finally { _gate.Release(); }
    }

    private static FileStreamOptions CreateSecretFileOptions()
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return options;
    }

    public async Task Delete(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _revoked = false;
            if (File.Exists(file)) { File.Delete(file); }
        }
        finally { _gate.Release(); }
    }

    public async Task Revoke(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _revoked = true;
            if (File.Exists(file)) { File.Delete(file); }
        }
        finally { _gate.Release(); }
    }
}
