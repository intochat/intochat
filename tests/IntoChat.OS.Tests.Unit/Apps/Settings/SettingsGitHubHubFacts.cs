using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.Units;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Apps.Settings.Sections;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Contracts.Connections;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Tools;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Apps.Tests.Unit.Settings;

[Neuron(IConnectionCatalog.TypeName)]
public sealed class FakeSettingsConnectionCatalog : Neuron, IConnectionCatalog
{
    public static CatalogRow[] Rows { get; set; } = [];
    public static ConnectorOfferRow[] Offers { get; set; } = [];
    public static void Reset() { Rows = []; Offers = []; }
    public Task Subscribed() => Task.CompletedTask;
    public Task<ConnectionCatalog> Read() => Task.FromResult(new ConnectionCatalog { Rows = Rows, Revision = 1 });
    public Task<ConnectionsView> Project()
        => Task.FromResult(new ConnectionsView(
            [.. Rows.Select(row => new ConnectionRow(
                row.Key, row.ConnectorId, row.ConnectionId, row.DisplayName ?? row.ConnectorId,
                row.Endpoint ?? row.Account, row.Status, null, row.ToolCount,
                string.Equals(row.ConnectorId, "mcp", StringComparison.Ordinal) ? ConnectionKind.ToolServer : ConnectionKind.Account,
                [], row.LastProbedAt))],
            Offers));
}

[Neuron("github")]
public sealed class FakeGitHubConnectionNeuron : Neuron, IConnection, IConnectionInbound
{
    public static OAuthGrant? LastGrant { get; set; }
    public static ConnectionStatus CurrentStatus { get; set; } = ConnectionStatus.Disconnected;
    public static string? CurrentAccount { get; set; }
    public static int ProbeCount { get; set; }
    public static int DisconnectCount { get; set; }
    public static Exception? ThrowOnConnect { get; set; }

    public static void Reset()
    {
        LastGrant = null;
        CurrentStatus = ConnectionStatus.Disconnected;
        CurrentAccount = null;
        ProbeCount = 0;
        DisconnectCount = 0;
        ThrowOnConnect = null;
    }

    Task<ConnectionView> IConnection.Read()
        => Task.FromResult(new ConnectionView("github", Id.Key.Split('/').Last(), "pat", CurrentStatus, CurrentAccount, null, DateTimeOffset.UtcNow, null));
    public async Task<ConnectionView> Connect(string authMethodId, string value) { if (ThrowOnConnect is not null) { throw ThrowOnConnect; } CurrentStatus = ConnectionStatus.Connected; await AnnounceAsync(); return await ((IConnection)this).Read(); }
    public Task<ConnectionView> Probe() { ProbeCount++; return ((IConnection)this).Read(); }
    public Task Disconnect() { DisconnectCount++; CurrentStatus = ConnectionStatus.Disconnected; return Task.CompletedTask; }
    public Task<ConnectionView> Adopt(string authMethodId, string? account) => ((IConnection)this).Read();
    public Task<Dictionary<string, SealedSecret>> ExportFor(string brainId) => Task.FromResult(new Dictionary<string, SealedSecret>());
    public Task<ConnectionView> Import(string authMethodId, string? account, Dictionary<string, SealedSecret> secrets, ConnectionStatus status, string? detail) => ((IConnection)this).Read();
    public Task ShareInto(string brainId, string app) => Task.CompletedTask;
    public Task<bool> IsSharedInto(string brainId, string app) => Task.FromResult(false);
    public Task UnshareFrom(string brainId, string app) => Task.CompletedTask;
    public Task ShareWith(string principalId) => Task.CompletedTask;
    public Task<bool> IsSharedWith(string principalId) => Task.FromResult(false);
    public Task UnshareWith(string principalId) => Task.CompletedTask;
    public async Task<ConnectionView> AcceptGrant(OAuthGrant grant) { if (ThrowOnConnect is not null) { throw ThrowOnConnect; } LastGrant = grant; CurrentStatus = ConnectionStatus.Connected; CurrentAccount = grant.Target; await AnnounceAsync(); return await ((IConnection)this).Read(); }

    private async Task AnnounceAsync()
    {
        var name = Id.Key.Split('/').Last();
        var catalog = Context.Get<IConnectionCatalog>(IConnectionCatalog.Id(Id.Brain.Value));
        await catalog.Subscribed();
        await Publish(new ConnectionConnected("github", name, "pat", CurrentAccount, DateTimeOffset.UtcNow));
        await Publish(new ConnectionDescribed("github", name, $"GitHub · {name}", null, 0));
    }
}

[Neuron("mcp")]
public sealed class FakeBearerMcpConnectionNeuron : Neuron, IConnection, IMcpToolConnection
{
    public static string? LastConnectedKey { get; private set; }
    public static string? LastAuthMethodId { get; private set; }
    public static string? LastConnectPayload { get; private set; }
    public static int ProbeCount { get; private set; }
    public static bool Connected { get; private set; }
    public static string CurrentUrl { get; private set; } = string.Empty;
    public static string CurrentTitle { get; private set; } = string.Empty;

