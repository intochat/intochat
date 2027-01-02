using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Provisioning.Software;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.Tests.Unit.Modules.Provisioning;

public sealed class LocalSoftwareWebBundleHostFacts
{
    [Fact]
    public async Task DownloadsVerifiesSha256ExtractsAndServesSidecarAssets()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "intochat-sw-web-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var zipBytes = CreateBundleZip("<html>ok</html>", "console.log(1);");
            var sha256 = Convert.ToHexString(SHA256.HashData(zipBytes));
            var software = new SoftwareDescriptor(new SoftwareId("artcraft", "gridcraft"), "1.0.0")
            {
                Hosting = new SoftwareHosting(WebBundle: new SoftwareWebBundle("https://releases.example.test/gridcraft.zip", Sha256: sha256)),
            };
            using var client = new HttpClient(new StubHandler(zipBytes));
            var host = new LocalSoftwareWebBundleHost(
                new StubEgress(client),
                Options.Create(new SoftwareWebBundleOptions { CacheRoot = tempRoot }),
                IntoChat.Testing.TestSovereignHome.Temporary(),
                NullLogger<LocalSoftwareWebBundleHost>.Instance);

            var html = await host.ReadIndexHtmlAsync(software, TestContext.Current.CancellationToken);
            Assert.Equal("<html>ok</html>", html);

