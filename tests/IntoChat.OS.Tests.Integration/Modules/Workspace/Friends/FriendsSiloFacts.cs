using System.Collections.Concurrent;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Signalling;
using IntoChat.OS.Apps.Tests.Integration.Ino;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Handles;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Integration.Modules.Workspace.Friends;

// Real Orleans Silo end-to-end verification of headless FriendsNeuron (friends.links / friends):
// proves NeuronSurface.Call (backing Flutter callNeuron('friends.links', 'friends', 'GetDirectory')),
// MintShortCode, Redeem, SendFriendRequest, AcceptFriendRequest, DeclineFriendRequest, CancelFriendRequest,
// Unfriend, FriendsChanged watch delivery, and cross-brain AccessGate enforcement.
[Collection(nameof(InoSiloCollection))]
public sealed class FriendsSiloFacts(InoSiloFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Friends_directory_codes_requests_signals_and_access_gate_work_on_real_silo()
    {
        const string friendsAlias = "friends";
        var alice = fixture.NewBrain("alice");
        var bob = fixture.NewBrain("bob");
        var carol = fixture.NewBrain("carol");
        var surface = fixture.Services.GetRequiredService<NeuronSurface>();
        var aliceKey = $"{alice}/{FriendsDefaults.KeyPart}";
        var bobKey = $"{bob}/{FriendsDefaults.KeyPart}";

        // Claim handles and set profiles on the silo.
        using (fixture.AsPerson(alice))
        {
            await SiloNeurons.Get<IProfile>(fixture.Services, new NeuronId(new BrainId(alice), "os.profile", "profile"))
                .UpdateProfile(alice, "Alice Silo", "", []);
            Assert.True(await SiloNeurons.Get<IHandleDirectory>(fixture.Services, IHandleDirectory.IdOf(alice)).Claim(alice));
        }

        using (fixture.AsPerson(bob))
        {
            await SiloNeurons.Get<IProfile>(fixture.Services, new NeuronId(new BrainId(bob), "os.profile", "profile"))
                .UpdateProfile(bob, "Bob Silo", "", []);
            Assert.True(await SiloNeurons.Get<IHandleDirectory>(fixture.Services, IHandleDirectory.IdOf(bob)).Claim(bob));
        }

        using (fixture.AsPerson(carol))
        {
            await SiloNeurons.Get<IProfile>(fixture.Services, new NeuronId(new BrainId(carol), "os.profile", "profile"))
                .UpdateProfile(carol, "Carol Silo", "", []);
            Assert.True(await SiloNeurons.Get<IHandleDirectory>(fixture.Services, IHandleDirectory.IdOf(carol)).Claim(carol));
        }

        // Watch FriendsChanged signals on Alice's brain via the exact SignalLog.Live path backing gRPC Watch.
        var watched = new ConcurrentQueue<FriendsChanged>();
        using var watchCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var watchReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var watchTask = Task.Run(async () =>
        {
            using var watcher = fixture.AsPerson(alice);
            await foreach (var entry in SignalLog.Live(
                fixture.Services,
                FriendsDefaults.Id(alice),
                [SignalLog.Alias(typeof(FriendsChanged))],
                "watch/friends-silo-" + Guid.NewGuid().ToString("N"),
                () =>
                {
                    watchReady.TrySetResult();
                    return Task.CompletedTask;
                },
                watchCts.Token))
            {
                if (!SignalLog.IsGap(entry))
                {
                    var changed = JsonSerializer.Deserialize(entry.Payload.GetRawText(), FriendsJson.Default.FriendsChanged);
                    if (changed is not null)
                    {
                        watched.Enqueue(changed);
                    }
                }
            }
        }, watchCts.Token);
        await watchReady.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);

        // 1. MintShortCode via NeuronSurface.Call + verify GetDirectory via NeuronSurface.Call (exact Flutter callNeuron path).
        Code shortCode;
        using (fixture.AsPerson(alice))
        {
            var mintedJson = await surface.Call(friendsAlias, aliceKey, nameof(IFriends.MintShortCode), "[]", Ct);
            Assert.NotNull(mintedJson);
            var rawCode = mintedJson!.Value.ValueKind == JsonValueKind.String
                ? mintedJson.Value.GetString()
                : mintedJson.Value.GetProperty("value").GetString();
            Assert.True(Code.TryParse(rawCode, out shortCode), $"Unexpected MintShortCode JSON: {mintedJson.Value.GetRawText()}");

            var dirJson = await surface.Call(friendsAlias, aliceKey, nameof(IFriends.GetDirectory), "[]", Ct);
            Assert.NotNull(dirJson);
            var dir = JsonSerializer.Deserialize(dirJson!.Value.GetRawText(), FriendsJson.Default.FriendsDirectoryDto)!;
            Assert.Equal(alice, dir.OwnHandle);
            Assert.Equal("Alice Silo", dir.OwnDisplayName);
            var activeCode = Assert.Single(dir.ActiveCodes);
            Assert.Equal(shortCode.Value, activeCode.Code);
            Assert.True(activeCode.IsShortCode);
        }

        // 2. Bob redeems Alice's short code via NeuronSurface.Call.
        using (fixture.AsPerson(bob))
        {
            var redeemJson = await surface.Call(
                friendsAlias,
                bobKey,
                nameof(IFriends.Redeem),
                JsonSerializer.Serialize(new object[] { shortCode.Value }),
                Ct);
            Assert.NotNull(redeemJson);
            var redeemed = JsonSerializer.Deserialize(redeemJson!.Value.GetRawText(), FriendsJson.Default.Friend)!;
            Assert.Equal(alice, redeemed.Account.Value);
        }

        // 3. Verify Alice sees Bob in GetDirectory with DirectThreadId resolved in one batch call.
        using (fixture.AsPerson(alice))
        {
            var threads = SiloNeurons.Get<IThreadDirectory>(fixture.Services, new NeuronId(new BrainId(alice), Threads.Type, IThreadDirectory.DefaultKey));
            var dmRoom = await threads.CreateShared("Bob Silo", ThreadKind.DirectPerson);
            var expectedDmId = Threads.EntryIdFor(new BrainId(alice), dmRoom);

            var dirJson = await surface.Call(friendsAlias, aliceKey, nameof(IFriends.GetDirectory), "[]", Ct);
            var dir = JsonSerializer.Deserialize(dirJson!.Value.GetRawText(), FriendsJson.Default.FriendsDirectoryDto)!;
            var bobEntry = Assert.Single(dir.Friends);
            Assert.Equal(bob, bobEntry.Account.Value);
            Assert.Equal(expectedDmId, bobEntry.DirectThreadId);
            Assert.True(bobEntry.HasPublicKeys);
            Assert.Empty(dir.ActiveCodes);
        }

        // 4. Unfriend Bob via NeuronSurface.Call.
        using (fixture.AsPerson(alice))
        {
            await surface.Call(
                friendsAlias,
                aliceKey,
                nameof(IFriends.Unfriend),
                JsonSerializer.Serialize(new object[] { bob }),
                Ct);

            var dirJson = await surface.Call(friendsAlias, aliceKey, nameof(IFriends.GetDirectory), "[]", Ct);
            var dir = JsonSerializer.Deserialize(dirJson!.Value.GetRawText(), FriendsJson.Default.FriendsDirectoryDto)!;
            Assert.Empty(dir.Friends);
        }

        // 5. SendFriendRequest -> CancelFriendRequest via NeuronSurface.Call.
        using (fixture.AsPerson(alice))
        {
            var sentJson = await surface.Call(
                friendsAlias,
                aliceKey,
                nameof(IFriends.SendFriendRequest),
                JsonSerializer.Serialize(new object?[] { $"@{carol}", "let's connect" }),
                Ct);
            var sent = JsonSerializer.Deserialize(sentJson!.Value.GetRawText(), FriendsJson.Default.FriendRequest)!;
            Assert.Equal(FriendRequestStatus.Pending, sent.Status);

            await surface.Call(
                friendsAlias,
                aliceKey,
                nameof(IFriends.CancelFriendRequest),
                JsonSerializer.Serialize(new object[] { sent.RequestId }),
                Ct);

            var dirJson = await surface.Call(friendsAlias, aliceKey, nameof(IFriends.GetDirectory), "[]", Ct);
            var dir = JsonSerializer.Deserialize(dirJson!.Value.GetRawText(), FriendsJson.Default.FriendsDirectoryDto)!;
            Assert.Equal(FriendRequestStatus.Cancelled, Assert.Single(dir.OutgoingRequests).Status);
        }

        // 6. SendFriendRequest -> DeclineFriendRequest -> SendFriendRequest -> AcceptFriendRequest.
        FriendRequest reqToDecline;
        using (fixture.AsPerson(alice))
        {
            var aliceFriends = SiloNeurons.Get<IFriends>(fixture.Services, FriendsDefaults.Id(alice));
            reqToDecline = await aliceFriends.SendFriendRequest(carol, "try 1");
        }
        using (fixture.AsPerson(carol))
        {
            var carolFriends = SiloNeurons.Get<IFriends>(fixture.Services, FriendsDefaults.Id(carol));
            await carolFriends.DeclineFriendRequest(reqToDecline.RequestId);
        }

        FriendRequest reqToAccept;
        using (fixture.AsPerson(alice))
        {
            var aliceFriends = SiloNeurons.Get<IFriends>(fixture.Services, FriendsDefaults.Id(alice));
            reqToAccept = await aliceFriends.SendFriendRequest(carol, "try 2");
        }
        using (fixture.AsPerson(carol))
        {
            var carolFriends = SiloNeurons.Get<IFriends>(fixture.Services, FriendsDefaults.Id(carol));
            var accepted = await carolFriends.AcceptFriendRequest(reqToAccept.RequestId);
            Assert.Equal(alice, accepted.Account.Value);
        }

        using (fixture.AsPerson(alice))
        {
            var dirJson = await surface.Call(friendsAlias, aliceKey, nameof(IFriends.GetDirectory), "[]", Ct);
            var dir = JsonSerializer.Deserialize(dirJson!.Value.GetRawText(), FriendsJson.Default.FriendsDirectoryDto)!;
            var carolEntry = Assert.Single(dir.Friends);
            Assert.Equal(carol, carolEntry.Account.Value);
            Assert.Equal(carol, carolEntry.Handle);
        }

        // 7. Cross-brain AccessGate security: Bob cannot call Alice's GetDirectory, MintShortCode, or CancelFriendRequest.
        using (fixture.AsPerson(bob))
        {
            var aliceFriends = SiloNeurons.Get<IFriends>(fixture.Services, FriendsDefaults.Id(alice));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => aliceFriends.GetDirectory(Ct));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(aliceFriends.MintShortCode);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => aliceFriends.CancelFriendRequest(reqToAccept.RequestId, Ct));
        }

        // 8. Verify FriendsChanged signals arrived on Alice's brain watch stream.
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var actions = watched.Select(s => s.Action).ToHashSet(StringComparer.Ordinal);
            if (actions.Contains("mint")
                && actions.Contains("redeem")
                && actions.Contains("unfriend")
                && actions.Contains("request-sent")
                && actions.Contains("request-cancelled")
                && actions.Contains("request-declined")
                && actions.Contains("request-accepted"))
            {
                break;
            }

            await Task.Delay(50, Ct);
        }

        watchCts.Cancel();
        try { await watchTask; } catch (OperationCanceledException) { }

        var observedActions = watched.Select(s => s.Action).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("mint", observedActions);
        Assert.Contains("redeem", observedActions);
        Assert.Contains("unfriend", observedActions);
        Assert.Contains("request-sent", observedActions);
        Assert.Contains("request-cancelled", observedActions);
        Assert.Contains("request-declined", observedActions);
        Assert.Contains("request-accepted", observedActions);
    }
}
