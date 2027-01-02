using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Sdk.Connectors.Http;
using Xunit;
using Zaneris.Software.Passenger.Internal;

namespace Zaneris.Software.Passenger.Specs;

public sealed class PassengerBinaryFacts : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"passenger-{Guid.NewGuid():N}");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, Architecture, string> Platforms => new()
    {
        { "WINDOWS", Architecture.X64, "Passenger-windows-x64-portable.zip" },
        { "WINDOWS", Architecture.Arm64, "Passenger-windows-arm64-portable.zip" },
        { "OSX", Architecture.X64, "Passenger-macos-x64.zip" },
        { "OSX", Architecture.Arm64, "Passenger-macos-arm64.zip" },
        { "LINUX", Architecture.X64, "Passenger-linux-x64.tar.gz" },
        { "LINUX", Architecture.Arm64, "Passenger-linux-arm64.tar.gz" },
    };

    [Theory]
    [MemberData(nameof(Platforms))]
    public void EveryDesktopPlatform_HasAPinnedRelease(string os, Architecture architecture, string archive)
    {
        var release = PassengerRelease.For(OSPlatform.Create(os), architecture);

        Assert.Equal(archive, release?.Archive);
        Assert.Equal(64, release?.Sha256.Length);
    }

    [Fact]
    public async Task FirstUse_DownloadsOnceForEveryoneWaiting_ThenReusesTheInstall()
    {
        var (archive, release) = Release();
        var downloads = new Downloads(archive);
        var binary = new PassengerBinary(downloads, _root, release);

        var paths = await Task.WhenAll(binary.EnsureInstalledAsync(Ct), binary.EnsureInstalledAsync(Ct));
        var again = await new PassengerBinary(downloads, _root, release).EnsureInstalledAsync(Ct);

        Assert.Equal(1, downloads.Count);
        Assert.Equal(paths[0], paths[1]);
        Assert.Equal(paths[0], again);
        Assert.Equal("run me", await File.ReadAllTextAsync(again, Ct));
        Assert.True(OperatingSystem.IsWindows() || File.GetUnixFileMode(again).HasFlag(UnixFileMode.UserExecute));
    }

    [Fact]
    public async Task ArchiveWithAnotherHash_IsNeverInstalled()
    {
        var (archive, release) = Release();
        var binary = new PassengerBinary(new Downloads(archive), _root, release with { Sha256 = new string('0', 64) });

        await Assert.ThrowsAsync<InvalidDataException>(() => binary.EnsureInstalledAsync(Ct));

        Assert.Null(binary.FindInstalled());
        Assert.Empty(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task FailedDownload_IsTriedAgainNextTime()
    {
        var (archive, release) = Release();
        var downloads = new Downloads(archive) { FailFirst = true };
        var binary = new PassengerBinary(downloads, _root, release);

        await Assert.ThrowsAsync<HttpRequestException>(() => binary.EnsureInstalledAsync(Ct));

        Assert.True(File.Exists(await binary.EnsureInstalledAsync(Ct)));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) { Directory.Delete(_root, recursive: true); }
    }

    private static (byte[] Archive, PassengerRelease Release) Release()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var entry = zip.CreateEntry("Passenger/Passenger.app/Contents/MacOS/Passenger").Open();
            entry.Write(Encoding.UTF8.GetBytes("run me"));
        }

        var archive = buffer.ToArray();
        return (archive, new PassengerRelease("Passenger-test.zip", Convert.ToHexStringLower(SHA256.HashData(archive)), "Passenger.app/Contents/MacOS/Passenger"));
    }

    private sealed class Downloads(byte[] archive) : HttpMessageHandler, IEgress
    {
        private int _count;

        public int Count => _count;

        public bool FailFirst { get; init; }

        public HttpClient Client(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var failing = Interlocked.Increment(ref _count) == 1 && FailFirst;
            return Task.FromResult(failing
                ? new HttpResponseMessage(HttpStatusCode.BadGateway)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(archive) });
        }
    }
}
