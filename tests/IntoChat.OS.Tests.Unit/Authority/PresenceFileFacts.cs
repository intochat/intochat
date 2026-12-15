using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Configuration;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Tests.Unit.Authority;

public sealed class PresenceFileFacts : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "intochat-presence-file-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_home)) { Directory.Delete(_home, recursive: true); }
    }

    [Fact]
    public void TextFile_ReadsAsItsTrimmedText_AndTheValidatorHashesItsSecret()
    {
        var raw = RandomNumberGenerator.GetBytes(PresenceProof.SecretByteCount);
        var text = Base64Url.EncodeToString(raw);
        var path = Write(Encoding.UTF8.GetBytes(text + "\r\n"));

        var token = PresenceFile.ReadToken(path);

        Assert.Equal(text, token);
        Assert.Equal(PresenceProof.ComputeTokenHash(raw), PresenceProof.ComputeTokenHash(token!));
        var validator = ValidatorOverHome();
        Assert.Equal(text, validator.Token);
        Assert.True(validator.MatchesHeader(token));
        Assert.True(validator.MatchesHeader(Convert.ToHexString(raw)));
    }

    [Fact]
    public void Raw32ByteFile_ReadsAsBase64Url_AndTheValidatorHashesTheRawBytes()
    {
        byte[] raw;
        do { raw = RandomNumberGenerator.GetBytes(PresenceProof.SecretByteCount); } while (raw.All(b => b is >= 0x21 and <= 0x7E));
        var path = Write(raw);

        var token = PresenceFile.ReadToken(path);

        Assert.Equal(Base64Url.EncodeToString(raw), token);
        Assert.Equal(PresenceProof.ComputeTokenHash(raw), PresenceProof.ComputeTokenHash(token!));
        var validator = ValidatorOverHome();
        Assert.Equal(token, validator.Token);
        Assert.True(validator.MatchesHeader(token));
        Assert.True(validator.MatchesHeader(Convert.ToBase64String(raw)));
    }

    [Fact]
    public void LongBinaryFile_ReadsAsBase64Url_AndTheValidatorHashesTheRawBytes()
    {
        var raw = RandomNumberGenerator.GetBytes(PresenceProof.SecretByteCount * 2);
        raw[0] = 0;
        var token = PresenceFile.ReadToken(Write(raw));

        Assert.Equal(Base64Url.EncodeToString(raw), token);
        var validator = ValidatorOverHome();
        Assert.Equal(token, validator.Token);
        Assert.True(validator.MatchesHeader(Convert.ToBase64String(raw)));
    }

    [Fact]
    public void ShortBinaryFile_IsStretchedThroughSha256_AndTheValidatorAgrees()
    {
        byte[] raw = [0, 1, 2, 3, 4, 5, 6, 7];
        var token = PresenceFile.ReadToken(Write(raw));

        Assert.Equal(Base64Url.EncodeToString(SHA256.HashData(raw)), token);
        var validator = ValidatorOverHome();
        Assert.Equal(token, validator.Token);
        Assert.True(validator.MatchesHeader(token));
    }

    [Fact]
    public void MissingOrEmptyFile_ReadsAsNoToken()
    {
        Assert.Null(PresenceFile.ReadToken(null));
        Assert.Null(PresenceFile.ReadToken(PresenceFile.Under(_home)));
        Assert.Null(PresenceFile.ReadToken(Write([])));
    }

    [Fact]
    public void Locate_PrefersTheFileSetting_ThenTheHome_ThenTheUserProfile()
    {
        var settings = new Dictionary<string, string?>
        {
            [PresenceProof.TokenFileConfigurationKey] = Path.Combine(_home, "explicit"),
            [PresenceFile.HomeKey] = _home,
        };
        var profile = Path.Combine(_home, "profile");

        Assert.Equal((Path.Combine(_home, "explicit"), true), PresenceFile.Locate(settings.GetValueOrDefault, profile));

        settings.Remove(PresenceProof.TokenFileConfigurationKey);
        Assert.Equal((Path.Combine(_home, "run", "presence"), true), PresenceFile.Locate(settings.GetValueOrDefault, profile));

        settings.Remove(PresenceFile.HomeKey);
        Assert.Equal((Path.Combine(profile, ".intochat", "run", "presence"), false), PresenceFile.Locate(settings.GetValueOrDefault, profile));

        Assert.Null(PresenceFile.Locate(settings.GetValueOrDefault, "").Path);
    }

    private string Write(byte[] bytes)
    {
        var path = PresenceFile.Under(_home);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private PresenceProofValidator ValidatorOverHome() => new(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { [PresenceFile.HomeKey] = _home })
        .Build());
}
