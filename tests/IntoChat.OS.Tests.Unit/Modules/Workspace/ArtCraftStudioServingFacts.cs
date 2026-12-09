using System.Text.RegularExpressions;
using IntoChat.OS.Modules.ArtCraft;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

namespace IntoChat.OS.Modules.Apps.Tests.Unit;

// Every studio page and asset is served by ArtCraftWebEndpoints. A bundle laid out as PhotoCraft 0.21.0 ships it (the boot
// module at the root, the app's glue under app/ importing ./snippets/ that live at the root) loads: each import resolves with
// the right MIME type, hashed files are cached for good, a missing .js is a 404 and never the page, and sidecars are sent.
public sealed class ArtCraftStudioServingFacts : IDisposable
{
    private const string Boot = "photocraft-web-boot-3455ac01d0e6aadf";
    private const string Snippet = "snippets/eframe-d31a8450ea12dfc1/inline0.js";
    private readonly string webRoot = Path.Combine(Path.GetTempPath(), "artcraft-serving-" + Guid.NewGuid().ToString("N"));
    private string Bundle => Path.Combine(webRoot, "artcraft", "photocraft");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ArtCraftStudioServingFacts()
    {
        Write("index.html", $$"""
            <!DOCTYPE html><html><head><title>PhotoCraft</title>
            <script type="module">import init from './{{Boot}}.js'; await init({ module_or_path: './{{Boot}}_bg.wasm' });</script>
            <link rel="modulepreload" href="./{{Snippet}}"></head><body></body></html>
            """);
        Write($"{Boot}.js", "import * as app from './app/photocraft-web.js'; export default async function init() {}");
        Write($"{Boot}_bg.wasm", "\0asm");
        Write("app/photocraft-web.js", $"import {{ egui_text_agent_activate }} from './{Snippet}';");
        Write("app/parts.txt", "photocraft-parts 1\nphotocraft-web-e937a3454f51996d.part-aa\n");
        Write("app/photocraft-web-e937a3454f51996d.part-aa", "gzip-bytes");
        Write(Snippet, "export function egui_text_agent_activate() {}");
    }

    public void Dispose()
    {
        if (Directory.Exists(webRoot)) { Directory.Delete(webRoot, recursive: true); }
    }

    [Fact]
    public void EveryImportOfThePhotoCraftLayoutResolves()
    {
        Assert.Empty(ArtCraftBundleLayout.UnresolvedImports(Bundle));
        Assert.Equal(Path.Combine(Bundle, "snippets", "eframe-d31a8450ea12dfc1", "inline0.js"),
            ArtCraftBundleLayout.Resolve(Bundle, "app/" + Snippet));
    }

    [Fact]
    public void AnImportTheBundleDoesNotHoldIsReported()
    {
        File.Delete(Path.Combine(Bundle, Snippet.Replace('/', Path.DirectorySeparatorChar)));

        var missing = Assert.Single(ArtCraftBundleLayout.UnresolvedImports(Bundle), line => line.StartsWith("app/", StringComparison.Ordinal));
        Assert.Equal($"app/photocraft-web.js -> ./{Snippet}", missing);
    }

    [Theory]
    [InlineData($"{Boot}.js", "text/javascript; charset=utf-8", "public, max-age=31536000, immutable")]
    [InlineData($"{Boot}_bg.wasm", "application/wasm", "public, max-age=31536000, immutable")]
    [InlineData("app/photocraft-web.js", "text/javascript; charset=utf-8", "no-cache")]
    [InlineData("app/" + Snippet, "text/javascript; charset=utf-8", "public, max-age=31536000, immutable")]
    [InlineData("app/parts.txt", "text/plain", "no-cache")]
    [InlineData("app/photocraft-web-e937a3454f51996d.part-aa", "application/octet-stream", "public, max-age=31536000, immutable")]
    public async Task EachAssetIsServedWithItsTypeAndCachePolicy(string asset, string contentType, string cacheControl)
    {
        var (status, headers, _) = await Get(asset);

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal(contentType, headers.ContentType.ToString());
        Assert.Equal(cacheControl, headers.CacheControl.ToString());
        Assert.Equal("nosniff", headers.XContentTypeOptions.ToString());
    }