    public static void Reset()
    {
        LastConnectedKey = null;
        LastAuthMethodId = null;
        LastConnectPayload = null;
        ProbeCount = 0;
        Connected = false;
        CurrentUrl = string.Empty;
        CurrentTitle = string.Empty;
    }

    Task<ConnectionView> IConnection.Read()
        => Task.FromResult(new ConnectionView("mcp", Id.Key.Split('/').Last(), LastAuthMethodId ?? "bearer-token", Connected ? ConnectionStatus.Connected : ConnectionStatus.Disconnected, CurrentUrl, null, DateTimeOffset.UtcNow, null));
    public async Task<ConnectionView> Connect(string authMethodId, string value)
    {
        LastConnectedKey = Id.Key;
        LastAuthMethodId = authMethodId;
        LastConnectPayload = value;
        Connected = true;
        using var doc = JsonDocument.Parse(value);
        if (doc.RootElement.TryGetProperty("url", out var urlProp)) { CurrentUrl = urlProp.GetString() ?? ""; }
        if (doc.RootElement.TryGetProperty("title", out var titleProp)) { CurrentTitle = titleProp.GetString() ?? ""; }
        await AnnounceAsync();
        return await ((IConnection)this).Read();
    }
    public Task<ConnectionView> Probe() { ProbeCount++; return ((IConnection)this).Read(); }
    public Task Disconnect() { Connected = false; return Task.CompletedTask; }
    public Task<ConnectionView> Adopt(string authMethodId, string? account) => ((IConnection)this).Read();
    public Task<Dictionary<string, SealedSecret>> ExportFor(string brainId) => Task.FromResult(new Dictionary<string, SealedSecret>());
    public Task<ConnectionView> Import(string authMethodId, string? account, Dictionary<string, SealedSecret> secrets, ConnectionStatus status, string? detail) => ((IConnection)this).Read();
    public Task ShareInto(string brainId, string app) => Task.CompletedTask;
    public Task<bool> IsSharedInto(string brainId, string app) => Task.FromResult(false);
    public Task UnshareFrom(string brainId, string app) => Task.CompletedTask;
    public Task ShareWith(string principalId) => Task.CompletedTask;
    public Task<bool> IsSharedWith(string principalId) => Task.FromResult(false);
    public Task UnshareWith(string principalId) => Task.CompletedTask;
    public async Task<McpServerState> ConnectServer(McpConnectionConfig config, CancellationToken ct = default)
    {
        LastConnectedKey = Id.Key;
        CurrentUrl = config.Url;
        CurrentTitle = config.Title ?? "";
        Connected = true;
        await AnnounceAsync();
        return await ReadState(ct);
    }
    public Task<McpServerState> Configure(McpConnectionConfig config, CancellationToken ct = default) => ConnectServer(config, ct);
    public Task DisconnectServer(CancellationToken ct = default) { Connected = false; return Task.CompletedTask; }
    public Task<McpServerState> ReadState(CancellationToken ct = default) => Task.FromResult(new McpServerState(CurrentTitle, CurrentUrl, Connected, Connected ? [new ToolDescriptor("crm_list", "List", "List records", "{}", true)] : [], null, DateTimeOffset.UtcNow));
    public Task<IReadOnlyList<string>> List() => Task.FromResult<IReadOnlyList<string>>([]);
    public Task<ToolSet> Tools(CancellationToken ct = default) => Task.FromResult(new ToolSet(CurrentTitle, []));
    public Task<IReadOnlyList<ToolDescriptor>> Search(string query, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ToolDescriptor>>([]);
    public Task<bool> Validate(string tool, JsonElement args, CancellationToken ct = default) => Task.FromResult(true);
    public Task<JsonElement> Run(string tool, JsonElement args, CancellationToken ct = default) => Task.FromResult(JsonDocument.Parse("{}").RootElement.Clone());
    public Task<ToolResult> Run(string tool, string arguments, CancellationToken ct = default) => Task.FromResult(new ToolResult(false, "{}", []));

    private async Task AnnounceAsync()
    {
        var name = Id.Key.Split('/').Last();
        var catalog = Context.Get<IConnectionCatalog>(IConnectionCatalog.Id(Id.Brain.Value));
        await catalog.Subscribed();
        await Publish(new ConnectionConnected("mcp", name, LastAuthMethodId ?? "bearer-token", CurrentUrl, DateTimeOffset.UtcNow));
        await Publish(new ConnectionDescribed("mcp", name, CurrentTitle, CurrentUrl, 1));
    }
}

[CollectionDefinition(nameof(SettingsGitHubHubFacts), DisableParallelization = true)]
public sealed class SettingsGitHubHubCollection;

[Collection(nameof(SettingsGitHubHubFacts))]
public sealed class SettingsGitHubHubFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ConnectorOfferRow Offer(string id, string name, ConnectionStatus? status)
        => new(id, name, null, true, [new AuthMethodRow("oauth", "Sign in", "oauth", true, null)], status is null ? null : "primary", status);

