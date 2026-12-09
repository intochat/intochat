using System.Globalization;
using IntoChat.OS.Modules.Microsoft.Playwright;
using IntoChat.OS.Tests.Browser.Drivers;
using IntoChat.OS.Tests.Browser.Scenarios;
using Microsoft.Playwright;

namespace IntoChat.OS.Tests.Browser;

[Collection(nameof(WebShellCollection))]
public sealed class AspireAndOrleansBrowserFacts(WebShellHost host)
{
    private const int OperatorViewportWidth = 1440;
    private const int OperatorViewportHeight = 900;

    [Fact]
    public async Task Aspire_and_orleans_operator_apps_render_full_bleed_web_browsers_and_switch_routes_without_http_errors()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var context = await host.NewBrowserContextAsync(OperatorViewportWidth, OperatorViewportHeight, ct);

        // 1. Aspire (apps/aspire/view): full-bleed WebBrowser (>= 70% viewport height = >= 630px at 900px) + route switching (Resources -> Traces -> Metrics)
        {
            var session = new BrowserTestSession(await context.NewPageAsync());
            var page = session.Page;

            await page.GotoAsync(host.ShellFor("apps/aspire/view"), new() { WaitUntil = WaitUntilState.DOMContentLoaded }).WaitAsync(ct);
            await page.KeyedNode("aspire-shell").First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60_000 }).WaitAsync(ct);

            await session.RunGuardedAsync("Aspire Browser", async () =>
            {
                var aspireBox = await page.MeasureKeyedBoxAsync("aspire-browser", minWidth: 900f, minHeight: 630f, ct);
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[GEOMETRY] Aspire WebBrowser Surface: {aspireBox.Format(OperatorViewportWidth, OperatorViewportHeight)}"));
                Assert.True(
                    aspireBox.HeightRatio(OperatorViewportHeight) >= 0.70f && aspireBox.Height >= 630f,
                    string.Create(CultureInfo.InvariantCulture, $"Aspire WebBrowser must occupy >= 70% of 900px viewport (>= 630px), measured: {aspireBox.Format(OperatorViewportWidth, OperatorViewportHeight)}"));
                Assert.True(
                    aspireBox.WidthRatio(OperatorViewportWidth) >= 0.85f,
                    string.Create(CultureInfo.InvariantCulture, $"Aspire WebBrowser must span full-bleed width (>= 85%w), measured: {aspireBox.Format(OperatorViewportWidth, OperatorViewportHeight)}"));

                await page.ClickButtonAsync("aspire:section:traces", ct);
                await WaitForIframeSrcContainsAsync(page, "/traces", ct);

                await page.ClickButtonAsync("aspire:section:metrics", ct);
                await WaitForIframeSrcContainsAsync(page, "/metrics", ct);

                await page.ClickButtonAsync("aspire:reload", ct);
                await WaitForIframeSrcContainsAsync(page, "reload=1", ct);
            }, ct);

            await page.CloseAsync();
        }

        // 2. Orleans (apps/orleans/view): full-bleed WebBrowser (>= 70% viewport height = >= 630px at 900px) + co-hosted /orleans route switching (Overview -> Grains -> Silos)
        {
            var session = new BrowserTestSession(await context.NewPageAsync());
            var page = session.Page;

            await page.GotoAsync(host.ShellFor("apps/orleans/view"), new() { WaitUntil = WaitUntilState.DOMContentLoaded }).WaitAsync(ct);
            await page.KeyedNode("orleans-shell").First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60_000 }).WaitAsync(ct);

            await session.RunGuardedAsync("Orleans Browser", async () =>
            {
                var orleansBox = await page.MeasureKeyedBoxAsync("orleans-browser", minWidth: 900f, minHeight: 630f, ct);
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[GEOMETRY] Orleans WebBrowser Surface: {orleansBox.Format(OperatorViewportWidth, OperatorViewportHeight)}"));
                Assert.True(
                    orleansBox.HeightRatio(OperatorViewportHeight) >= 0.70f && orleansBox.Height >= 630f,
                    string.Create(CultureInfo.InvariantCulture, $"Orleans WebBrowser must occupy >= 70% of 900px viewport (>= 630px), measured: {orleansBox.Format(OperatorViewportWidth, OperatorViewportHeight)}"));
                Assert.True(
                    orleansBox.WidthRatio(OperatorViewportWidth) >= 0.85f,
                    string.Create(CultureInfo.InvariantCulture, $"Orleans WebBrowser must span full-bleed width (>= 85%w), measured: {orleansBox.Format(OperatorViewportWidth, OperatorViewportHeight)}"));

                await WaitForIframeSrcContainsAsync(page, "/orleans#/overview", ct);

                await page.ClickButtonAsync("orleans:section:grains", ct);
                await WaitForIframeSrcContainsAsync(page, "#/grains", ct);

                await page.ClickButtonAsync("orleans:section:silos", ct);
                await WaitForIframeSrcContainsAsync(page, "#/silos", ct);

                await page.ClickButtonAsync("orleans:reload", ct);
                await WaitForIframeSrcContainsAsync(page, "reload=1", ct);
            }, ct);

            await page.CloseAsync();
        }
    }

    private static async Task WaitForIframeSrcContainsAsync(IPage page, string expectedSubstring, CancellationToken ct)
    {
        try
        {
            await page.WaitForFunctionAsync(
                "expected => Array.from(document.querySelectorAll('iframe')).some(f => (f.src || '').toLowerCase().includes(expected.toLowerCase()))",
                expectedSubstring,
                new PageWaitForFunctionOptions { Timeout = 10_000 }).WaitAsync(ct);
            return;
        }
        catch (TimeoutException)
        {
        }

        var finalSrcs = await page.EvaluateAsync<string[]>("() => Array.from(document.querySelectorAll('iframe')).map(f => f.src || '')").WaitAsync(ct);
        Assert.Contains(finalSrcs, s => s.Contains(expectedSubstring, StringComparison.OrdinalIgnoreCase));
    }
}
