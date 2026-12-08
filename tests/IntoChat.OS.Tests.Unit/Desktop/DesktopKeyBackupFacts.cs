using System.Security.Cryptography;
using System.Text.Json;

namespace IntoChat.OS.Desktop.Tests.Unit;

public sealed class DesktopKeyBackupFacts
{
    private static readonly string Key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    private const int FastIterations = 1_000;

    [Fact]
    public void ExportAndImport_RoundTripsWithoutLeakingPlaintextAndMeetsWorkFactor()
    {
        var backup = DesktopKeyBackup.Export(Key, "correct horse battery staple", FastIterations);
        Assert.Equal(Key, DesktopKeyBackup.Import(backup, "correct horse battery staple"));
        Assert.DoesNotContain(Key, backup, StringComparison.Ordinal);
        Assert.DoesNotContain(Key.TrimEnd('='), backup, StringComparison.Ordinal);
        Assert.NotEqual(backup, DesktopKeyBackup.Export(Key, "correct horse battery staple", FastIterations));

        var document = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(DesktopKeyBackup.Export(Key, "correct horse battery staple"))!;
        Assert.Equal("pbkdf2-sha256", document["kdf"].GetString());
        Assert.True(document["iterations"].GetInt32() >= 600_000);
    }

    [Fact]
    public void TamperedBackupsWeakPassphrasesAndExistingFilesAreRefused()
    {
        var backup = DesktopKeyBackup.Export(Key, "correct horse battery staple", FastIterations);
        Assert.Throws<CryptographicException>(() => DesktopKeyBackup.Import(backup, "wrong horse battery staple"));

        var document = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(backup)!;
        foreach (var field in new[] { "ciphertext", "salt", "nonce", "tag" })
        {
            var bytes = Convert.FromBase64String(document[field].GetString()!);
            bytes[0] ^= 0x01;
            var tampered = document.ToDictionary(pair => pair.Key, pair => pair.Key == field ? (object)Convert.ToBase64String(bytes) : pair.Value);
            Assert.Throws<CryptographicException>(() => DesktopKeyBackup.Import(JsonSerializer.Serialize(tampered), "correct horse battery staple"));
        }

        var tamperedIter = document.ToDictionary(pair => pair.Key, pair => pair.Key == "iterations" ? (object)(FastIterations + 1) : pair.Value);
        Assert.Throws<CryptographicException>(() => DesktopKeyBackup.Import(JsonSerializer.Serialize(tamperedIter), "correct horse battery staple"));

        foreach (var passphrase in new[] { "", "short", "eleven char" })
        {
            Assert.Throws<ArgumentException>(() => DesktopKeyBackup.Export(Key, passphrase, FastIterations));
        }

        foreach (var invalid in new[] { "not json", "{}", "{\"format\":\"something-else\",\"version\":1}", "{\"format\":\"intochat-os-master-key\",\"version\":2}" })
        {
            Assert.Throws<CryptographicException>(() => DesktopKeyBackup.Import(invalid, "correct horse battery staple"));
        }

        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var target = Path.Combine(directory.FullName, "master-key.dpapi");
            File.WriteAllText(target, "existing");
            Assert.Throws<InvalidOperationException>(() => DesktopKeyBackup.RequireNoKey(target));
            File.Delete(target);
            DesktopKeyBackup.RequireNoKey(target);
        }
        finally { directory.Delete(true); }
    }
}
