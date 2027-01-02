using System.IO.Compression;
using System.Net;
using System.Text;
using ArtCraft.Software.Suite.Contracts;
using ArtCraft.Software.Suite.Internal;
using IntoChat.Testing;
using Xunit;

namespace ArtCraft.Software.Suite.Specs;

public sealed class ArtCraftBundleProvisionerFacts : IDisposable
{
    private readonly string _tempRoot;

    public ArtCraftBundleProvisionerFacts()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"artcraft-prov-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); }
            catch (IOException) { }
        }
    }

    [Fact]
    public async Task ExtractArchiveSafely_RejectsPathTraversalEntries()
    {
        var ct = TestContext.Current.CancellationToken;
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry("../escape.txt");
            await using var writer = new StreamWriter(await entry.OpenAsync(ct), Encoding.UTF8);
            await writer.WriteAsync("bad".AsMemory(), ct);
        }

        ms.Position = 0;
        var dest = Path.Combine(_tempRoot, "dest");
        await Assert.ThrowsAsync<InvalidDataException>(
            () => ArtCraftBundleProvisioner.ExtractArchiveSafelyAsync(ms, dest, ct));
    }

    [Fact]
    public async Task ExtractArchiveSafely_FlattensSingleNestedRootDirectory()
    {
        var ct = TestContext.Current.CancellationToken;
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var idx = zip.CreateEntry("gridcraft-web-0.20.0/index.html");
            await using (var w = new StreamWriter(await idx.OpenAsync(ct), Encoding.UTF8))
            {
                await w.WriteAsync("<!doctype html><html><head></head><body>ok</body></html>".AsMemory(), ct);
            }

            var wasm = zip.CreateEntry("gridcraft-web-0.20.0/app/gridcraft.wasm");
            await using var ww = await wasm.OpenAsync(ct);
            await ww.WriteAsync(new byte[] { 0x00, 0x61, 0x73, 0x6D }.AsMemory(), ct);
        }

        ms.Position = 0;
        var dest = Path.Combine(_tempRoot, "flat");
        await ArtCraftBundleProvisioner.ExtractArchiveSafelyAsync(ms, dest, ct);

        Assert.True(File.Exists(Path.Combine(dest, "index.html")));
        Assert.True(File.Exists(Path.Combine(dest, "app", "gridcraft.wasm")));
    }

    [Fact]
    public async Task EnsureInstalledAsync_PullsLatestReleaseFromGitHubAndCachesByVersion()
    {
        var ct = TestContext.Current.CancellationToken;
        var zipBytes = BuildValidWebZip("photocraft", "<!doctype html><html><head></head><body>PhotoCraft</body></html>");
        var factory = new FakeHttpClientFactory(req =>
        {
            var uri = req.RequestUri!.ToString();
            if (uri == "https://api.github.com/repos/storytold/photocraft/releases/latest")
            {
                const string json = """
                {
                  "tag_name": "v0.25.0",
                  "assets": [
                    {
                      "name": "photocraft-web-0.25.0.zip",
                      "browser_download_url": "https://github.com/storytold/photocraft/releases/download/v0.25.0/photocraft-web-0.25.0.zip"
                    }
                  ]
                }
                """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                };
            }

            if (uri == "https://github.com/storytold/photocraft/releases/download/v0.25.0/photocraft-web-0.25.0.zip")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(zipBytes),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        Assert.SkipWhen(
            ArtCraftCatalog.ResolveStudioWebDir("photocraft", _tempRoot) is not null,
            "This machine has its own PhotoCraft web bundle, which comes before the one in the home.");
        var provisioner = new ArtCraftBundleProvisioner(factory, TestSovereignHome.At(_tempRoot));
        Assert.True(provisioner.CanHandle("photocraft"));
        Assert.False(provisioner.CanHandle("solidcraft"));
        Assert.False(provisioner.CanHandle("sculta"));
        Assert.False(provisioner.CanHandle("artcraft"));
        Assert.False(provisioner.GetStatus("photocraft").IsInstalled);

        var result = await provisioner.EnsureInstalledAsync("photocraft", ct);

        Assert.True(result.IsInstalled);
        Assert.Equal("0.25.0", result.InstalledVersion);
        Assert.True(File.Exists(Path.Combine(_tempRoot, "software", "artcraft", "photocraft", "0.25.0", "web", "index.html")));
        Assert.True(provisioner.GetStatus("photocraft").IsInstalled);
        Assert.Equal("0.25.0", provisioner.GetStatus("photocraft").InstalledVersion);
    }

    [Fact]
    public void IsGitLfsPointer_DetectsLfsPointersOnly()
    {
        var pointer = "version https://git-lfs.github.com/spec/v1\noid sha256:90df5f704d6e1faeedad3074e338f38fc0963b509bece0b74731e030d1850a2f\nsize 10949196\n"u8;
        Assert.True(ArtCraftWebEndpoints.IsGitLfsPointer(pointer));
        Assert.False(ArtCraftWebEndpoints.IsGitLfsPointer([0x50, 0x4B, 0x03, 0x04]));
        Assert.False(ArtCraftWebEndpoints.IsGitLfsPointer([0x89, 0x50, 0x4E, 0x47]));

        var repoDir = Path.Combine(_tempRoot, "repo");
        var nestedFile = Path.Combine(repoDir, "design", "IntoChat.figcraft");
        Directory.CreateDirectory(Path.Combine(repoDir, ".git"));
        Directory.CreateDirectory(Path.GetDirectoryName(nestedFile)!);
        Assert.Equal(Path.GetFullPath(repoDir), ArtCraftWebEndpoints.FindGitRepositoryRoot(nestedFile));
        Assert.Null(ArtCraftWebEndpoints.FindGitRepositoryRoot(Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}", "a.figcraft")));
    }

    private static byte[] BuildValidWebZip(string studioId, string html)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry($"{studioId}/index.html");
            using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
            writer.Write(html);
        }

        return ms.ToArray();
    }

    private sealed class FakeHttpClientFactory(Func<HttpRequestMessage, HttpResponseMessage> responder) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
            => new(new StubHandler(responder), disposeHandler: true);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
