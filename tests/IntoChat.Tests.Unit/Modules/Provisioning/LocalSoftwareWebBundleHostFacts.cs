using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Capabilities.Http;
using IntoChat.Provisioning.Software;
using IntoChat.Software;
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
                NullLogger<LocalSoftwareWebBundleHost>.Instance);

            var html = await host.ReadIndexHtmlAsync(software, TestContext.Current.CancellationToken);
            Assert.Null(html);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) { Directory.Delete(tempRoot, recursive: true); }
        }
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
}
