using System.Reflection;
using System.Text.Json;
using IntoChat.Configuration;
using IntoChat.Host.Configuration;
using IntoChat.Host.Modules;
using IntoChat.Kernel;
using IntoChat.Neurons;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software;
using IntoChat.Software.Marketplace.Runtime.Workspace.Apps;
using IntoChat.Software.Marketplace.Runtime.Workspace.Features;
using IntoChat.Software.UI.Internal.Shell;
using IntoChat.Software.UI.Internal.Shell.Shared;
using IntoChat.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using AppRef = IntoChat.Sdk.Sandbox.Primitives.AppRef;

namespace IntoChat.Tests.Unit.Apps;

// Three lists show apps to a person: the launcher list (InstalledAppCatalog), the shell's fallback when that list cannot
// be read, and Command Center. Each test reads all three through the code that serves them.
public sealed class ScreenStageFacts
{
    private const string HiddenId = "stage-hidden";
    private const string PreviewId = "stage-preview";
    private const string ReadyId = "stage-ready";
    private const string UntitledId = "stage-un_titled";

    private static readonly BrainId Brain = new("owner");

    public ScreenStageFacts()
    {
        ScreenPackageRegistry.Register(typeof(HiddenScreen), static () => SoftwareAppPackage.FromScreen<HiddenScreen>(HiddenId, "1.0.0"));
        ScreenPackageRegistry.Register(typeof(PreviewScreen), static () => SoftwareAppPackage.FromScreen<PreviewScreen>(PreviewId, "1.0.0"));
        ScreenPackageRegistry.Register(typeof(ReadyScreen), static () => SoftwareAppPackage.FromScreen<ReadyScreen>(ReadyId, "1.0.0"));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void AScreenIsReadyUnlessItSaysOtherwise()
    {
        Assert.Equal(ScreenStage.Ready, new ScreenAttribute().Stage);

        var hidden = SoftwareAppPackage.FromScreen<HiddenScreen>(HiddenId, "1.0.0").Manifest;
        var preview = SoftwareAppPackage.FromScreen<PreviewScreen>(PreviewId, "1.0.0").Manifest;
        var ready = SoftwareAppPackage.FromScreen<ReadyScreen>(ReadyId, "1.0.0").Manifest;

        Assert.Equal((true, false), (hidden.Headless, hidden.Preview));
        Assert.Equal((false, true), (preview.Headless, preview.Preview));
        Assert.Equal((false, false), (ready.Headless, ready.Preview));
    }

    [Fact]
    public async Task AHiddenScreenIsInNoList_AlsoWhenTheBrainHoldsAStoredAppOfThatName()
    {
        // The stored copy was saved before the screen was hidden, so its own manifest says nothing of it.
        var stored = new StoredApps(HiddenId, "stored-app");

        var installed = (await InstalledAsync([typeof(ScreenStageFacts).Assembly], stored: stored)).Select(static t => t.Id).ToArray();

        Assert.Contains("stored-app", installed);
        Assert.Contains(ReadyId, installed);
        Assert.DoesNotContain(HiddenId, installed);

        var shell = (await ShellFallbackAsync()).Select(static t => t.GetProperty("id").GetString()).ToArray();
        Assert.Contains(ReadyId, shell);
        Assert.DoesNotContain(HiddenId, shell);

        Assert.Contains($"row:app-{ReadyId}", await CommandCenterRowsAsync("Stage Ready"));
        Assert.DoesNotContain($"row:app-{HiddenId}", await CommandCenterRowsAsync("Stage Hidden"));
    }

    [Fact]
    public async Task APreviewScreenIsMarkedInEveryList_AndAReadyOneHasNoSuchField()
    {
        var installed = await InstalledAsync([typeof(ScreenStageFacts).Assembly]);
        Assert.True(Assert.Single(installed, static t => t.Id == PreviewId).Preview);
        var ready = Assert.Single(installed, static t => t.Id == ReadyId);
        Assert.False(ready.Preview);
        Assert.DoesNotContain("preview", JsonSerializer.Serialize(ready, CatalogContractsJson.Default.AppTile), StringComparison.Ordinal);

        var shell = await ShellFallbackAsync();
        Assert.True(Assert.Single(shell, static t => t.GetProperty("id").GetString() == PreviewId).GetProperty("preview").GetBoolean());
        Assert.False(Assert.Single(shell, static t => t.GetProperty("id").GetString() == ReadyId).TryGetProperty("preview", out _));

        Assert.Equal("Preview", (await CommandCenterRowsAsync("Stage Preview"))[$"row:app-{PreviewId}"]);
        Assert.Equal("Testing", (await CommandCenterRowsAsync("Stage Ready"))[$"row:app-{ReadyId}"]);
    }

    [Fact]
    public async Task AStoredAppKeepsItsPreviewMark()
    {
        var tiles = await InstalledAsync([], stored: new StoredApps("stored-preview") { Preview = true });

        Assert.True(Assert.Single(tiles, static t => t.Id == "stored-preview").Preview);
    }

    [Fact]
    public async Task OnADefaultDeviceConfigurationTheThreeListsHoldTheSameApps()
    {
        var configuration = new ConfigurationManager { [IntoChatOSNames.HomeKey] = Path.Combine(Path.GetTempPath(), "intochat-stage-facts") };
        OsTopologyDefaults.ApplyTopologyDefaults(configuration);
        var modules = RuntimeModules.All.Where(d => SoftwareConfiguration.IsEnabled(configuration, d.Id)).ToArray();
        var services = new ServiceCollection();
        foreach (var module in modules) { module.ConfigureServicesAction?.Invoke(services, configuration); }
        await using var provider = services.AddSingleton<IConfiguration>(configuration).BuildServiceProvider();
        var visibility = provider.GetRequiredService<IAppVisibility>();

        // The test screens above are registered in this process too, so their assembly belongs to the device here.
        Assembly[] assemblies = [.. new ModuleInventory(modules).ModuleAssemblies(), typeof(ScreenStageFacts).Assembly];
        var installed = (await InstalledAsync(assemblies, configuration)).Select(static t => t.Id).ToArray();
        var shell = (await ShellFallbackAsync(visibility)).Select(static t => t.GetProperty("id").GetString()!).ToArray();
        var commandCenter = await CommandCenterAsync(visibility);

        Assert.Contains("calculator", installed);
        Assert.Contains("gridcraft", installed);
        Assert.DoesNotContain("usage", installed);
        Assert.Equal(installed, shell);
        // Command Center leaves itself out and opens Settings from a row of its own.
        Assert.Equal(installed.Where(static id => id is not ("console" or "settings")), commandCenter);
    }

    [Fact]
    public async Task AGuestGetsNoDeveloperAppFromTheShellFallback()
    {
        ScreenPackageRegistry.Register(typeof(DeveloperScreen), static () => SoftwareAppPackage.FromScreen<DeveloperScreen>("stage-developer", "1.0.0"));

        Assert.Contains(await ShellFallbackAsync(), static t => t.GetProperty("id").GetString() == "stage-developer");
        Assert.DoesNotContain(
            await ShellFallbackAsync(caller: TestCallers.Guest()), static t => t.GetProperty("id").GetString() == "stage-developer");
    }

    // The folded list had an entry for the vault. It is gone because every way to a tile refuses the name.
    [Fact]
    public async Task NoTileCanCarryTheIdVault()
    {
        Assert.DoesNotContain("vault", AppVisibilityPolicy.FoldedApps);
        ScreenPackageRegistry.Register(typeof(VaultScreen), static () => SoftwareAppPackage.FromScreen<VaultScreen>("vault", "1.0.0"));
        ScreenPackageRegistry.RegisterTile("Vault", static () => new AppTile("Vault", "Vault", null, "Security", null, default, "compiled"));

        var installed = await InstalledAsync([typeof(ScreenStageFacts).Assembly], stored: new StoredApps("stored-app", "vault"));

        Assert.Contains("stored-app", installed.Select(static t => t.Id));
        Assert.DoesNotContain("vault", installed.Select(static t => t.Id), StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("vault", (await ShellFallbackAsync()).Select(static t => t.GetProperty("id").GetString()), StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("row:app-vault", await CommandCenterRowsAsync("vault"));
    }

    // A brain may still hold the Friends app that was shipped once, so unlike the vault it stays folded.
    [Fact]
    public async Task AStoredFriendsAppStaysFolded()
    {
        var installed = (await InstalledAsync([], stored: new StoredApps("stored-app", "friends"))).Select(static t => t.Id).ToArray();

        Assert.Contains("stored-app", installed);
        Assert.DoesNotContain("friends", installed);
    }

    [Theory]
    [InlineData("gallery")]
    [InlineData("uikit")]
    public void GalleryIsNoDeveloperApp(string id)
    {
        var policy = new AppVisibilityPolicy(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [AppVisibilityPolicy.DeveloperModeKey] = "false" }).Build());

        Assert.True(policy.Visible(id, "Creative", TestCallers.Owner(), "owner"));
        Assert.False(policy.Visible("devui", "Creative", TestCallers.Owner(), "owner"));
    }

    [Fact]
    public async Task AScreenWithoutATitleIsNamedTheSameWayInEveryList()
    {
        ScreenPackageRegistry.Register(typeof(UntitledScreen), static () =>
        {
            var package = SoftwareAppPackage.FromScreen<UntitledScreen>(UntitledId, "1.0.0");
            return package with { Manifest = package.Manifest with { Title = string.Empty } };
        });

        Assert.Equal("Stage Un Titled", Assert.Single(await InstalledAsync([typeof(ScreenStageFacts).Assembly]), static t => t.Id == UntitledId).Title);
        Assert.Equal("Stage Un Titled", Assert.Single(await ShellFallbackAsync(), static t => t.GetProperty("id").GetString() == UntitledId).GetProperty("title").GetString());
    }

    private static async Task<AppTile[]> InstalledAsync(Assembly[] modules, IConfiguration? configuration = null, StoredApps? stored = null)
        => await new InstalledAppCatalog(
            new NeuronId(Brain, "apps.installed", IInstalledApps.DefaultKey), NullLogger<InstalledAppCatalog>.Instance,
            new FeatureCatalog(modules), stored, stored, configuration).List();

    private static async Task<JsonElement[]> ShellFallbackAsync(IAppVisibility? visibility = null, Caller? caller = null)
    {
        var result = await WorkspaceProjectionEndpoints.ReadDesktopProjection(
            new UnreachableBrain(), Brain.Value, Ct, caller ?? TestCallers.Owner(), visibility: visibility ?? new AppVisibilityPolicy());
        var http = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
        using var body = new MemoryStream();
        http.Response.Body = body;
        await result.ExecuteAsync(http);
        using var json = JsonDocument.Parse(body.ToArray());
        return [.. json.RootElement.GetProperty("tiles").EnumerateArray().Select(static t => t.Clone())];
    }

    private static async Task<string[]> CommandCenterAsync(IAppVisibility visibility)
    {
        var screen = new CommandCenterScreen(visibility);
        await screen.OnActivateAsync(Ct);
        return [.. screen.Entries.Select(static e => e.Key).Where(static k => k.StartsWith("row:app-", StringComparison.Ordinal) && k != "row:app-settings")
            .Select(static k => k["row:app-".Length..])];
    }

    // The rows a person sees for a search, as key and subtitle.
    private static async Task<Dictionary<string, string>> CommandCenterRowsAsync(string query)
    {
        var screen = new CommandCenterScreen(new AppVisibilityPolicy());
        await screen.OnActivateAsync(Ct);
        await screen.OnSearch(new CommandCenterSearch(query));
        var view = (await screen.Read())!.View;
        return Items(view).ToDictionary(static i => i.Key, static i => i.Subtitle);
    }

    private static IEnumerable<(string Key, string Subtitle)> Items(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Array) { return node.EnumerateArray().SelectMany(Items); }
        if (node.ValueKind != JsonValueKind.Object) { return []; }
        var own = node.TryGetProperty("key", out var key) && node.TryGetProperty("subtitle", out var subtitle)
            ? [(key.GetString()!, subtitle.GetString()!)]
            : Array.Empty<(string, string)>();
        return own.Concat(node.EnumerateObject().SelectMany(static p => Items(p.Value)));
    }