            var asset = await host.OpenAssetAsync(software, "app.js", "br, gzip", TestContext.Current.CancellationToken);
            Assert.NotNull(asset);
            await using (asset.Content)
            {
                Assert.Equal("br", asset.ContentEncoding);
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot)) { Directory.Delete(tempRoot, recursive: true); }
        }
    }

    [Fact]
    public async Task RejectsBundleWhenSha256DoesNotMatch()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "intochat-sw-web-bad-" + Guid.NewGuid().ToString("N"));
        try
        {
            var zipBytes = CreateBundleZip("<html>bad</html>", "console.log(0);");
            var software = new SoftwareDescriptor(new SoftwareId("artcraft", "gridcraft"), "1.0.0")
            {
                Hosting = new SoftwareHosting(WebBundle: new SoftwareWebBundle("https://releases.example.test/gridcraft.zip", Sha256: new string('0', 64))),
            };
            using var client = new HttpClient(new StubHandler(zipBytes));
            var host = new LocalSoftwareWebBundleHost(
                new StubEgress(client),
                Options.Create(new SoftwareWebBundleOptions { CacheRoot = tempRoot }),
                IntoChat.Testing.TestSovereignHome.Temporary(),
                NullLogger<LocalSoftwareWebBundleHost>.Instance);

            var html = await host.ReadIndexHtmlAsync(software, TestContext.Current.CancellationToken);
            Assert.Null(html);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) { Directory.Delete(tempRoot, recursive: true); }
        }
    }

    [Fact]
    public async Task ServesConfiguredLocalDirectoryWithZeroNetworkEgress()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "intochat-sw-web-local-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempRoot);
            await File.WriteAllTextAsync(Path.Combine(tempRoot, "index.html"), "<html>local</html>", TestContext.Current.CancellationToken);
            var software = new SoftwareDescriptor(new SoftwareId("artcraft", "gridcraft"), "1.0.0")
            {
                Hosting = new SoftwareHosting(WebBundle: new SoftwareWebBundle("https://releases.example.test/gridcraft.zip")),
            };
            var handler = new ThrowingHandler();
            using var client = new HttpClient(handler);
            var host = new LocalSoftwareWebBundleHost(
                new StubEgress(client),
                Options.Create(new SoftwareWebBundleOptions
                {
                    LocalDirectories = new Dictionary<string, string> { ["artcraft/gridcraft"] = tempRoot },
                }),
                IntoChat.Testing.TestSovereignHome.Temporary(),
                NullLogger<LocalSoftwareWebBundleHost>.Instance);

            var html = await host.ReadIndexHtmlAsync(software, TestContext.Current.CancellationToken);
            Assert.Equal("<html>local</html>", html);
            Assert.Equal(0, handler.Calls);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) { Directory.Delete(tempRoot, recursive: true); }
        }
    }

    [Fact]
    public async Task ProbesContentRootUiBuildWebForIntoChatUiWithZeroNetworkEgress()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "intochat-sw-web-probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            var webDir = Path.Combine(tempRoot, "ui", "build", "web");
            Directory.CreateDirectory(webDir);
            await File.WriteAllTextAsync(Path.Combine(webDir, "index.html"), "<html>probed-ui</html>", TestContext.Current.CancellationToken);
            var software = new SoftwareDescriptor(new SoftwareId("intochat", "ui"), "1.0.0")
            {
                Hosting = new SoftwareHosting(WebBundle: new SoftwareWebBundle("https://releases.example.test/ui.zip")),
            };
            var handler = new ThrowingHandler();
            using var client = new HttpClient(handler);
            var host = new LocalSoftwareWebBundleHost(
                new StubEgress(client),
                Options.Create(new SoftwareWebBundleOptions()),
                IntoChat.Testing.TestSovereignHome.Temporary(),
                NullLogger<LocalSoftwareWebBundleHost>.Instance,
                new StubHostEnvironment(tempRoot));

            var html = await host.ReadIndexHtmlAsync(software, TestContext.Current.CancellationToken);
            Assert.Equal("<html>probed-ui</html>", html);
            Assert.Equal(0, handler.Calls);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) { Directory.Delete(tempRoot, recursive: true); }
        }
    }

    [Fact]
    public async Task SkipsRemoteDownloadInDevelopmentWhenLocalBundleIsMissing()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "intochat-sw-web-dev-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempRoot);
            var software = new SoftwareDescriptor(new SoftwareId("intochat", "ui"), "1.0.0")
            {
                Hosting = new SoftwareHosting(WebBundle: new SoftwareWebBundle("https://releases.example.test/ui.zip")),
            };
            var handler = new ThrowingHandler();
            using var client = new HttpClient(handler);
            var host = new LocalSoftwareWebBundleHost(
                new StubEgress(client),
                Options.Create(new SoftwareWebBundleOptions { CacheRoot = tempRoot }),
                IntoChat.Testing.TestSovereignHome.Temporary(),
                NullLogger<LocalSoftwareWebBundleHost>.Instance,
                new StubHostEnvironment(tempRoot));

            var html = await host.ReadIndexHtmlAsync(software, TestContext.Current.CancellationToken);
            Assert.Null(html);
            Assert.Equal(0, handler.Calls);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) { Directory.Delete(tempRoot, recursive: true); }
        }
    }

    [Fact]
    public async Task AppliesFailureCooldownBeforeRetryingFailedRemoteDownload()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "intochat-sw-web-cooldown-" + Guid.NewGuid().ToString("N"));
        try
        {
            var software = new SoftwareDescriptor(new SoftwareId("artcraft", "gridcraft"), "1.0.0")
            {
                Hosting = new SoftwareHosting(WebBundle: new SoftwareWebBundle("https://releases.example.test/gridcraft.zip")),
            };
            var handler = new ThrowingHandler();
            using var client = new HttpClient(handler);
            var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 29, 6, 0, 0, TimeSpan.Zero));
            var host = new LocalSoftwareWebBundleHost(
                new StubEgress(client),
                Options.Create(new SoftwareWebBundleOptions
                {
                    CacheRoot = tempRoot,
                    FailureRetryCooldown = TimeSpan.FromMinutes(5),
                }),
                IntoChat.Testing.TestSovereignHome.Temporary(),
                NullLogger<LocalSoftwareWebBundleHost>.Instance,
                hostEnvironment: null,
                timeProvider: clock);

            Assert.Null(await host.ReadIndexHtmlAsync(software, TestContext.Current.CancellationToken));
            Assert.Equal(1, handler.Calls);

            clock.Advance(TimeSpan.FromMinutes(2));
            Assert.Null(await host.ReadIndexHtmlAsync(software, TestContext.Current.CancellationToken));
            Assert.Equal(1, handler.Calls);

            clock.Advance(TimeSpan.FromMinutes(4));
            Assert.Null(await host.ReadIndexHtmlAsync(software, TestContext.Current.CancellationToken));
            Assert.Equal(2, handler.Calls);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) { Directory.Delete(tempRoot, recursive: true); }
        }
    }

    private sealed class AdjustableTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }

    private static byte[] CreateBundleZip(string indexHtml, string appJs)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(zip, "index.html", Encoding.UTF8.GetBytes(indexHtml));
            WriteEntry(zip, "app.js", Encoding.UTF8.GetBytes(appJs));
            WriteEntry(zip, "app.js.br", Encoding.UTF8.GetBytes(appJs));
        }
        return ms.ToArray();
    }

    private static void WriteEntry(ZipArchive zip, string name, byte[] data)
    {
        var entry = zip.CreateEntry(name);
        using var s = entry.Open();
        s.Write(data, 0, data.Length);
    }

    private sealed class StubEgress(HttpClient client) : IEgress
    {
        public HttpClient Client(string name) => client;
    }

    private sealed class StubHandler(byte[] payload) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) });
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            throw new InvalidOperationException("Network egress should not be invoked.");
        }
    }

    private sealed class StubHostEnvironment(string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "IntoChat.Tests";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
