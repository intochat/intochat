using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using IntoChat.Capabilities.Identity;
using IntoChat.Testing.Orleans;
using IntoChat.Client;
using IntoChat.Host.Configuration;
using IntoChat.Kernel;
using IntoChat.Modules.Identity.Accounts;
using IntoChat.Tests.Browser.Scenarios;
using IntoChat.Tests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Yarp.ReverseProxy.Transforms;
using ModuleConfiguration = IntoChat.Modules.Configuration.ModuleConfiguration;
using IntoChat.Boot.Contracts;

namespace IntoChat.Tests.Browser.Scripts;

[CollectionDefinition(nameof(ScriptBrowserJourneyCollection))]
public sealed class ScriptBrowserJourneyCollection : ICollectionFixture<ScriptBrowserJourneyFixture>;

/// <summary>
/// Unified in-process OS Kernel + Flutter web shell + warm Chromium fixture for live headed E2E script journeys.
/// Scripts execute in-process via <see cref="RunScriptAsync"/> over the real gRPC loopback edge and auth gates so
/// IDE breakpoints hit directly inside <c>await foreach (var e in brain.On&lt;T&gt;())</c> while Chromium renders live UI updates.
/// Set <c>INTOCHAT_E2E_HEADED=1</c> to watch Chromium with SlowMo and red outlines; set <c>INTOCHAT_E2E_PAUSE=1</c> to pause
/// via <see cref="IPage.PauseAsync"/> for live inspection.
/// </summary>
public sealed class ScriptBrowserJourneyFixture(WarmBrowserFixture browser) : IAsyncLifetime
{
    private static readonly string[] DisabledModules =
    [
        "artcraft",
        "playwright",
        "postgres",
        "clickhouse",
        "azure",
        "roslyn",
        "sandbox",
    ];

    private readonly TestHome _home = new();
    private WebApplication? _kernelApp;
    private WebApplication? _origin;
    private string _kernelOrigin = string.Empty;
    private string _presence = string.Empty;

    public string Origin { get; private set; } = string.Empty;

    public Uri KernelAddress => new(_kernelOrigin);

    public string Scope { get; } = new BrainId(AccountSession.DefaultLogin).Value;

    public BrainId BrainId => new(Scope);

    public string PresenceToken => _presence;

    public bool IsHeaded => BrowserLaunch.Headed();

    public IServiceProvider Services => (_kernelApp ?? throw new InvalidOperationException("Kernel host is not started.")).Services;

    public string ShellFor(string root) => $"{Origin}/?root={Uri.EscapeDataString(root)}&semantics=true#presence={Uri.EscapeDataString(_presence)}";

    public HttpClient CreateKernelClient()
    {
        var client = new HttpClient { BaseAddress = KernelAddress };
        client.DefaultRequestHeaders.TryAddWithoutValidation(PresenceProof.HeaderName, _presence);
        return client;
    }

    public Brain CreateScript(string scriptName)
        => new(scriptName, KernelAddress, Scope, new CliProof(CliProofKind.Presence, _presence));