    [Screen("app.stage-hidden", Title = "Stage Hidden", Category = "Testing", Stage = ScreenStage.Hidden)]
    private sealed class HiddenScreen;

    [Screen("app.stage-preview", Title = "Stage Preview", Category = "Testing", Stage = ScreenStage.Preview)]
    private sealed class PreviewScreen;

    [Screen("app.stage-ready", Title = "Stage Ready", Category = "Testing")]
    private sealed class ReadyScreen;

    [Screen("app.stage-developer", Title = "Stage Developer", Category = "Developer")]
    private sealed class DeveloperScreen;

    [Screen("app.vault", Title = "Vault", Category = "Security")]
    private sealed class VaultScreen;

    [Screen("app.stage-un_titled", Category = "Testing")]
    private sealed class UntitledScreen;

    private sealed class UnreachableBrain : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => throw new TimeoutException($"{id} does not answer.");
    }

    // A brain that holds apps saved earlier, as the kernel's observer and proxies show them.
    private sealed class StoredApps(params string[] names) : INeuronProxies, IBrainObserver
    {
        public bool Preview { get; init; }

        public T Get<T>(NeuronId id) where T : class => throw new NotSupportedException($"{typeof(T).Name} {id}");

        public T Get<T>(string key) where T : class
        {
            var app = DispatchProxy.Create<IApp, StoredApp>();
            var name = names.Single(n => key == AppRef.Of(Brain, n).Key);
            ((StoredApp)app).Snapshot = new AppSnapshot(
                name, new SoftwareScreenSpec(name, string.Empty, [], [], [], Preview: Preview), string.Empty, [], [], [], "1.0.0", AppStatus.Live, [], []);
            return (T)app;
        }

        public async IAsyncEnumerable<BrainInstance> Instances<T>([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken) where T : class
        {
            await Task.CompletedTask;
            foreach (var name in names) { yield return new BrainInstance(typeof(T).FullName!, AppRef.Of(Brain, name).Key, DateTimeOffset.UnixEpoch, null); }
        }

        public IAsyncEnumerable<BrainInstance> Instances(string? type, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BrainType[]> Types(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string[]> Brains(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ObservedWire[]> Wires(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public IAsyncEnumerable<SignalDelivery> Deliveries(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private class StoredApp : DispatchProxy
    {
        public AppSnapshot? Snapshot { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.Name == nameof(IApp.Read) ? Task.FromResult(Snapshot!) : throw new NotSupportedException(targetMethod?.Name);
    }
}
