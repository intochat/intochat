using System.Text.Json;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Settings.Notifications;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Software.Settings.Contracts;
using IntoChat.Software.Settings.Internal;
using IntoChat.Testing;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Settings.Specs;

[Binding]
public sealed class SettingsSteps : IAsyncDisposable
{
    private SoftwareTestHarness<SettingsPackage>? _host;
    private NotificationReceipt? _lastReceipt;
    private PublishedView? _lastView;
    private PublishedView? _lastChildView;

    [Given("the settings package runtime is running")]
    public async Task GivenSettingsRuntimeIsRunning()
    {
        _host ??= await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner");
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

    public ValueTask DisposeAsync() => _host?.DisposeAsync() ?? ValueTask.CompletedTask;
}
