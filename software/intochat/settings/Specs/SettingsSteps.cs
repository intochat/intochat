using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Sdk.Secrets;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Settings.Notifications;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Software.Settings.Contracts;
using IntoChat.Software.Settings.Internal;
using IntoChat.Telemetry;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Settings.Specs;

[Binding]
public sealed class SettingsSteps : IAsyncDisposable
{
    private static readonly string[] All14Sections =
    [
        "general", "appearance", "desktop", "ai", "vault", "apps", "connections",
        "artcraft", "files", "voice", "people", "notifications", "keyboard", "danger",
    ];

    private SoftwareTestHarness<SettingsPackage>? _host;
    private FakeVaultPort? _fakeVault;
    private NotificationReceipt? _lastReceipt;
    private PublishedView? _lastView;
    private PublishedView? _lastChildView;
    private readonly List<string> _navigatedRawViews = [];

    [Given("the settings package runtime is running")]
    public async Task GivenSettingsRuntimeIsRunning()
    {
        _host ??= await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner");
    }

    [Given("the settings package runtime is running with a vault port")]
    public async Task GivenSettingsRuntimeWithVaultIsRunning()
    {
        _fakeVault = new FakeVaultPort();
        _host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services =>
            {
                services.AddSingleton<ISecretVaultPort>(_fakeVault);
                services.AddSingleton<ISettingsContributor>(new StubVaultContributor());
            });
    }

    [When("I send a notification {string} with dedupe key {string}")]
    [When("I send a duplicate notification {string} with dedupe key {string}")]
    public async Task WhenSendNotification(string title, string dedupeKey)
    {
        var inbox = _host!.Brain.Get<INotificationsInbox>(INotificationsInbox.Key("owner"));
        _lastReceipt = await inbox.SendAsync(new NotificationRequest(title, "Ready", DedupeKey: dedupeKey));
    }

    [Then("the inbox contains {int} unread notification titled {string}")]
    public async Task ThenInboxContainsUnread(int count, string title)
    {
        var inbox = _host!.Brain.Get<INotificationsInbox>(INotificationsInbox.Key("owner"));
        var unread = await inbox.ListAsync(unreadOnly: true);
        Assert.Equal(count, unread.Length);
        Assert.Equal(title, unread[0].Title);
    }

    [When("I mark the notification as read")]
    public async Task WhenMarkRead()
    {
        var inbox = _host!.Brain.Get<INotificationsInbox>(INotificationsInbox.Key("owner"));
        await inbox.MarkReadAsync(_lastReceipt!.Id);
    }

    [Then("the inbox has {int} unread notifications")]
    public async Task ThenInboxHasUnreadCount(int count)
    {
        var inbox = _host!.Brain.Get<INotificationsInbox>(INotificationsInbox.Key("owner"));
        var unread = await inbox.ListAsync(unreadOnly: true);
        Assert.Equal(count, unread.Length);
    }

    [When("I open the SettingsScreen and select pane {string}")]
    public async Task WhenOpenSettingsAndSelectPane(string pane)
    {
        var screen = _host!.Brain.Get<ISettingsScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new SelectSettingsPane(pane)));
        _lastView = await screen.Open();
        _lastChildView = await screen.ReadChild(pane);
    }

    [Then("the SettingsScreen renders a valid view with title {string}")]
    public void ThenSettingsScreenRenders(string title)
    {
        Assert.NotNull(_lastView);
        Assert.Contains(title, _lastView.View.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Then("the active child pane {string} renders {string}")]
    public void ThenChildPaneRenders(string pane, string expectedText)
    {
        Assert.False(string.IsNullOrWhiteSpace(pane));
        Assert.NotNull(_lastChildView);
        var title = _lastChildView.View.TryGetProperty("title", out var t) ? t.GetString() ?? string.Empty : string.Empty;
        var raw = _lastChildView.View.GetRawText().Replace("\\u0026", "&", StringComparison.OrdinalIgnoreCase);
        Assert.True(
            title.Contains(expectedText, StringComparison.OrdinalIgnoreCase)
            || raw.Contains(expectedText, StringComparison.OrdinalIgnoreCase),
            $"Expected child pane '{pane}' to contain '{expectedText}', got title='{title}'.");
    }

    [When("I dispatch routing priority {string} to child pane {string}")]
    public async Task WhenDispatchRoutingPriorityToChild(string priority, string pane)
    {
        var screen = _host!.Brain.Get<ISettingsScreen>("default");
        var args = JsonDocument.Parse($$"""{"value":"{{priority}}"}""").RootElement.Clone();
        await screen.Dispatch(new Command(pane, "settings.ai.set-routing-profile", args));
        _lastChildView = await screen.ReadChild(pane);
    }

    [Then("the active child pane {string} shows routing priority {string}")]
    public void ThenChildPaneShowsRoutingPriority(string pane, string expectedPriority)
    {
        Assert.False(string.IsNullOrWhiteSpace(pane));
        Assert.NotNull(_lastChildView);
        Assert.Contains(expectedPriority, _lastChildView.View.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [When("the owner navigates all 14 Settings sections from {string} to {string}")]
    public async Task WhenOwnerNavigatesAll14Sections(string first, string last)
    {
        Assert.Equal(All14Sections[0], first);
        Assert.Equal(All14Sections[^1], last);
        var screen = _host!.Brain.Get<ISettingsScreen>("default");
        _navigatedRawViews.Clear();
        long viewedCount = 0;
        using var listener = new MeterListener();
        listener.InstrumentPublished = static (instrument, l) =>
        {
            if (instrument.Meter.Name == IntoChatTelemetry.ServiceName
                && instrument.Name == "intochat.settings.section_viewed")
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, measurement, _, _) => Interlocked.Add(ref viewedCount, measurement));
        listener.Start();

        foreach (var section in All14Sections)
        {
            await screen.Dispatch(ScreenCommands.Sends(new SelectSettingsPane(section)));
            var view = await screen.Open();
            Assert.NotNull(view);
            _navigatedRawViews.Add(view.View.GetRawText());
        }

        Assert.True(Volatile.Read(ref viewedCount) >= 14, $"Expected >= 14 section_viewed metrics, got {viewedCount}.");
    }

    [Then("{string} remains mounted with sidebar width {int} on every section")]
    public void ThenNavRemainsMounted(string navKey, int sidebarWidth)
    {
        Assert.Equal(14, _navigatedRawViews.Count);
        foreach (var raw in _navigatedRawViews)
        {
            Assert.Contains(navKey, raw, StringComparison.Ordinal);
            Assert.Contains($"\"sidebarWidth\":{sidebarWidth}", raw, StringComparison.Ordinal);
        }
    }

    [Then("searching settings for {string} filters the sidebar to {string}")]
    public async Task ThenSearchingSettingsFilters(string query, string expectedLabel)
    {
        var screen = _host!.Brain.Get<ISettingsScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new SearchSettings(query)));
        var view = await screen.Open();
        Assert.NotNull(view);
        var raw = view.View.GetRawText().Replace("\\u0026", "&", StringComparison.OrdinalIgnoreCase);
        Assert.Contains(expectedLabel, raw, StringComparison.Ordinal);
        Assert.DoesNotContain("\"id\":\"danger\"", raw, StringComparison.Ordinal);
        await screen.Dispatch(ScreenCommands.Sends(new SearchSettings("")));
    }

    [When("the owner submits secret {string} with value {string} in {string}")]
    public async Task WhenOwnerSubmitsSecret(string name, string secretValue, string appAlias)
    {
        Assert.Equal("app.vault-prompt", appAlias);
        var settings = _host!.Brain.Get<ISettingsScreen>("default");
        await settings.Dispatch(ScreenCommands.Sends(new SelectSettingsPane("vault")));

        var prompt = _host.Brain.Get<ISecureVaultWindowScreen>("default");
        await prompt.Dispatch(ScreenCommands.Sends(new SetVaultPromptNameSignal(name)));
        await prompt.Dispatch(ScreenCommands.Sends(new StageVaultPromptSecretSignal(secretValue)));
        var stagedView = await prompt.Open();
        Assert.NotNull(stagedView);
        Assert.DoesNotContain(secretValue, stagedView.View.GetRawText(), StringComparison.Ordinal);

        await prompt.Dispatch(ScreenCommands.Sends(new CommitVaultPromptSecretSignal()));
        _lastView = await settings.Open();
    }

    [Then("{string} appears masked as {string} in Settings section {string} with zero plaintext {string}")]
    public async Task ThenSecretAppearsMasked(string name, string expectedMask, string section, string forbiddenPlaintext)
    {
        var settings = _host!.Brain.Get<ISettingsScreen>("default");
        await settings.Dispatch(ScreenCommands.Sends(new SelectSettingsPane(section)));
        var view = await settings.Open();
        Assert.NotNull(view);
        var raw = view.View.GetRawText().Replace("\\u2022", "•", StringComparison.OrdinalIgnoreCase);
        Assert.Contains(name, raw, StringComparison.Ordinal);
        Assert.Contains(expectedMask, raw, StringComparison.Ordinal);
        Assert.DoesNotContain(forbiddenPlaintext, raw, StringComparison.Ordinal);
    }

    [When("the owner rotates {string} to {string}")]
    public async Task WhenOwnerRotatesSecret(string name, string newValue)
    {
        var settings = _host!.Brain.Get<ISettingsScreen>("default");
        await settings.Dispatch(ScreenCommands.Sends(new RotateVaultSecretSignal(name, newValue)));
        _lastView = await settings.Open();
    }

    [When("the owner removes {string} from Settings section {string}")]
    public async Task WhenOwnerRemovesSecret(string name, string section)
    {
        var settings = _host!.Brain.Get<ISettingsScreen>("default");
        await settings.Dispatch(ScreenCommands.Sends(new SelectSettingsPane(section)));
        await settings.Dispatch(ScreenCommands.Sends(new RemoveVaultSecretSignal(name)));
        _lastView = await settings.Open();
    }

    [Then("{string} is revoked from the vault port immediately")]
    public void ThenSecretIsRevoked(string name)
    {
        Assert.NotNull(_fakeVault);
        Assert.False(_fakeVault!.Contains(name), $"Expected '{name}' to be revoked from ISecretVaultPort.");
        Assert.NotNull(_lastView);
        Assert.DoesNotContain($"row:secret:{name}", _lastView!.View.GetRawText(), StringComparison.Ordinal);
    }

    public ValueTask DisposeAsync() => _host?.DisposeAsync() ?? ValueTask.CompletedTask;

    private sealed class FakeVaultPort : ISecretVaultPort
    {
        private readonly ConcurrentDictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

        public bool Contains(string name) => _values.ContainsKey(name);

        public Task<SecretVaultResult> Set(string name, string label, string value, CancellationToken cancellationToken)
        {
            _values[name] = value;
            return Task.FromResult(SecretVaultResult.Stored(new SecretRef
            {
                Reference = $"secret://owner/{name}",
                Label = label,
                Status = SecretStatus.Set,
            }));
        }

        public Task<SecretVaultStatus> Remove(string name, CancellationToken cancellationToken)
        {
            _values.TryRemove(name, out _);
            return Task.FromResult(SecretVaultStatus.Ok);
        }

        public Task<SecretVaultResult> Resolve(SecretRef secret, CancellationToken cancellationToken)
            => Task.FromResult(SecretVaultResult.Denied);

        public Task<SecretMetadata[]> List(CancellationToken cancellationToken)
            => Task.FromResult(_values
                .Select(kv => new SecretMetadata(
                    kv.Key,
                    kv.Key,
                    kv.Value.Length >= 8 ? kv.Value[^4..] : null,
                    DateTimeOffset.UnixEpoch))
                .ToArray());
    }

    private sealed class StubVaultContributor : ISettingsContributor
    {
        public SettingsSchema DescribeSettings() => new(
            Owner: new SoftwareId("1password", "connect"),
            SectionTitle: "1Password Connect",
            Icon: "key-round",
            Fields: [new SettingField("1password.endpoint", "Connect Server URL", "text", "Local 1Password Connect endpoint.")],
            Section: SettingsSectionId.Vault,
            SecretSlots: [new SecretSlotRequest("connector.1password.connect_token", "1Password Connect Token", "Bearer token.", ProviderHint: "1password")]);
    }
}
