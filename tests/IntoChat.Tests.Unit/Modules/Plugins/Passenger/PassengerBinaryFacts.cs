using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Modules.Passenger;

namespace IntoChat.Tests.Unit.Modules.Plugins.Passenger;

public sealed class PassengerBinaryFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void AssetCatalogPinsAllSixDesktopReleaseTargetsWithSha256()
    {
        var winX64 = PassengerBinary.AssetForCurrentPlatform(OSPlatform.Windows, Architecture.X64);
        var winArm64 = PassengerBinary.AssetForCurrentPlatform(OSPlatform.Windows, Architecture.Arm64);
        var osxArm64 = PassengerBinary.AssetForCurrentPlatform(OSPlatform.OSX, Architecture.Arm64);
        var osxX64 = PassengerBinary.AssetForCurrentPlatform(OSPlatform.OSX, Architecture.X64);
        var linuxX64 = PassengerBinary.AssetForCurrentPlatform(OSPlatform.Linux, Architecture.X64);
        var linuxArm64 = PassengerBinary.AssetForCurrentPlatform(OSPlatform.Linux, Architecture.Arm64);

        Assert.NotNull(winX64);
        Assert.NotNull(winArm64);
        Assert.NotNull(osxArm64);
        Assert.NotNull(osxX64);
        Assert.NotNull(linuxX64);
        Assert.NotNull(linuxArm64);

        foreach (var asset in new[] { winX64!, winArm64!, osxArm64!, osxX64!, linuxX64!, linuxArm64! })
        {
            Assert.Equal(64, asset.Sha256.Length);
            Assert.False(string.IsNullOrWhiteSpace(asset.ArchiveName));
            Assert.False(string.IsNullOrWhiteSpace(asset.RelativeExecutable));
        }
    }

    [Fact]
    public async Task VerifySha256MatchesExactDigestAndRejectsTamperedArchive()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"passenger-sha-test-{Guid.NewGuid():N}.bin");
        try
        {
            var payload = Encoding.UTF8.GetBytes("passenger-v0.5.8-verified-archive");
            await File.WriteAllBytesAsync(tempFile, payload, Ct);
            var expectedHex = Convert.ToHexStringLower(SHA256.HashData(payload));
            var wrongHex = new string('0', 64);

            Assert.True(await PassengerBinary.VerifySha256Async(tempFile, expectedHex, Ct));
            Assert.False(await PassengerBinary.VerifySha256Async(tempFile, wrongHex, Ct));
        }
        finally
        {
            if (File.Exists(tempFile)) { File.Delete(tempFile); }
        }
    }
}