    [Fact]
    public async Task ConnectionsHub_RendersLiveCatalogRows_WithoutAHandMadeWebhook_AndProbeDisconnectActions()
    {
        FakeSettingsConnectionCatalog.Reset();
        FakeGitHubConnectionNeuron.Reset();
        FakeGitHubConnectionNeuron.CurrentStatus = ConnectionStatus.Connected;
        FakeGitHubConnectionNeuron.CurrentAccount = "intochat/os";
        FakeSettingsConnectionCatalog.Rows =
        [
            new CatalogRow(ConnectionKeys.For("local", "github", "main"), "github", "main", ConnectionStatus.Connected, "intochat/os", DateTimeOffset.UtcNow),
            new CatalogRow(ConnectionKeys.For("local", "google-drive", "primary"), "google-drive", "primary", ConnectionStatus.Expired, "ada@example.com", DateTimeOffset.UtcNow),
            new CatalogRow(ConnectionKeys.For("local", "mcp", "muncly-crm"), "mcp", "muncly-crm", ConnectionStatus.Connected, "https://mcpdemo-crm.munc.ly/api/mcp", DateTimeOffset.UtcNow),
        ];
        FakeSettingsConnectionCatalog.Offers =
        [
            Offer("google-drive", "Google Drive", ConnectionStatus.Expired),
            Offer("gmail", "Gmail", null),
            Offer("salesforce", "Salesforce", null),
        ];

        var connectors = (IReadOnlyList<ConnectorDefinition>)
        [
            new ConnectorDefinition("github", "GitHub", ["device-flow", "oauth", "pat"], []),
            new ConnectorDefinition("muncly", "Muncly CRM", ["bearer-token"], []),
            new ConnectorDefinition("google-drive", "Google Drive", ["oauth"], []),
            new ConnectorDefinition("gmail", "Gmail", ["oauth"], []),
            new ConnectorDefinition("salesforce", "Salesforce", ["oauth"], []),
        ];

        await using var sp = new ServiceCollection().AddSingleton(connectors).BuildServiceProvider();

        try
        {
            var brain = new BrainId("local");
            using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", brain));
            await using var os = TestOS.Local(o => o.Services = sp)
                .RegisterCatalog()
                .RegisterSettingsSubScreens()
                .Register<FakeSettingsConnectionCatalog>()
                .Register<FakeGitHubConnectionNeuron>();

            var settings = await os.Install<SettingsApp>();
            await settings.App.NavigateToAsync(new SettingsNavArgs("connections"), transition: ViewTransition.SharedAxisX, cancellationToken: Ct);
            await os.Idle();

            Assert.Equal("connections", settings.App.State.Section);
            Assert.Equal(ViewTransition.SharedAxisX, settings.App.ActiveTransition);

            var wire = await settings.ReadChildJsonAsync("connections", brain);
            Assert.Contains("intochat/os", wire, StringComparison.Ordinal);
            Assert.Contains("ada@example.com", wire, StringComparison.Ordinal);
            // The brain registers its own hook (POST /hooks/github/{hook}); there is no webhook URL to copy by hand.
            Assert.DoesNotContain("/integrations/github/webhook", wire, StringComparison.Ordinal);
            Assert.DoesNotContain("settings:github:copy-webhook-url", wire, StringComparison.Ordinal);
            Assert.DoesNotContain("localhost:5000", wire, StringComparison.Ordinal);
            Assert.Contains("conn:probe:github:main", wire, StringComparison.Ordinal);
            Assert.Contains("conn:disconnect:github:main", wire, StringComparison.Ordinal);
            Assert.Contains("conn:oauth:google-drive", wire, StringComparison.Ordinal);
            Assert.Contains("conn:oauth:gmail", wire, StringComparison.Ordinal);
            Assert.Contains("conn:oauth:salesforce", wire, StringComparison.Ordinal);

            await settings.App.McpRemove(new SettingsMcpRemove("muncly-crm"));
            await os.Idle();
            var afterRemove = await settings.ReadChildJsonAsync("connections", brain);
            Assert.DoesNotContain("conn:disconnect:mcp:muncly-crm", afterRemove, StringComparison.Ordinal);

            await settings.App.ProbeConnection(new SettingsProbeConnection("github", "main"));
            await os.Idle();
            Assert.Equal(1, FakeGitHubConnectionNeuron.ProbeCount);

            await settings.App.DisconnectConnection(new SettingsDisconnectConnection("github", "main"));
            await os.Idle();
            Assert.Equal(1, FakeGitHubConnectionNeuron.DisconnectCount);

            var dirty = new SettingsAppState().MarkUnsavedChanges();
            Assert.True(dirty.CanDepart().Broken);
            Assert.False(dirty.CanDepart(force: true).Broken);
        }
        finally
        {
            FakeSettingsConnectionCatalog.Reset();
            FakeGitHubConnectionNeuron.Reset();
        }
    }

