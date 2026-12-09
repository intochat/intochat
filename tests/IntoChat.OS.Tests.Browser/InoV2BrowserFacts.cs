using IntoChat.OS.Tests.Browser.Scenarios;
using Microsoft.Playwright;

namespace IntoChat.OS.Tests.Browser;

/// <summary>
/// Aspire + Playwright browser smoke verification for the Desktop Shell and Ino app.
/// Note: Widgetbook-only component stories belong in Dart <c>flutter test</c> (<c>ui/test/</c>),
/// not in the Aspire WebShellHost which serves <c>ui/build/web-scenarios</c>.
/// </summary>
[Collection(nameof(WebShellCollection))]
public sealed class InoV2BrowserFacts(WebShellHost host)
{
    [Fact]
    public async Task DesktopShell_and_InoApp_boot_cleanly_on_Aspire_host()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var context = await host.NewBrowserContextAsync(ct: ct);
        var page = await context.NewPageAsync();
        var httpErrors = new List<string>();
        page.Response += (_, response) =>
        {
            if (response.Status >= 400)
            {
                httpErrors.Add($"{response.Status} {new Uri(response.Url).AbsolutePath}");
            }
        };

        // 1. Full desktop shell with live presence stream.
        await page.GotoAsync(host.Shell, new() { WaitUntil = WaitUntilState.DOMContentLoaded }).WaitAsync(ct);
        await page.Locator("flt-semantics-host").First
            .WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60_000 }).WaitAsync(ct);

        // 2. Open Ino app directly on the live Aspire kernel.
        await page.GotoAsync(host.ShellFor("apps/ino/view"), new() { WaitUntil = WaitUntilState.DOMContentLoaded }).WaitAsync(ct);
        await page.Locator("flt-semantics-host").First
            .WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60_000 }).WaitAsync(ct);

        Assert.Empty(httpErrors);
    }
}
