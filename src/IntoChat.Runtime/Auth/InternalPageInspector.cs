using System.Security.Claims;
using IntoChat.Host.Http;
using IntoChat.Modules.Identity.Accounts;
using IntoChat.Modules.Microsoft.Playwright;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;

namespace IntoChat.Kernel.Auth;

public sealed record InternalPageReport(string Path, int StatusCode, string Title, IReadOnlyList<string> ConsoleErrors)
{
    public bool IsHealthy => StatusCode is >= 200 and < 400 && ConsoleErrors.Count == 0;
}

public sealed class InternalPageInspector(
    IServer server,
    IConfiguration configuration,
    IOptions<PlaywrightModuleOptions> playwrightOptions,
    WebViewTickets tickets)
{
    private const string ConnectionsPublicOriginKey = "IntoChatOS:Connections:PublicOrigin";

    public async Task<InternalPageReport> InspectAsync(ClaimsPrincipal caller, string relativePath, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (!LocalTarget.IsSafe(relativePath))
        {
            throw new ArgumentException("Invalid target path. Must be a safe relative path starting with '/'.", nameof(relativePath));
        }

        var enterUrl = await tickets.IssueAsync(caller, relativePath, ct).ConfigureAwait(false);
        var targetUri = new Uri(ResolveKernelOrigin(), enterUrl);
        return await NavigateAndCollectAsync(targetUri, relativePath, ct).ConfigureAwait(false);
    }

    private async Task<InternalPageReport> NavigateAndCollectAsync(Uri targetUri, string relativePath, CancellationToken ct)
    {
        using var playwright = await Playwright.CreateAsync().WaitAsync(ct);
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            ExecutablePath = playwrightOptions.Value.ChromiumExecutablePath,
            Timeout = 15_000,
        }).WaitAsync(ct);
        await using var context = await browser.NewContextAsync(new BrowserNewContextOptions { IgnoreHTTPSErrors = true }).WaitAsync(ct);
        var page = await context.NewPageAsync().WaitAsync(ct);
        var consoleErrors = new List<string>();
        page.Console += (_, message) => { if (string.Equals(message.Type, "error", StringComparison.OrdinalIgnoreCase)) { consoleErrors.Add(message.Text); } };
        var response = await page.GotoAsync(targetUri.AbsoluteUri, new PageGotoOptions { WaitUntil = WaitUntilState.Load, Timeout = 20_000 }).WaitAsync(ct);
        var title = await page.TitleAsync().WaitAsync(ct);
        await page.CloseAsync().WaitAsync(ct);
        return new InternalPageReport(relativePath, response?.Status ?? 0, title, consoleErrors);
    }

    private Uri ResolveKernelOrigin()
    {
        if (server.Features.Get<IServerAddressesFeature>()?.Addresses is { } addresses)
        {
            foreach (var raw in addresses)
            {
                if (TryNormalizeLoopbackOrigin(raw) is { } resolved) { return resolved; }
            }
        }

        var configured = configuration[ConnectionsPublicOriginKey];
        if (Uri.TryCreate(configured, UriKind.Absolute, out var publicUri) && publicUri.Scheme is "http" or "https")
        {
            return new Uri(publicUri.GetLeftPart(UriPartial.Authority));
        }

        throw new InvalidOperationException("Unable to resolve Kernel local origin for internal page inspection.");
    }

    private static Uri? TryNormalizeLoopbackOrigin(string raw)
    {
        var normalized = raw
            .Replace("://0.0.0.0:", "://127.0.0.1:", StringComparison.Ordinal)
            .Replace("://[::]:", "://127.0.0.1:", StringComparison.Ordinal)
            .Replace("://*:", "://127.0.0.1:", StringComparison.Ordinal)
            .Replace("://+:", "://127.0.0.1:", StringComparison.Ordinal);
        return Uri.TryCreate(normalized, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            ? new Uri(uri.GetLeftPart(UriPartial.Authority))
            : null;
    }
}