    [Fact]
    public async Task GitHubPatFormSubmission_SealsPatWithoutLeakingRawSecrets()
    {
        FakeGitHubConnectionNeuron.Reset();
        var pat = "github_pat_" + new string('a', 32);
        var patRef = SecretReferences.For("local", "app.settings/default/github-pat/PersonalAccessToken", "Personal access token", isSet: true).Reference;
        var vault = new ReferenceSecretVaultPort();
        vault.SetSecret(patRef, pat);
        TestOS? osRef = null;
        await using var sp = BuildVaultBinderServices(vault, () => osRef!);

        try
        {
            var brain = new BrainId("local");
            await using var os = TestOS.Local(o => o.Services = sp)
                .RegisterCatalog()
                .RegisterSettingsSubScreens()
                .Register<FakeGitHubConnectionNeuron>();
            osRef = os;
            using var person = os.Edge.Enter(os.Edge.Person("local", "local", brain));

            var settings = await os.Install<SettingsApp>();
            await settings.App.NavigateToAsync(new SettingsNavArgs("connections"), cancellationToken: Ct);
            await os.Idle();

            var secretRefs = new Dictionary<string, string> { ["PersonalAccessToken"] = patRef };

            // 1. Raw secret in values is refused at FormControl gate
            var raw = await Assert.ThrowsAsync<ActivationRefusedException>(() => SubmitForm(settings, SettingsControls.GitHubPat, new Dictionary<string, string>
            {
                ["Repository"] = "intochat/os",
                ["PersonalAccessToken"] = pat,
            }));
            Assert.Equal(FormRefusals.SecretInValues, raw.Reason);
            Assert.Null(FakeGitHubConnectionNeuron.LastGrant);

            // 2. Invalid repository format refused by domain rule
            await SubmitForm(settings, SettingsControls.GitHubPat, new Dictionary<string, string> { ["Repository"] = "invalid-repo" }, secretRefs);
            Assert.NotNull(settings.App.LastRejection);
            Assert.Contains("invalid_github_repository", settings.App.LastRejection!.Rules);

            // 3. Valid "owner/repo" seals the PAT; the brain makes its own webhook secret
            await SubmitForm(settings, SettingsControls.GitHubPat, new Dictionary<string, string> { ["Repository"] = "intochat/os", ["ConnectionSlug"] = "main" }, secretRefs);

            Assert.NotNull(FakeGitHubConnectionNeuron.LastGrant);
            Assert.Equal("pat", FakeGitHubConnectionNeuron.LastGrant!.AuthMethodId);
            Assert.Equal("intochat/os", FakeGitHubConnectionNeuron.LastGrant.Target);
            Assert.Equal(pat, FakeGitHubConnectionNeuron.LastGrant.AccessToken);
            Assert.DoesNotContain("webhookSecret", FakeGitHubConnectionNeuron.LastGrant.Response, StringComparison.Ordinal);

            var childJson = await settings.ReadChildJsonAsync("connections", brain);
            Assert.DoesNotContain(pat, childJson, StringComparison.Ordinal);
            Assert.DoesNotContain(pat, JsonSerializer.Serialize(settings.App.State), StringComparison.Ordinal);
        }
        finally
        {
            FakeGitHubConnectionNeuron.Reset();
        }
    }

    [Fact]
    public async Task MunclyAndAuthenticatedMcpForms_SealBearerTokenAndConnectViaIConnection()
    {
        FakeBearerMcpConnectionNeuron.Reset();
        var munclyToken = "crm_test_" + new string('m', 16);
        var customToken = "mcp_test_" + new string('c', 16);
        var munclyRef = SecretReferences.For("local", "app.settings/default/muncly-connect/BearerToken", "MCP Bearer Token", isSet: true).Reference;
        var customRef = SecretReferences.For("local", "app.settings/default/mcp-add/token", "Bearer token", isSet: true).Reference;
        var vault = new ReferenceSecretVaultPort();
        vault.SetSecret(munclyRef, munclyToken);
        vault.SetSecret(customRef, customToken);
        TestOS? osRef = null;
        await using var sp = BuildVaultBinderServices(vault, () => osRef!);

        try
        {
            var brain = new BrainId("local");
            await using var os = TestOS.Local(o => o.Services = sp)
                .RegisterCatalog()
                .RegisterSettingsSubScreens()
                .Register<FakeBearerMcpConnectionNeuron>();
            osRef = os;
            using var person = os.Edge.Enter(os.Edge.Person("local", "local", brain));

            var settings = await os.Install<SettingsApp>();
            await settings.App.NavigateToAsync(new SettingsNavArgs("connections"), cancellationToken: Ct);
            await os.Idle();

            await SubmitForm(
                settings,
                SettingsControls.MunclyConnect,
                new Dictionary<string, string> { ["Url"] = "https://mcpdemo-crm.munc.ly" },
                new Dictionary<string, string> { ["BearerToken"] = munclyRef });

            Assert.Equal("connection/mcp/muncly-crm", FakeBearerMcpConnectionNeuron.LastConnectedKey);
            Assert.Equal("bearer-token", FakeBearerMcpConnectionNeuron.LastAuthMethodId);
            Assert.Contains(munclyToken, FakeBearerMcpConnectionNeuron.LastConnectPayload!, StringComparison.Ordinal);
            Assert.Contains("https://mcpdemo-crm.munc.ly/api/mcp", FakeBearerMcpConnectionNeuron.LastConnectPayload!, StringComparison.Ordinal);

            await SubmitForm(
                settings,
                SettingsControls.McpAddForm,
                new Dictionary<string, string> { ["name"] = "corp-mcp", ["url"] = "https://mcp.corp.example/api" },
                new Dictionary<string, string> { ["token"] = customRef });

            Assert.Equal("connection/mcp/corp-mcp", FakeBearerMcpConnectionNeuron.LastConnectedKey);
            Assert.Equal("bearer-token", FakeBearerMcpConnectionNeuron.LastAuthMethodId);
            Assert.Contains(customToken, FakeBearerMcpConnectionNeuron.LastConnectPayload!, StringComparison.Ordinal);

            var childJson = await settings.ReadChildJsonAsync("connections", brain);
            foreach (var secret in new[] { munclyToken, customToken })
            {
                Assert.DoesNotContain(secret, childJson, StringComparison.Ordinal);
            }
        }
        finally
        {
            FakeBearerMcpConnectionNeuron.Reset();
        }
    }

