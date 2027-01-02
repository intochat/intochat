using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Identity.Accounts;
using IntoChat.Sdk.Identity;
using IntoChat.Testing;
using Microsoft.Extensions.Configuration;
using IntoChat.Boot.Contracts;
using IntoChat.Sdk.Cloud.Boot;

namespace IntoChat.Tests.Unit.Authority;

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
    public void Locate_PrefersTheFileSetting_ThenTheHome_AndOnlyARequestedHomeIsWritten()
    {
        var settings = new Dictionary<string, string?>
        {
            [PresenceProof.TokenFileConfigurationKey] = Path.Combine(_home, "explicit"),
        };

        Assert.Equal((Path.Combine(_home, "explicit"), true), PresenceFile.Locate(settings.GetValueOrDefault, _home, homeRequested: false));

        settings.Remove(PresenceProof.TokenFileConfigurationKey);
        var underHome = Path.Combine(_home, "run", "presence");
        Assert.Equal((underHome, true), PresenceFile.Locate(settings.GetValueOrDefault, _home, homeRequested: true));
        Assert.Equal((underHome, false), PresenceFile.Locate(settings.GetValueOrDefault, _home, homeRequested: false));

        Assert.Null(PresenceFile.Locate(settings.GetValueOrDefault, home: null, homeRequested: true).Path);
    }

    private string Write(byte[] bytes)
    {
        var path = PresenceFile.Under(_home);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private PresenceProofValidator ValidatorOverHome() => new(new ConfigurationBuilder().Build(), TestSovereignHome.At(_home));
}
