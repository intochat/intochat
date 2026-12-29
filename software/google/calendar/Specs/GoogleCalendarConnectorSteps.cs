using System.Net;
using System.Text;
using Google.Software.Calendar.Contracts;
using Google.Software.Calendar.Internal;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using Xunit;

namespace Google.Software.Calendar.Specs;

[Binding]
public sealed class GoogleCalendarConnectorSteps : IAsyncDisposable
{
    private SoftwareTestHarness<GoogleCalendarSoftware>? _harness;

    [When(@"""(.*)"" syncs GoogleCalendarSync ""(.*)"" with event ""(.*)"" titled ""(.*)""")]
    public async Task WhenSyncsGoogleCalendar(string user, string key, string eventId, string title)
    {
        _harness = await SoftwareTestHarness<GoogleCalendarSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user,
            configureFakes: services =>
            {
                services.AddSingleton(new FakeCalendarHandler(eventId, title));
                services.AddHttpClient<GoogleCalendarApiClient>($"{GoogleCalendarSoftware.PackageId.FullName}:{nameof(GoogleCalendarApiClient)}")
                    .ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<FakeCalendarHandler>());
            });

        var result = await _harness.Get<IGoogleCalendarSync>(key).SyncNowAsync();
        Assert.Equal(1, result.EventsImported);
    }

    [Then(@"GoogleCalendarSync emits CalendarMeetingSynced for key ""(.*)""")]
    public void ThenEmitsCalendarMeetingSynced(string canonicalKey)
        => Assert.Contains(_harness!.EmittedSignals<CalendarMeetingSynced>(), s => s.CanonicalKey == canonicalKey);

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }

    private sealed class FakeCalendarHandler(string eventId, string title) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri?.PathAndQuery ?? string.Empty;
            var json = uri.Contains("calendarList", StringComparison.Ordinal)
                ? "{\"items\":[{\"id\":\"primary\",\"summary\":\"Primary\",\"primary\":true}]}"
                : $"{{\"items\":[{{\"id\":\"{eventId}\",\"summary\":\"{title}\",\"status\":\"confirmed\"}}],\"nextSyncToken\":\"tok-1\"}}";

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }
}
