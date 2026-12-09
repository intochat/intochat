using System.Net;
using IntoChat.OS.Kernel.AspireServer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Kernel.Tests.Integration;

public sealed class NginxProxyFacts(NginxProxyFacts.Fixture fixture) : IClassFixture<NginxProxyFacts.Fixture>
{
    public sealed class Fixture : IAsyncLifetime
    {
        private WebApplication? _app;

        public HttpClient Client { get; private set; } = null!;
        public string TempDir { get; private set; } = "";

        public async ValueTask InitializeAsync()
        {
            TempDir = Path.Combine(Path.GetTempPath(), $"intochat-web-shell-{Guid.NewGuid():N}");
            Directory.CreateDirectory(TempDir);
            Directory.CreateDirectory(Path.Combine(TempDir, "artcraft", "photocraft"));
            Directory.CreateDirectory(Path.Combine(TempDir, "artcraft", "filmcraft"));

            await File.WriteAllTextAsync(Path.Combine(TempDir, "index.html"), "<html><body>shell-index</body></html>");
            await File.WriteAllTextAsync(Path.Combine(TempDir, "artcraft", "photocraft", "index.html"), "<html><body>photocraft-index</body></html>");
            await File.WriteAllTextAsync(Path.Combine(TempDir, "artcraft", "filmcraft", "index.html"), "<html><body>filmcraft-index</body></html>");
            await File.WriteAllTextAsync(Path.Combine(TempDir, "config.json"), """{"kernelUrl":""}""");
            await File.WriteAllTextAsync(Path.Combine(TempDir, "artcraft", "photocraft", "studio.js"), "studio-js");

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = "Production",
                WebRootPath = TempDir,
            });
            builder.WebHost.UseUrls("http://127.0.0.1:0");

            _app = builder.Build();
            _app.UseStaticWebShell();
            IntoChat.OS.Modules.Apps.ArtCraftWebEndpoints.Map(_app);

            _app.MapGet("/{handle}/{collection}/{key}", () => Results.StatusCode(StatusCodes.Status401Unauthorized));
            _app.MapGet("/alive", () => Results.Text("alive", "text/plain"));
            _app.MapGet("/ready", () => Results.Text("ready", "text/plain"));
            _app.MapGet("/auth/status", (HttpContext ctx) =>
            {
                ctx.Response.Headers.Append("Set-Cookie", "ic_session=abc; Path=/; HttpOnly; SameSite=Lax");
                return Results.Json(new { ok = true });
            });

            await _app.StartAsync();

            var address = _app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!
                .Addresses.First();

            Client = new HttpClient
            {
                BaseAddress = new Uri(address),
                Timeout = TimeSpan.FromSeconds(10),
            };
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                Client?.Dispose();

                if (_app is not null)
                {
                    try
                    {
                        await _app.StopAsync();
                    }
                    finally
                    {
                        await _app.DisposeAsync();
                    }
                }
            }
            finally
            {
                DigitalBrain.Testing.TempDirectory.DeleteIfPresent(TempDir);
            }
        }
    }

    private readonly HttpClient _client = fixture.Client;
    private readonly string _tempDir = fixture.TempDir;

    [Fact]
    public async Task StaticIndexServedDirectly()
    {
        var response = await _client!.GetAsync("/", TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("shell-index", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ArtcraftPagesCarryTheirBaseAndBridgeAndAMissingAssetIsNeverThePage()
    {
        var ct = TestContext.Current.CancellationToken;
        var photocraftRoot = await _client!.GetAsync("/artcraft/photocraft/", ct);
        var photocraftBody = await photocraftRoot.Content.ReadAsStringAsync(ct);
        Assert.Equal(HttpStatusCode.OK, photocraftRoot.StatusCode);
        Assert.Contains("photocraft-index", photocraftBody, StringComparison.Ordinal);
        Assert.Contains("<base href=\"/artcraft/photocraft/\">", photocraftBody, StringComparison.Ordinal);
        Assert.Contains("data-artcraft-vfs-bridge", photocraftBody, StringComparison.Ordinal);

        var raw = await _client.GetAsync("/artcraft/photocraft/index.html", ct);
        Assert.Contains("data-artcraft-vfs-bridge", await raw.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);

        var photocraftDeep = await _client.GetAsync("/artcraft/photocraft/workspace/canvas", ct);
        Assert.Equal(HttpStatusCode.OK, photocraftDeep.StatusCode);
        Assert.Contains("photocraft-index", await photocraftDeep.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);

        foreach (var missing in new[] { "/artcraft/photocraft/app/missing.js", "/artcraft/photocraft/missing_bg.wasm", "/artcraft/photocraft/missing.css" })
        {
            var response = await _client.GetAsync(missing, ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.NotEqual("text/html", response.Content.Headers.ContentType?.MediaType);
        }

        var filmcraftRoot = await _client.GetAsync("/artcraft/filmcraft/", ct);
        Assert.Equal(HttpStatusCode.OK, filmcraftRoot.StatusCode);
        Assert.Contains("filmcraft-index", await filmcraftRoot.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFileWinsOverARouteOfTheSameShape()
    {
        var asset = await _client!.GetAsync("/artcraft/photocraft/studio.js", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
        Assert.Equal("studio-js", await asset.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var index = await _client.GetAsync("/artcraft/photocraft/index.html", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, index.StatusCode);

        var route = await _client.GetAsync("/someone/apps/thing", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, route.StatusCode);
    }

    [Fact]
    public async Task ConfigJsonCarriesNoStoreHeaderWhenPresentAndWhenMissing()
    {
        var response = await _client!.GetAsync("/config.json", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);

        var configFile = Path.Combine(_tempDir, "config.json");
        File.Delete(configFile);
        try
        {
            var missingResponse = await _client.GetAsync("/config.json", TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.NotFound, missingResponse.StatusCode);
            Assert.Contains("no-store", missingResponse.Headers.CacheControl?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await File.WriteAllTextAsync(configFile, """{"kernelUrl":""}""", TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task KernelEndpointsAndUnknownRoutesCoexistWithStaticShell()
    {
        var alive = await _client!.GetAsync("/alive", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
        Assert.Equal("alive", await alive.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var auth = await _client.GetAsync("/auth/status", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, auth.StatusCode);
        Assert.True(auth.Headers.TryGetValues("Set-Cookie", out var cookies));
        Assert.Contains(cookies, c => c.Contains("ic_session=abc", StringComparison.Ordinal));

        var notFound = await _client.GetAsync("/unknown-route", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
    }
}