    [Fact]
    public async Task GitHubPatFormSubmission_FailsClosedOnVaultUnsealFailureAndConnectFailure()
    {
        FakeGitHubConnectionNeuron.Reset();
        var pat = "github_pat_" + new string('b', 32);
        var patRef = SecretReferences.For("local", "app.settings/default/github-pat/PersonalAccessToken", "Personal access token", isSet: true).Reference;
        var vault = new ReferenceSecretVaultPort();
        TestOS? osRef = null;
        await using var sp = BuildVaultBinderServices(vault, () => osRef!);

        try
        {
            var brain = new BrainId("local");
            await using var os = TestOS.Local(o => o.Services = sp)
                .RegisterCatalog()
                .RegisterSettingsSubScreens()
                .Register<FakeGitHubConnectionNeuron>();
            osRef = os;
            using var person = os.Edge.Enter(os.Edge.Person("local", "local", brain));

            var settings = await os.Install<SettingsApp>();
            await settings.App.NavigateToAsync(new SettingsNavArgs("connections"), cancellationToken: Ct);
            await os.Idle();

            // 1. An unopenable PAT ref fails closed: the secret:// reference is never passed on as a token, and the row is Failing.
            await SubmitForm(
                settings,
                SettingsControls.GitHubPat,
                new Dictionary<string, string> { ["Repository"] = "intochat/os", ["ConnectionSlug"] = "main" },
                new Dictionary<string, string> { ["PersonalAccessToken"] = patRef });

            Assert.Null(FakeGitHubConnectionNeuron.LastGrant);
            var patFail = await settings.ReadChildJsonAsync("connections", brain);
            Assert.Contains("Secret reference could not be opened", patFail, StringComparison.Ordinal);
            Assert.DoesNotContain(patRef, patFail, StringComparison.Ordinal);
            Assert.Contains("could not be opened", settings.App.State.Status, StringComparison.OrdinalIgnoreCase);

            // 2. A valid PAT whose AcceptGrant and Connect both fail is Failing, never Connected, and the parent says why.
            vault.SetSecret(patRef, pat);
            FakeGitHubConnectionNeuron.ThrowOnConnect = new InvalidOperationException("Bad credentials");
            await SubmitForm(
                settings,
                SettingsControls.GitHubPat,
                new Dictionary<string, string> { ["Repository"] = "intochat/os", ["ConnectionSlug"] = "main" },
                new Dictionary<string, string> { ["PersonalAccessToken"] = patRef });

            var connectFail = await settings.ReadChildJsonAsync("connections", brain);
            Assert.Contains("Bad credentials", connectFail, StringComparison.Ordinal);
            Assert.DoesNotContain(pat, connectFail, StringComparison.Ordinal);
            Assert.Contains("Bad credentials", settings.App.State.Status, StringComparison.Ordinal);
        }
        finally
        {
            FakeGitHubConnectionNeuron.Reset();
        }
    }

