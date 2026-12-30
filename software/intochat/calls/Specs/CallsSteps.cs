using System.Diagnostics.Metrics;
using System.Text.Json;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Calls.Contracts;
using IntoChat.Software.Calls.Internal;
using IntoChat.Telemetry;
using IntoChat.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Calls.Specs;

[Binding]
public sealed class CallsSteps : IAsyncDisposable
{
    private SoftwareTestHarness<CallsSoftware>? _harness;
    private string _brain = "alice";
    private CallRoomSnapshot? _snapshot;
    private CallRoomInvite? _invite;
    private CallArchiveItem[]? _archiveItems;
    private string _lastScreenJson = string.Empty;
    private long _activeRoomsMetric;
    private long _transcriptSegmentsMetric;
    private MeterListener? _meterListener;

    [Given("a Calls test runtime for brain {string}")]
    public async Task GivenCallsRuntime(string brainId)
    {
        _brain = brainId;
        _harness = await SoftwareTestHarness<CallsSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: brainId,
            configureFakes: services => services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build()));
    }

    [When("the owner configures room {string} for conversation {string}")]
    public async Task WhenOwnerConfiguresRoom(string roomId, string conversationId)
    {
        using var scope = EnterOwner();
        var room = _harness!.Get<ICallRoom>(roomId);
        _snapshot = await room.ConfigureAsync(conversationId, includeIno: false);
    }

    [When("participant {string} joins room {string}")]
    public async Task WhenParticipantJoins(string participantId, string roomId)
    {
        using var scope = EnterOwner();
        var room = _harness!.Get<ICallRoom>(roomId);
        var joined = await room.JoinAsync("conv-1", participantId, participantId, isHuman: true);
        _snapshot = joined.Snapshot;
    }

    [When("participant {string} leaves room {string}")]
    public async Task WhenParticipantLeaves(string participantId, string roomId)
    {
        using var scope = EnterOwner();
        var room = _harness!.Get<ICallRoom>(roomId);
        await room.LeaveAsync(participantId);
        _snapshot = await room.GetSnapshotAsync();
    }

    [Then("room {string} has {int} active participant")]
    [Then("room {string} has {int} active participants")]
    public void ThenRoomHasActiveParticipants(string roomId, int expectedCount)
    {
        Assert.NotNull(_snapshot);
        Assert.Equal(roomId, _snapshot!.RoomId);
        Assert.Equal(expectedCount, _snapshot.Participants.Length);
    }

    [When("the owner creates an invite for room {string}")]
    public async Task WhenOwnerCreatesInvite(string roomId)
    {
        using var scope = EnterOwner();
        var room = _harness!.Get<ICallRoom>(roomId);
        _invite = await room.IssueInviteAsync("conv-invite", $"{_brain}.{roomId}.secret123", TimeProvider.System.GetUtcNow().AddHours(1));
    }

    [Then("the invite code is non-empty")]
    public void ThenInviteCodeIsNonEmpty()
    {
        Assert.NotNull(_invite);
        Assert.False(string.IsNullOrWhiteSpace(_invite!.Code));
    }

    [When("the owner saves an archived call {string} for conversation {string}")]
    public async Task WhenOwnerSavesArchivedCall(string callId, string conversationId)
    {
        using var scope = EnterOwner();
        var archive = _harness!.Get<ICallArchive>(ICallArchive.DefaultKey);
        var now = TimeProvider.System.GetUtcNow();
        var record = new CallRecordDto(
            callId,
            _brain,
            conversationId,
            now.AddMinutes(-5),
            now,
            "audio",
            [new CallRecordParticipantDto(_brain, "owner", "Alice", CallRecordParticipantDto.RoleHost)],
            [],
            "Completed call summary");
        await archive.SaveHostedAsync(record, []);
    }

    [Then("the call archive lists {int} record including {string}")]
    public async Task ThenCallArchiveLists(int expectedCount, string expectedCallId)
    {
        using var scope = EnterOwner();
        var archive = _harness!.Get<ICallArchive>(ICallArchive.DefaultKey);
        _archiveItems = await archive.ListAsync();
        Assert.Equal(expectedCount, _archiveItems.Length);
        Assert.Contains(_archiveItems, item => item.CallId == expectedCallId);
    }

    [When(@"the owner joins call room ""(.*)"" via ""(.*)""")]
    public async Task WhenOwnerJoinsCallRoomViaScreen(string roomId, string screenAlias)
    {
        Assert.Equal("app.calls", screenAlias);
        _activeRoomsMetric = 0;
        _transcriptSegmentsMetric = 0;
        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == IntoChatTelemetry.ServiceName
                    && (instrument.Name == "intochat.calls.active_rooms" || instrument.Name == "intochat.calls.transcript_segments"))
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _meterListener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "intochat.calls.active_rooms") { Interlocked.Add(ref _activeRoomsMetric, measurement); }
            else if (instrument.Name == "intochat.calls.transcript_segments") { Interlocked.Add(ref _transcriptSegmentsMetric, measurement); }
        });
        _meterListener.Start();

        using var scope = EnterOwner();
        var screen = (CallsScreen)_harness!.Get<ICallsScreen>("default");
        await screen.On(new CallsScreenJoinRoom(roomId));
        await screen.On(new CallsToggleDevicePicker());
        _lastScreenJson = ViewValidation.Serialize(screen.Render());
    }

    [Then(@"""(.*)"" renders 6 vector Lucide controls including ""(.*)"" with zero Unicode emoji")]
    public void ThenDockRendersSixVectorControls(string dockKey, string copyLabel)
    {
        Assert.Contains(dockKey, _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains("\"kind\":\"callDock\"", _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains(copyLabel, _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"btn:mic\"", _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"btn:audio-devices\"", _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"btn:video\"", _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"btn:share\"", _lastScreenJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"key\":\"btn:record\"", _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"btn:copy-link\"", _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains("\"intentKind\":\"Copy\"", _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"btn:end\"", _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains("popover:audio-devices", _lastScreenJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"key\":\"btn:toggle-mute\"", _lastScreenJson, StringComparison.Ordinal);
        Assert.True(Interlocked.Read(ref _activeRoomsMetric) >= 1, "Expected intochat.calls.active_rooms >= 1.");
    }

    [Then(@"live transcription is enabled by default and emits EpisodeCaptured when utterances arrive")]
    public async Task ThenLiveTranscriptionEmitsEpisodeCaptured()
    {
        using var scope = EnterOwner();
        var screen = (CallsScreen)_harness!.Get<ICallsScreen>("default");
        await screen.On(new CallsAppendUtterance("Ship Slice 10 Calls vector dock today."));
        var emitted = _harness.EmittedSignals<EpisodeCaptured>();
        Assert.Contains(emitted, e => e.VerbatimExcerpt.Contains("Ship Slice 10 Calls vector dock today.", StringComparison.Ordinal));
        Assert.True(Interlocked.Read(ref _transcriptSegmentsMetric) >= 1, "Expected intochat.calls.transcript_segments >= 1.");
        _meterListener?.Dispose();
        _meterListener = null;
    }

    private IDisposable EnterOwner()
        => OrleansCallerAmbient.Instance.Enter(Caller.OfPerson(new BrainId(_brain), "owner"));

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }
}
