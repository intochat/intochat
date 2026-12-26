using IntoChat.Notifications;
using IntoChat.Sdk;
using IntoChat.Testing;
using IntoChat.UI;
using IntoChat.UI.Views;
using IntoChat.Units;
using Reqnroll;
using Xunit;

namespace IntoChat.Settings.Specs;

[Binding]
public sealed class SettingsSteps : IAsyncDisposable
{
    private SoftwareTestHarness<SettingsPackage>? _host;
    private NotificationReceipt? _lastReceipt;
    private PublishedView? _lastView;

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

    [When("I open the SettingsApp screen")]
    public async Task WhenOpenSettingsApp()
    {
        var screen = _host!.Brain.Get<IScreen>("settings");
        _lastView = await screen.Open();
    }

    [Then("the SettingsApp renders a valid view with title {string}")]
    public void ThenSettingsAppRenders(string title)
    {
        Assert.NotNull(_lastView);
        Assert.Contains(title, _lastView.View.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    public ValueTask DisposeAsync() => _host?.DisposeAsync() ?? ValueTask.CompletedTask;
}