    [Fact]
    public async Task ManagedConnectionForms_AreDrawnDisabledAndRefused()
    {
        FakeGitHubConnectionNeuron.Reset();
        FakeBearerMcpConnectionNeuron.Reset();
        try
        {
            var brain = new BrainId("local");
            await using var os = TestOS.Local()
                .RegisterCatalog()
                .RegisterSettingsSubScreens()
                .Register<FakeGitHubConnectionNeuron>()
                .Register<FakeBearerMcpConnectionNeuron>();
            using var person = os.Edge.Enter(os.Edge.Person("local", "local", brain));

            var settings = await os.Install<SettingsApp>();
            await settings.Request("set-variable", new SettingsSetVariable(
                SettingsControls.ManagedVariable,
                $"{SettingsControls.McpAddForm},{SettingsControls.GitHubPat},{SettingsControls.MunclyConnect}"));
            await settings.App.NavigateToAsync(new SettingsNavArgs("connections"), cancellationToken: Ct);
            await os.Idle();

            var view = await settings.ReadChildViewAsync("connections", brain);
            foreach (var form in new[] { SettingsControls.McpAddForm, SettingsControls.GitHubPat, SettingsControls.MunclyConnect })
            {
                Assert.False(FormIsEnabled(view.View, form), $"{form} is drawn enabled although SETTINGS_MANAGED lists it.");
                var refused = await Assert.ThrowsAsync<ActivationRefusedException>(() => SubmitForm(
                    settings,
                    form,
                    new Dictionary<string, string> { ["Repository"] = "intochat/os", ["Url"] = "https://mcpdemo-crm.munc.ly", ["name"] = "docs", ["url"] = "https://example.org/mcp" }));
                Assert.Equal(ControlProps.Disabled, refused.Reason);
            }

            Assert.Null(FakeGitHubConnectionNeuron.LastGrant);
            Assert.Null(FakeBearerMcpConnectionNeuron.LastConnectedKey);

            // The operation an agent calls is refused by the child too, and the refusal reaches the caller of app.settings.
            await settings.Request("mcp-add", new SettingsMcpAdd("docs", "https://example.org/mcp"));
            Assert.NotNull(settings.App.LastRejection);
            Assert.Contains("settings_managed", settings.App.LastRejection!.Rules);
        }
        finally
        {
            FakeGitHubConnectionNeuron.Reset();
            FakeBearerMcpConnectionNeuron.Reset();
        }
    }

    [Fact]
    public async Task SubScreenRejections_ShowTheBannerAndReachTheOperationCaller()
    {
        var brain = new BrainId("local");
        await using var os = TestOS.Local().RegisterCatalog().RegisterSettingsSubScreens();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", brain));

        var settings = await os.Install<SettingsApp>();
        await settings.App.NavigateToAsync(new SettingsNavArgs("connections"), cancellationToken: Ct);
        await os.Idle();

        // The MCP form inside the Connections sub-screen: a bad URL is refused there and shown as the Settings banner.
        await SubmitForm(settings, SettingsControls.McpAddForm, new Dictionary<string, string> { ["name"] = "docs", ["url"] = "not a url" });
        Assert.NotNull(settings.App.LastRejection);
        Assert.Equal("mcp-add", settings.App.LastRejection!.Operation);
        Assert.Contains("Invalid setting value", JsonSerializer.Serialize(settings.App.Render()), StringComparison.Ordinal);

        // The same refusal through the app.settings operation.
        await settings.Request("navigate", new SettingsNavigate("general"));
        Assert.Null(settings.App.LastRejection);
        await settings.Request("mcp-add", new SettingsMcpAdd("docs", "not a url"));
        Assert.NotNull(settings.App.LastRejection);
        Assert.Equal("mcp-add", settings.App.LastRejection!.Operation);

        // Devices is followed for outcomes like every other sub-screen: a pairing code it cannot parse reaches the status line.
        await settings.Request("navigate", new SettingsNavigate("general", "devices"));
        await settings.SendChildCommandAsync("devices", new SettingsPairDevice("https://intochat.io", "nope"), brain);
        Assert.NotEqual("Settings", settings.App.State.Status);
        Assert.Contains(settings.App.State.Status, await settings.ReadChildJsonAsync("devices", brain), StringComparison.Ordinal);
    }

    [Fact]
    public async Task McpServersTable_ShowsEveryServerAndRemovesOneFromItsRow()
    {
        FakeBearerMcpConnectionNeuron.Reset();
        try
        {
            var brain = new BrainId("local");
            await using var os = TestOS.Local()
                .RegisterCatalog()
                .RegisterConnectionCatalog()
                .RegisterSettingsSubScreens()
                .Register<FakeBearerMcpConnectionNeuron>();
            using var person = os.Edge.Enter(os.Edge.Person("local", "local", brain));

            var settings = await os.Install<SettingsApp>();
            await settings.App.NavigateToAsync(new SettingsNavArgs("connections"), cancellationToken: Ct);
            await os.Idle();

            var empty = await settings.ReadChildJsonAsync("connections", brain);
            Assert.Contains("Tool servers", empty, StringComparison.Ordinal);
            Assert.Contains("No MCP servers configured yet.", empty, StringComparison.Ordinal);

            await SubmitForm(settings, SettingsControls.McpAddForm, new Dictionary<string, string> { ["name"] = "docs", ["url"] = "https://example.org/mcp" });

            Assert.Equal("connection/mcp/docs", FakeBearerMcpConnectionNeuron.LastConnectedKey);
            Assert.Equal("https://example.org/mcp", FakeBearerMcpConnectionNeuron.CurrentUrl);

            // Clicking the row's Remove action reaches the Connections sub-screen and disconnects the server.
            await settings.SendChildCommandAsync("connections", new SettingsMcpRemove("docs"), brain);
            Assert.Contains("Disconnected MCP server 'docs'.", settings.App.State.Status, StringComparison.Ordinal);
        }
        finally
        {
            FakeBearerMcpConnectionNeuron.Reset();
        }
    }