    /// <summary>Grants <c>app:script.{scriptName}</c> Run access to each target (<c>{0}</c> is formatted with <see cref="Scope"/>).</summary>
    public async Task ApproveAsync(string scriptName, params string[] targets)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptName);
        var ct = TestContext.Current.CancellationToken;
        using var http = CreateKernelClient();
        foreach (var target in targets)
        {
            var formatted = string.Format(CultureInfo.InvariantCulture, target, Scope);
            var grant = Grant.Tuple($"brain:{Scope}", $"app:script.{scriptName}", formatted, GrantRelations.Run);
            using var response = await http.PostAsJsonAsync($"/brains/{Scope}/grants", grant, ct);
            Assert.True(response.IsSuccessStatusCode, $"grant {formatted}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(ct)}");
        }
    }

    /// <summary>
    /// Runs a <see cref="Brain"/> script in-process over the real gRPC loopback edge so IDE breakpoints hit inside the script body
    /// while Chromium displays live UI updates. Dispose the returned handle to cancel and await script shutdown cleanly.
    /// </summary>
    public RunningScript RunScriptAsync(string scriptName, Func<Brain, CancellationToken, Task> script, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptName);
        ArgumentNullException.ThrowIfNull(script);
        var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var brain = CreateScript(scriptName);
        var task = Task.Run(async () =>
        {
            using (brain)
            {
                try
                {
                    await script(brain, linked.Token);
                }
                catch (OperationCanceledException) when (linked.IsCancellationRequested) { }
                catch (Grpc.Core.RpcException error) when (error.StatusCode == Grpc.Core.StatusCode.Cancelled && linked.IsCancellationRequested) { }
            }
        }, CancellationToken.None);
        return new RunningScript(linked, task);
    }

    /// <summary>Opens an isolated Chromium context and page navigated to <paramref name="root"/>.</summary>
    public async Task<(IBrowserContext Context, IPage Page)> OpenPageAsync(string root, int width = 1440, int height = 900, CancellationToken ct = default)
    {
        var context = await browser.NewContextAsync(width, height, ct);
        try
        {
            var page = await context.NewPageAsync();
            await page.GotoAsync(ShellFor(root), new() { WaitUntil = WaitUntilState.DOMContentLoaded }).WaitAsync(ct);
            return (context, page);
        }
        catch
        {
            await context.CloseAsync();
            throw;
        }
    }

    /// <summary>Highlights <paramref name="target"/> with a red outline during headed runs.</summary>
    public async Task OutlineAsync(IPage page, ILocator target)
    {
        if (!IsHeaded) { return; }
        await page.EvaluateAsync("() => document.querySelectorAll('[data-script-e2e-current]').forEach(e => { e.style.outline = ''; e.removeAttribute('data-script-e2e-current'); })");
        await target.EvaluateAsync("e => { e.setAttribute('data-script-e2e-current', ''); e.style.outline = '3px solid #e5484d'; }");
    }

    /// <summary>Pauses execution in Playwright Inspector when <c>INTOCHAT_E2E_PAUSE=1</c> is set.</summary>
    public static Task PauseIfRequestedAsync(IPage page)
        => BrowserLaunch.Pause() ? page.PauseAsync() : Task.CompletedTask;

    public async ValueTask InitializeAsync()
    {
        try
        {
            var bundle = await WebBundle.Ensure(TestHome.RepoRoot(), "apps/gallery/view");

            var originPort = FreePort();
            var kernelPort = FreePort();
            var siloPort = FreePort();

            Origin = $"http://127.0.0.1:{originPort}";
            _kernelOrigin = $"http://127.0.0.1:{kernelPort}";

            List<string> args =
            [
                $"--{IntoChatOSNames.HomeKey}={_home.Path}",
                $"--{IntoChatOSNames.TopologyKey}={IntoChatOSNames.TopologyLocal}",
                "--IntoChatOS:Auth:Posture=Open",
                $"--{IntoChatOSNames.ShellEnabledKey}=false",
                $"--{IntoChatOSNames.FrontEnabledKey}=false",
                $"--{TopologyContext.SiloPortKey}={siloPort.ToString(CultureInfo.InvariantCulture)}",
                $"--urls={_kernelOrigin}",
            ];
            args.AddRange(DisabledModules.Select(module => $"--{ModuleConfiguration.ModuleSection(module)}:Enabled=false"));
            var kernelBuilder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                Args = [.. args],
                EnvironmentName = "Development",
                ApplicationName = typeof(KernelHost).Assembly.GetName().Name,
                ContentRootPath = Path.GetTempPath(),
            });
            kernelBuilder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
            kernelBuilder.WebHost.UseUrls(_kernelOrigin);
            kernelBuilder.Logging.ClearProviders();

            kernelBuilder.AddIntoChatOSKernel(typeof(KernelHost).Assembly);
            // Keep test kernel deterministic and fast without probing local Ollama/Foundry runtimes on shutdown.
            kernelBuilder.Services.RemoveAll<IntoChat.Modules.Devices.IDeviceChatRoute>();
            kernelBuilder.Services.RemoveAll<IntoChat.Modules.Devices.ILocalRuntime>();
            kernelBuilder.Services.PostConfigure<IntoChat.Modules.AI.AiRuntimeOptions>(ai =>
            {
                ai.OllamaEndpoint = null;
            });

            _kernelApp = kernelBuilder.Build();
            _kernelApp.MapIntoChatOSKernel();

            using var start = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            await _kernelApp.StartAsync(start.Token);
            _presence = await TestHome.ReadPresenceTokenAsync(_home.PresenceFilePath, start.Token, TimeSpan.FromMinutes(2));
            await StartOriginAsync(bundle, _kernelOrigin, start.Token);
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_origin is not null)
        {
            try { await _origin.DisposeAsync(); } catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or InvalidOperationException or ObjectDisposedException) { _ = ex; }
        }

        if (_kernelApp is not null)
        {
            try
            {
                using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                await _kernelApp.StopAsync(stop.Token);
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or InvalidOperationException or ObjectDisposedException) { _ = ex; }

            try { await _kernelApp.DisposeAsync(); } catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or InvalidOperationException or ObjectDisposedException) { _ = ex; }
        }

        _home.Dispose();
    }

    private async Task StartOriginAsync(string bundle, string kernel, CancellationToken ct)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls(Origin);
        builder.Logging.ClearProviders();
        builder.Services.AddHttpForwarder();
        var app = builder.Build();
        var config = JsonSerializer.Serialize(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["INTOCHATOS_UI_BASE"] = Origin,
            ["INTOCHATOS_SHELL"] = "desk",
            ["INTOCHATOS_CHAT"] = "main",
        });

        app.Use((context, next) => context.Request.Path == "/config.json"
            ? Results.Text(config, "application/json").ExecuteAsync(context)
            : next(context));

        var files = new PhysicalFileProvider(bundle);
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = files, ServeUnknownFileTypes = true });
        app.UseRouting();
        app.MapForwarder("/{**catch-all}", kernel, transforms => transforms.AddOriginalHost(true));
        await app.StartAsync(ct);
        _origin = app;
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public sealed class RunningScript(CancellationTokenSource stop, Task completion) : IAsyncDisposable
    {
        public Task Completion => completion;

        public async ValueTask DisposeAsync()
        {
            await stop.CancelAsync();
            try { await completion.WaitAsync(TimeSpan.FromSeconds(10)); }
            catch (TimeoutException) { }
            finally { stop.Dispose(); }
        }
    }
}
