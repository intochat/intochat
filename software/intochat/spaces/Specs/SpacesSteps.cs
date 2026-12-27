using IntoChat.Software.Spaces.Contracts;
using System.Text;
using IntoChat.Access;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Sdk.UI.Host.Views;
using IntoChat.Software.Spaces.Internal;
using IntoChat.Telemetry;
using IntoChat.Testing;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Runtime;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Spaces.Specs;

[Binding]
public sealed class SpacesSteps : IAsyncDisposable
{
    private const string SpaceKey = "intochat-core";
    private string _brain = "alice";
    private SoftwareTestHarness<SpacesSoftware>? _harness;
    private readonly InMemoryFastCdcInformationStore _casStore = new(TimeProvider.System);
    private SignedSpaceInvite? _invite;
    private UnauthorizedAccessException? _lastException;
    private CrystallizedSkillDto? _crystallized;
    private SpacesScreen? _screen;
    private string _lastViewJson = string.Empty;
    private long _spacesMessagesCount;
    private MeterListener? _meterListener;

    private ISpace Space => _harness!.Get<ISpace>(SpaceKey);

    private async Task EnsureHarnessAsync(string owner)
    {
        if (_harness is not null)
        {
            return;
        }

        _brain = owner;
        _harness = await SoftwareTestHarness<SpacesSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: owner,
            configureFakes: services => services.AddSingleton<IFastCdcInformationStore>(_casStore));
    }

    private IDisposable AsPerson(string handle)
    {
        var previous = RequestContext.Get("db.test.caller");
        RequestContext.Set("db.test.caller", $"person:{_brain}:{handle}");
        return new RequestContextScope(previous);
    }

    private sealed class RequestContextScope(object? previous) : IDisposable
    {
        public void Dispose()
        {
            if (previous is null)
            {
                RequestContext.Remove("db.test.caller");
            }
            else
            {
                RequestContext.Set("db.test.caller", previous);
            }
        }
    }

    [Given(@"""(.*)"" creates Space ""(.*)"" and issues a Member invite token expiring in 1 hour")]
    public async Task GivenCreatesSpaceAndIssuesInvite(string owner, string title)
    {
        await EnsureHarnessAsync(owner);
        using (AsPerson(owner))
        {
            await Space.InitializeAsync(title, "globe");
            _invite = await Space.CreateInviteAsync(SpaceRole.Member, TimeSpan.FromHours(1));
        }
    }

    [When(@"""(.*)"" joins using the signed invite token")]
    public async Task WhenJoinsWithInvite(string member)
    {
        using (AsPerson(member))
        {
            await Space.JoinWithSignedInviteAsync(_invite!, member);
        }
    }

    [Then(@"""(.*)"" is added with role ""(.*)"" and cannot escalate to ""Owner"" or create Admin channels")]
    public async Task ThenMemberHasRoleAndCannotEscalate(string member, string expectedRole)
    {
        var snapshot = await Space.GetSnapshotAsync();
        var record = Assert.Single(snapshot.Members, m => string.Equals(m.MemberId, member, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(Enum.Parse<SpaceRole>(expectedRole), record.Role);

        using (AsPerson(member))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => Space.CreateChannelAsync("admin-only", SpaceChannelKind.TextThread));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => Space.CreateInviteAsync(SpaceRole.Owner, TimeSpan.FromMinutes(10)));
        }
    }

    [When(@"""(.*)"" attempts to join with a tampered role=Owner token")]
    public async Task WhenAttemptsTamperedJoin(string attacker)
    {
        _lastException = null;
        var tampered = _invite! with { Role = SpaceRole.Owner };
        using (AsPerson(attacker))
        {
            try
            {
                await Space.JoinWithSignedInviteAsync(tampered, attacker);
            }
            catch (UnauthorizedAccessException ex)
            {
                _lastException = ex;
            }
        }
    }

    [Then(@"JoinWithSignedInviteAsync rejects the call with UnauthorizedAccessException")]
    public void ThenRejectsWithUnauthorized()
    {
        Assert.NotNull(_lastException);
        Assert.IsType<UnauthorizedAccessException>(_lastException);
    }

    [Given(@"the owner opens ""(.*)"" in channel ""(.*)""")]
    public async Task GivenOwnerOpensSpacesInChannel(string screenAlias, string channelId)
    {
        Assert.Equal("app.spaces", screenAlias);
        _spacesMessagesCount = 0;
        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == IntoChatTelemetry.ServiceName && instrument.Name == "intochat.spaces.messages")
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _meterListener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "intochat.spaces.messages")
            {
                Interlocked.Add(ref _spacesMessagesCount, measurement);
            }
        });
        _meterListener.Start();

        _harness = await SoftwareTestHarness<SpacesSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "owner",
            configureFakes: services => services.AddSingleton<IFastCdcInformationStore>(_casStore));
        _screen = (SpacesScreen)_harness.Get<ISpacesScreen>("default");
        await _screen.Open();
        await _screen.On(new SpacesSelectChannel(channelId));
        await _screen.On(new SpacesSendMessage("Hello @Ino, summarize #design-v5 status."));
    }

    [When(@"the owner clicks ""Invite People""")]
    public async Task WhenOwnerClicksInvitePeople()
    {
        await _screen!.On(new SpacesOpenInviteModal());
        _lastViewJson = ViewValidation.Serialize(_screen.Render());
    }

    [Then(@"""(.*)"" displays a signed E2EE mesh invite link")]
    public void ThenInviteModalDisplaysSignedLink(string modalKey)
    {
        var normalized = _lastViewJson.Replace("\\u0026", "&", StringComparison.OrdinalIgnoreCase);
        Assert.Contains(modalKey, normalized, StringComparison.Ordinal);
        Assert.Contains("intochat://space/join?space=", normalized, StringComparison.Ordinal);
        Assert.Contains("&sig=", normalized, StringComparison.Ordinal);
        Assert.Contains("IC-24H-", normalized, StringComparison.Ordinal);
        Assert.True(Interlocked.Read(ref _spacesMessagesCount) >= 1, "Expected intochat.spaces.messages >= 1.");
        _meterListener?.Dispose();
        _meterListener = null;
    }

    [Then(@"Room Assistant authority in ""(.*)"" is strictly SharedRoomOnly")]
    public void ThenRoomAssistantIsStrictlySharedRoomOnly(string channelId)
    {
        Assert.Contains(channelId, _lastViewJson, StringComparison.Ordinal);
        Assert.Contains("SharedRoomOnly", _lastViewJson, StringComparison.Ordinal);
        Assert.True(SharedRoomAgentPolicy.RoomAgentSender.RoomScoped);
        Assert.True(SharedRoomAgentPolicy.IsHostPrivateScreenType("app.files"));
        Assert.True(SharedRoomAgentPolicy.IsHostPrivateScreenType("app.settings"));
    }

    [When(@"""(.*)"" crystallizes channel ""(.*)"" into skill ""(.*)""")]
    public async Task WhenCrystallizesChannelSkill(string owner, string channelName, string skillTitle)
    {
        await EnsureHarnessAsync(owner);
        using (AsPerson(owner))
        {
            await Space.InitializeAsync("IntoChat Core", "globe");
            _crystallized = await Space.CrystallizeChannelSkillAsync(channelName, skillTitle);
        }
    }

    [Then(@"the returned CrystallizedSkill carries a valid ShardCid readable from ICasStore")]
    public async Task ThenCrystallizedSkillReadableFromCas()
    {
        Assert.NotNull(_crystallized);
        var bytes = await _casStore.ReadAllAsync(_crystallized!.ShardCid);
        Assert.NotNull(bytes);
        var text = Encoding.UTF8.GetString(bytes!);
        Assert.Contains("Release Checklist", text, StringComparison.Ordinal);
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }
}