    private static bool FormIsEnabled(JsonElement view, string key)
    {
        foreach (var node in Descendants(view))
        {
            if (node.TryGetProperty("refKind", out var kind) && kind.GetString() == "child"
                && node.TryGetProperty("neuronUri", out var uri) && uri.GetString()!.EndsWith("/" + key, StringComparison.Ordinal)
                && node.TryGetProperty("props", out var props) && props.ValueKind == JsonValueKind.Object)
            {
                return !props.TryGetProperty("isEnabled", out var enabled) || enabled.ValueKind != JsonValueKind.False;
            }
        }

        throw new InvalidOperationException($"The view draws no '{key}' control.");
    }

    private static IEnumerable<JsonElement> Descendants(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            yield return element;
            foreach (var property in element.EnumerateObject())
            {
                foreach (var child in Descendants(property.Value)) { yield return child; }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                foreach (var child in Descendants(item)) { yield return child; }
            }
        }
    }

    [Fact]
    public void InoAgentDefinition_ReferencesGitHubMcpTools_WithoutRetiredSynapseHint()
    {
        var def = ChatAssistantDefinition.For(new UserSettingsState("Ada", "dark", "qwen3.5:4b", []));
        Assert.Contains("GitHub MCP tools", def.Instructions, StringComparison.Ordinal);
        Assert.DoesNotContain("studio_create_issue_triage_synapse", def.Instructions, StringComparison.Ordinal);
    }

    [Fact]
    public void ConnectionsHubStates_PassAggregateExplorerPreviewWithZeroViolationsAndZeroMonospace()
    {
        var hubState = new ConnectionsSettingsState(Section: "connections", Rows:
        [
            new ConnectionRow("owner/connection/github/main", "github", "main", "GitHub · main", "intochat/os", ConnectionStatus.Connected, null, 0, ConnectionKind.Account, [], DateTimeOffset.UnixEpoch),
            new ConnectionRow("owner/connection/mcp/muncly-crm", "mcp", "muncly-crm", "Muncly CRM", "https://mcpdemo-crm.munc.ly/api/mcp", ConnectionStatus.Connected, null, 5, ConnectionKind.ToolServer, [], DateTimeOffset.UnixEpoch),
        ]);

        var node = AggregateExplorer<SettingsAppState>.PreviewNode<SettingsApp>(new SettingsAppState { Section = "connections", Connections = hubState });
        var wire = JsonSerializer.Serialize(node, RuntimeProtocol.OptionsFor(typeof(Node)));
        Assert.DoesNotContain("\"mono\":true", wire, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Accounts", wire, StringComparison.Ordinal);
        Assert.Contains("Connected \\u00B7 5 tools", wire, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GitHubDeviceFlow_StartAndComplete_RendersUserCodeExternalLinkAndConnects()
    {
        var flow = new FakeOAuthDeviceFlow();
        var connectors = (IReadOnlyList<ConnectorDefinition>)
        [
            new ConnectorDefinition("github", "GitHub", ["device", "oauth", "pat"], [])
            {
                DeviceMethods =
                [
                    new OAuthDeviceMethod("device", "https://github.com/login/device/code", "https://github.com/login/oauth/access_token", ["repo"], DefaultClientId: "test-client-id"),
                ],
            },
        ];
        await using var sp = new ServiceCollection()
            .AddSingleton<IOAuthDeviceFlow>(flow)
            .AddSingleton(connectors)
            .BuildServiceProvider();

        var brain = new BrainId("local");
        await using var os = TestOS.Local(o => o.Services = sp).RegisterCatalog().RegisterSettingsSubScreens();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", brain));

        var settings = await os.Install<SettingsApp>();
        await settings.App.NavigateToAsync(new SettingsNavArgs("connections"), cancellationToken: Ct);
        await os.Idle();

        await settings.App.StartDeviceFlow(new SettingsStartDeviceFlow("github", "main"));
        await os.Idle();

        Assert.Equal("device", flow.LastAuthMethodId);
        var startedWire = await settings.ReadChildJsonAsync("connections", brain);
        Assert.Contains("ABCD-1234", startedWire, StringComparison.Ordinal);
        Assert.Contains("https://github.com/login/device", startedWire, StringComparison.Ordinal);
        Assert.Contains("settings:github:device-flow-open", startedWire, StringComparison.Ordinal);
        Assert.Contains("settings:github:device-flow-complete", startedWire, StringComparison.Ordinal);

        await settings.App.CompleteDeviceFlow(new SettingsCompleteDeviceFlow("flow-gh-1"));
        await os.Idle();

        var completedWire = await settings.ReadChildJsonAsync("connections", brain);
        Assert.DoesNotContain("ABCD-1234", completedWire, StringComparison.Ordinal);
    }

    [Fact]
    public async Task McpAddWithConnectionSecretBinder_UsesCanonicalConnectionKeyWithoutEagerUnseal()
    {
        var binder = new RecordingConnectionSecretBinder();
        var throwingVault = new ReferenceSecretVaultPort { ThrowOnResolve = true };
        var tokenRef = SecretReferences.For("local", "app.settings/default/mcp-add/token", "Bearer token", isSet: true).Reference;
        await using var sp = new ServiceCollection()
            .AddSingleton<ISecretVaultPort>(throwingVault)
            .AddSingleton<IConnectionSecretBinder>(binder)
            .BuildServiceProvider();

        var brain = new BrainId("local");
        await using var os = TestOS.Local(o => o.Services = sp)
            .RegisterCatalog()
            .RegisterSettingsSubScreens()
            .Register<FakeBearerMcpConnectionNeuron>();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", brain));

        var settings = await os.Install<SettingsApp>();
        await settings.App.NavigateToAsync(new SettingsNavArgs("connections"), cancellationToken: Ct);
        await os.Idle();

        await SubmitForm(
            settings,
            SettingsControls.McpAddForm,
            new Dictionary<string, string> { ["name"] = "corp-mcp", ["url"] = "https://mcp.corp.example/api" },
            new Dictionary<string, string> { ["token"] = tokenRef });

        Assert.Equal(0, throwingVault.ResolveCalls);
        Assert.NotNull(binder.LastConnectionKey);
        var parsed = ConnectionKeys.Parse(binder.LastConnectionKey!);
        Assert.Equal("local", parsed.BrainId);
        Assert.Equal("mcp", parsed.ConnectorId);
        Assert.Equal("corp-mcp", parsed.ConnectionId);
        Assert.Equal(tokenRef, binder.LastSecretRef);
        Assert.Equal("bearer-token", binder.LastAuthMethodId);
    }

    private static ServiceProvider BuildVaultBinderServices(ISecretVaultPort vault, Func<TestOS> getOs)
        => new ServiceCollection()
            .AddSingleton<ISecretVaultPort>(vault)
            .AddSingleton<IConnectionSecretBinder>(sp =>
            {
                var neurons = new IntoChat.OS.Modules.Identity.AuthorityNeurons(
                    null!,
                    sp,
                    connectionOverride: key =>
                    {
                        var (b, connectorId, connId) = ConnectionKeys.Parse(key);
                        return getOs().Get<IConnection>(new NeuronId(new BrainId(b), connectorId, $"connection/{connectorId}/{connId}"));
                    },
                    connectionInboundOverride: key =>
                    {
                        var (b, connectorId, connId) = ConnectionKeys.Parse(key);
                        return getOs().Get<IConnectionInbound>(new NeuronId(new BrainId(b), connectorId, $"connection/{connectorId}/{connId}"));
                    });
                return new IntoChat.OS.Modules.Identity.Connections.ConnectionSecretBinder(neurons, vault, callers: getOs().Callers);
            })
            .BuildServiceProvider();

    private sealed class RecordingConnectionSecretBinder : IConnectionSecretBinder
    {
        public string? LastConnectionKey { get; private set; }
        public string? LastSecretRef { get; private set; }
        public string? LastAuthMethodId { get; private set; }

        public Task<ConnectionView> BindAsync(BrainId brain, string connectorId, string connectionKey, string authMethodId, string secretRef, Func<string, string>? formatValue = null, bool probe = true, CancellationToken ct = default)
        {
            LastConnectionKey = connectionKey;
            LastSecretRef = secretRef;
            LastAuthMethodId = authMethodId;
            return Task.FromResult(new ConnectionView(connectorId, ConnectionKeys.Parse(connectionKey).ConnectionId, authMethodId, ConnectionStatus.Connected, null, null, DateTimeOffset.UtcNow, null));
        }

        public Task<ConnectionView> BindGrantAsync(BrainId brain, string connectorId, string connectionKey, string authMethodId, string secretRef, string? target, string? scopes = null, Func<string, string>? formatValue = null, bool probe = true, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class FakeOAuthDeviceFlow : IOAuthDeviceFlow
    {
        public string? LastConnectionKey { get; private set; }
        public string? LastAuthMethodId { get; private set; }

        public Task<OAuthDeviceStartResult> StartAsync(BrainId brainId, string connectionKey, string authMethodId, string? target = null, CancellationToken ct = default)
        {
            LastConnectionKey = connectionKey;
            LastAuthMethodId = authMethodId;
            return Task.FromResult(new OAuthDeviceStartResult("flow-gh-1", "ABCD-1234", "https://github.com/login/device", "https://github.com/login/device?user_code=ABCD-1234", 900, 5));
        }

        public Task<OAuthDevicePollResult> PollOnceAsync(BrainId brainId, string flowId, CancellationToken ct = default)
            => Task.FromResult(new OAuthDevicePollResult(OAuthDevicePollStatus.Connected, 5, new ConnectionView("github", "main", "device", ConnectionStatus.Connected, "octocat", null, DateTimeOffset.UtcNow, null), null));
    }

    private static async Task SubmitForm(InstalledApp<SettingsApp> settings, string formKey, Dictionary<string, string> values, Dictionary<string, string>? secretRefs = null)
    {
        var submit = new Submit(values, secretRefs);
        await settings.Screen.Dispatch(new Command(formKey, "control.submit", JsonSerializer.SerializeToElement(submit, JsonSerializerOptions.Web)));
        await settings.OS.Idle();
    }
}