    [Theory]
    [InlineData("app/missing-module.js")]
    [InlineData("missing_bg.wasm")]
    [InlineData("styles/missing.css")]
    [InlineData("..%2f..%2fappsettings.json")]
    [InlineData("..\\..\\web.config")]
    public async Task AMissingFileIsA404NeverThePage(string asset)
    {
        var (status, headers, _) = await Get(asset);

        Assert.Equal(StatusCodes.Status404NotFound, status);
        Assert.DoesNotContain("text/html", headers.ContentType.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnExtensionlessPathIsADeepLinkIntoThePageWithItsBaseAndBridge()
    {
        var (status, headers, body) = await Get("edit/layer-1");

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.StartsWith("text/html", headers.ContentType.ToString(), StringComparison.Ordinal);
        Assert.Contains("<base href=\"/artcraft/photocraft/\">", body, StringComparison.Ordinal);
        Assert.Contains("data-artcraft-vfs-bridge", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePageAlwaysCarriesTheBaseHrefAndTheBridge()
    {
        var context = Context();
        var result = await ArtCraftWebEndpoints.ServeStudioPageAsync("photocraft", context, Environment(), Ct);
        var body = await Execute(result, context);

        Assert.Contains("<base href=\"/artcraft/photocraft/\">", body, StringComparison.Ordinal);
        Assert.Contains("data-artcraft-vfs-bridge=\"1\"", body, StringComparison.Ordinal);
        Assert.Equal("no-cache", context.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task APreCompressedSidecarIsSentWhenTheBrowserAcceptsIt()
    {
        ArtCraftBundleLayout.WritePrecompressed(Bundle);

        var (status, headers, _) = await Get($"{Boot}.js", acceptEncoding: "gzip, deflate, br");
        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal("br", headers.ContentEncoding.ToString());
        Assert.Equal("text/javascript; charset=utf-8", headers.ContentType.ToString());
        Assert.Equal("Accept-Encoding", headers.Vary.ToString());

        var (_, gzip, _) = await Get($"{Boot}.js", acceptEncoding: "gzip, br;q=0");
        Assert.Equal("gzip", gzip.ContentEncoding.ToString());

        // The gzipped wasm parts are the release's own bytes: never re-encoded, never given a sidecar.
        Assert.False(File.Exists(Path.Combine(Bundle, "app", "photocraft-web-e937a3454f51996d.part-aa.br")));
        var (_, part, _) = await Get("app/photocraft-web-e937a3454f51996d.part-aa", acceptEncoding: "br, gzip");
        Assert.Equal("", part.ContentEncoding.ToString());
    }

    [Fact]
    public async Task TheHubOpensADocumentInTheStudioThatReadsItsExtension()
    {
        var context = Context();
        context.Request.QueryString = new QueryString("?doc=/work/poster.psd");
        var body = await Execute(await ArtCraftWebEndpoints.ServeStudioPageAsync("artcraft", context, Environment(), Ct), context);

        Assert.Contains("<base href=\"/artcraft/photocraft/\">", body, StringComparison.Ordinal);
        Assert.Contains("const appId = \"photocraft\";", body, StringComparison.Ordinal);
    }

    [Fact]
    public void TheHubRoutesEveryStudioExtensionAndListsEveryStudio()
    {
        var hub = ArtCraftWebEndpoints.RenderInteractiveStudioHtml(ArtCraftCatalog.Get(ArtCraftCatalog.HubId));

        Assert.Equal(17, ArtCraftCatalog.All.Count);
        foreach (var studio in ArtCraftCatalog.All.Where(static s => s.Id != ArtCraftCatalog.HubId))
        {
            Assert.Contains($"href=\"/artcraft/{studio.Id}/index.html\"", hub, StringComparison.Ordinal);
            foreach (var extension in studio.SupportedExtensions)
            {
                Assert.NotNull(ArtCraftCatalog.FindByExtension("/work/file" + extension));
                Assert.Contains($"\"{extension.ToLowerInvariant()}\":", hub, StringComparison.Ordinal);
            }
        }
        Assert.Contains("id=\"artcraft-router\"", hub, StringComparison.Ordinal);
    }

    [Fact]
    public void AStudioWithoutAWebReleaseIsAWorkingSceneSurfaceNotADownloadButton()
    {
        var solid = ArtCraftWebEndpoints.RenderInteractiveStudioHtml(ArtCraftCatalog.Get("solidcraft"), "/work/scene.obj", "alice");

        Assert.DoesNotContain("/install", solid, StringComparison.Ordinal);
        Assert.Contains("id=\"viewport\"", solid, StringComparison.Ordinal);
        Assert.Contains("loadArtifactBytes", solid, StringComparison.Ordinal);
        Assert.Contains("saveArtifactBytes", solid, StringComparison.Ordinal);
        Assert.Contains("window.artcraftStudio", solid, StringComparison.Ordinal);
    }

    [Fact]
    public void ARemotePageNeverStartsAnInstallTheServerRefuses()
    {
        var page = ArtCraftWebEndpoints.RenderInteractiveStudioHtml(ArtCraftCatalog.Get("filmcraft"), canInstall: false);

        Assert.Contains("const autoBoot = false;", page, StringComparison.Ordinal);
        Assert.Contains("is not bundled on this server yet", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CdnStoreInjectsCdnBaseHrefAndVfsBridgeAndRedirectsAssets()
    {
        var cdnStore = new FakeBundleStore(
            publicBaseHref: "https://cdn.example.com/artcraft-web/filmcraft-0.18.0/",
            indexHtml: "<!DOCTYPE html><html><head><title>FilmCraft</title></head><body></body></html>");
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IArtCraftWebBundleStore>(cdnStore)
            .BuildServiceProvider();

        var pageContext = new DefaultHttpContext { RequestServices = services };
        pageContext.Response.Body = new MemoryStream();
        var emptyEnv = new Env(Path.Combine(Path.GetTempPath(), "empty-artcraft-" + Guid.NewGuid().ToString("N")));
        var pageBody = await Execute(await ArtCraftWebEndpoints.ServeStudioPageAsync("filmcraft", pageContext, emptyEnv, Ct), pageContext);

        Assert.Contains("<base href=\"https://cdn.example.com/artcraft-web/filmcraft-0.18.0/\">", pageBody, StringComparison.Ordinal);
        Assert.Contains("data-artcraft-vfs-bridge=\"1\"", pageBody, StringComparison.Ordinal);

        var assetContext = new DefaultHttpContext { RequestServices = services };
        assetContext.Response.Body = new MemoryStream();
        await Execute(await ArtCraftWebEndpoints.ServeStudioAssetAsync("filmcraft", "app/filmcraft-web.js", assetContext, emptyEnv, Ct), assetContext);
        Assert.Equal(StatusCodes.Status302Found, assetContext.Response.StatusCode);
        Assert.Equal("https://cdn.example.com/artcraft-web/filmcraft-0.18.0/app/filmcraft-web.js", assetContext.Response.Headers.Location.ToString());
    }

    [Fact]
    public async Task RemoteBlobStoreStreamsPrecompressedAssetWithoutLocalDisk()
    {
        var blobStore = new FakeBundleStore(
            publicBaseHref: null,
            indexHtml: null,
            asset: new ArtCraftWebAsset(new MemoryStream("wasm-br"u8.ToArray()), "br"));
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IArtCraftWebBundleStore>(blobStore)
            .BuildServiceProvider();

        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Headers.AcceptEncoding = "br, gzip";
        context.Response.Body = new MemoryStream();
        var emptyEnv = new Env(Path.Combine(Path.GetTempPath(), "empty-artcraft-" + Guid.NewGuid().ToString("N")));

        var body = await Execute(await ArtCraftWebEndpoints.ServeStudioAssetAsync("filmcraft", "filmcraft_bg.wasm", context, emptyEnv, Ct), context);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.Equal("application/wasm", context.Response.Headers.ContentType.ToString());
        Assert.Equal("br", context.Response.Headers.ContentEncoding.ToString());
        Assert.Equal("wasm-br", body);
    }

    private sealed class FakeBundleStore(string? publicBaseHref, string? indexHtml, ArtCraftWebAsset? asset = null) : IArtCraftWebBundleStore
    {
        public string? ResolvePublicBaseHref(ArtCraftAppDescriptor descriptor) => publicBaseHref;
        public Task<string?> ReadIndexHtmlAsync(ArtCraftAppDescriptor descriptor, CancellationToken ct = default) => Task.FromResult(indexHtml);
        public Task<ArtCraftWebAsset?> OpenAssetAsync(ArtCraftAppDescriptor descriptor, string assetPath, string? acceptEncoding, CancellationToken ct = default)
            => Task.FromResult(asset);
    }

    private async Task<(int Status, IHeaderDictionary Headers, string Body)> Get(string asset, string? acceptEncoding = null)
    {
        var context = Context();
        if (acceptEncoding is not null) { context.Request.Headers.AcceptEncoding = acceptEncoding; }
        var result = await ArtCraftWebEndpoints.ServeStudioAssetAsync("photocraft", asset, context, Environment(), Ct);
        var body = await Execute(result, context);
        return (context.Response.StatusCode, context.Response.Headers, body);
    }

    private static DefaultHttpContext Context()
    {
        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static async Task<string> Execute(IResult result, HttpContext context)
    {
        await result.ExecuteAsync(context);
        context.Response.Body.Position = 0;
        return await new StreamReader(context.Response.Body).ReadToEndAsync(Ct);
    }

    private IWebHostEnvironment Environment() => new Env(webRoot);

    private void Write(string relative, string content)
    {
        var path = Path.Combine(Bundle, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private sealed class Env(string webRoot) : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = webRoot;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "tests";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = webRoot;
        public string EnvironmentName { get; set; } = "Test";
    }
}
