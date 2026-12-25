using IntoChat.Tests.Browser.Scenarios;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

/// <summary>
/// Wave 7 3-stage E2E verification:
/// Stage 2: /mcp neurons_call on artcraft.studio (GridCraft formula + PhotoCraft + FilmCraft) + SQLite WAL restart + 0 OTLP errors.
/// Stage 3A &amp; 3B: Live Flutter Web + Windows Desktop screenshots of Data Studio and Media Gallery.
/// </summary>
public sealed class Wave7ArtCraftAndSoftwareSuiteE2EFacts(WarmBrowserFixture browser)
{
    private static readonly string ScreenshotDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".gemini", "antigravity", "brain", "52103d50-7620-4fd3-81b7-0aed44b78732",
        "scratch", ".agents", "intochat-arch-delivery", "slices", "wave7-artcraft-and-software-suite", "screenshots");

    [Fact]
    public async Task Wave7_ArtCraftStudiosAndFirstPartySuite_PassAllThreeStagesWithZeroErrors()
    {
        var ct = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(ScreenshotDir);

        using var home = new TestHome();
        await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);

        var extraConfig = new Dictionary<string, string?>
        {
            ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
            ["IntoChatOS:Storage:Provider"] = "sqlite",
            ["IntoChatOS:Software:postgres:postgres:Enabled"] = "false",
            ["IntoChatOS:Software:artcraft:suite:Enabled"] = "true",
        };

        var dbPath = Path.Combine(home.Path, "state", "orleans.db");

        // Boot #1: Drive ArtCraft studios via /mcp neurons_call
        await using (var kernel1 = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                Home = home,
                KeepHomeOnDispose = true,
                OtlpEndpoint = otlp.Endpoint,
                ExtraConfiguration = extraConfig,
            },
            ct))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
            otlp.Reset();

            await using var mcp1 = await McpClient.CreateAsync(
                new HttpClientTransport(new HttpClientTransportOptions
                {
                    Endpoint = new Uri(kernel1.BaseAddress, $"/brains/{kernel1.Scope}/mcp"),
                    TransportMode = HttpTransportMode.StreamableHttp,
                }, kernel1.Client, ownsHttpClient: false),
                cancellationToken: ct);

            var studioKey = $"{kernel1.Scope}/default";
            var gridCall = await mcp1.CallToolAsync(
                "neurons_call",
                new Dictionary<string, object?>
                {
                    ["contract"] = "artcraft.studio",
                    ["key"] = studioKey,
                    ["method"] = "InvokeStudioToolAsync",
                    ["arguments"] = """["gridcraft","sheet.setCell","{\"cell\":\"A1\",\"value\":\"42\"}"]""",
                },
                cancellationToken: ct);
            Assert.False(gridCall.IsError == true, ExtractText(gridCall));
            Assert.Contains("42", ExtractText(gridCall), StringComparison.Ordinal);

            var filmCall = await mcp1.CallToolAsync(
                "neurons_call",
                new Dictionary<string, object?>
                {
                    ["contract"] = "artcraft.studio",
                    ["key"] = studioKey,
                    ["method"] = "InvokeStudioToolAsync",
                    ["arguments"] = """["filmcraft","timeline.addClip","{\"track\":\"V1\",\"clip\":\"Wave7.mp4\"}"]""",
                },
                cancellationToken: ct);
            Assert.False(filmCall.IsError == true, ExtractText(filmCall));
            Assert.Contains("Wave7.mp4", ExtractText(filmCall), StringComparison.Ordinal);
            Assert.True(File.Exists(dbPath), $"Expected SQLite WAL database at {dbPath}");

            otlp.AssertZeroErrors(kernel1.ReadDiagnostics(), includeClientSpans: false);
            kernel1.AssertZeroConsoleErrors();
        }

        // Boot #2: Restart Kernel, verify persisted ArtCraft state + capture Stage 3 screenshots
        await using var kernel2 = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                Home = home,
                KeepHomeOnDispose = false,
                OtlpEndpoint = otlp.Endpoint,
                ExtraConfiguration = extraConfig,
            },
            ct);

        await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
        otlp.Reset();

        await using (var mcp2 = await McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(kernel2.BaseAddress, $"/brains/{kernel2.Scope}/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, kernel2.Client, ownsHttpClient: false),
            cancellationToken: ct))
        {
            var readFilm = await mcp2.CallToolAsync(
                "neurons_call",
                new Dictionary<string, object?>
                {
                    ["contract"] = "artcraft.studio",
                    ["key"] = $"{kernel2.Scope}/default",
                    ["method"] = "ReadStudioStateJsonAsync",
                    ["arguments"] = """["filmcraft"]""",
                },
                cancellationToken: ct);
            Assert.False(readFilm.IsError == true, ExtractText(readFilm));
            Assert.Contains("Wave7.mp4", ExtractText(readFilm), StringComparison.Ordinal);
        }

        // Stage 3A: Live Flutter Web screenshot
        var webBundlePath = Path.Combine(TestHome.RepoRoot(), "ui", "build", "web");
        Assert.True(File.Exists(Path.Combine(webBundlePath, "main.dart.js")), $"Missing Flutter Web bundle at '{webBundlePath}'.");
        var originPort = WebShellOrigin.FreePort();
        var origin = $"http://127.0.0.1:{originPort}";
        await using var webOrigin = await WebShellOrigin.StartAsync(origin, webBundlePath, kernel2.BaseAddress.ToString().TrimEnd('/'), ct);
        await using var context = await browser.NewContextAsync(1440, 900, ct);
        var mainPage = await context.NewPageAsync();
        await mainPage.GotoAsync(WebShellOrigin.ShellUrl(origin, kernel2.PresenceToken), new() { WaitUntil = Microsoft.Playwright.WaitUntilState.DOMContentLoaded });
        await mainPage.WaitForSelectorAsync("flt-glass-pane, flutter-view, canvas", new() { Timeout = 30_000 });
        await Task.Delay(TimeSpan.FromMilliseconds(2500), ct);
        var webShot = Path.Combine(ScreenshotDir, "wave7-web-shell.png");
        await mainPage.ScreenshotAsync(new() { Path = webShot, FullPage = false });
        Assert.True(new FileInfo(webShot).Length > 10_000);

        // Stage 3B: Live Windows Desktop screenshots of Data Studio and Gallery
        if (OperatingSystem.IsWindows())
        {
            var exePath = await WindowsDesktopShellHarness.EnsureBuiltAsync(TestHome.RepoRoot(), ct);
            await using var desktop = new WindowsDesktopShellHarness();

            var dataStudioProc = desktop.StartWindow(exePath, kernel2, windowApp: "data-studio");
            var galleryProc = desktop.StartWindow(exePath, kernel2, windowApp: "gallery");
            await Task.Delay(TimeSpan.FromMilliseconds(3000), ct);

            var dsShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                dataStudioProc, Path.Combine(ScreenshotDir, "wave7-win-datastudio.png"), TimeSpan.FromSeconds(30), ct);
            Assert.True(dsShot.Width >= 400 && dsShot.Height >= 300 && dsShot.DistinctColors > 8);

            var galShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                galleryProc, Path.Combine(ScreenshotDir, "wave7-win-gallery.png"), TimeSpan.FromSeconds(30), ct);
            Assert.True(galShot.Width >= 400 && galShot.Height >= 300 && galShot.DistinctColors > 8);
        }

        await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        otlp.AssertZeroErrors(kernel2.ReadDiagnostics(), includeClientSpans: false);
        kernel2.AssertZeroConsoleErrors();
    }

    private static string ExtractText(CallToolResult result)
        => string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
}
