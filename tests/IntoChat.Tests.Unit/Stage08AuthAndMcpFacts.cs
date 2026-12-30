using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Google.Software.Drive;
using Google.Software.Gmail;
using IntoChat.Host.Http.OAuth;
using IntoChat.Kernel.Connections;
using IntoChat.Mcp;
using IntoChat.Provisioning.Http;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Secrets;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using ModelContextProtocol.Authentication;
using Orleans;
using Orleans.Runtime;
using Xunit;

namespace IntoChat.Tests.Unit;

public sealed class Stage08AuthAndMcpFacts
{
    [Fact]
    public async Task RingZeroSlotProxyHttpFilter_RejectsDisallowedSniHostFailClosed()
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var filter = new RingZeroSlotProxyHttpFilter(services);
        var builder = new TestHttpMessageHandlerBuilder(services)
        {
            PrimaryHandler = new StubOkHandler(),
        };
        filter.Configure(static _ => { })(builder);

        var chain = builder.Build();
        using var invoker = new HttpMessageInvoker(chain);

        using var disallowed = new HttpRequestMessage(HttpMethod.Get, "https://evil.example.com/steal");
        disallowed.Options.Set(SoftwareHttpClientExtensions.AllowedEgressSniHostsOptionKey, ["gmail.googleapis.com"]);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => invoker.SendAsync(disallowed, TestContext.Current.CancellationToken));

        using var allowed = new HttpRequestMessage(HttpMethod.Get, "https://gmail.googleapis.com/gmail/v1/users/me/threads");
        allowed.Options.Set(SoftwareHttpClientExtensions.AllowedEgressSniHostsOptionKey, ["gmail.googleapis.com"]);
        using var ok = await invoker.SendAsync(allowed, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task GrainVaultTokenCache_RoundTripsSealedTokensAcrossSimulatedRestart()
    {
        var store = new InMemorySealedTokenStore();
        var sealer = new PassThroughTestSealer();
        var ct = TestContext.Current.CancellationToken;

        var cacheBeforeRestart = new GrainVaultTokenCache("owner", "remote-mcp", sealer, store);
        await cacheBeforeRestart.StoreTokensAsync(new TokenContainer
        {
            AccessToken = "access-v18-test",
            RefreshToken = "refresh-v18-test",
            TokenType = "Bearer",
            ObtainedAt = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero),
        }, ct);

        Assert.NotNull(store.Current);

        var cacheAfterRestart = new GrainVaultTokenCache("owner", "remote-mcp", sealer, store);
        var restored = await cacheAfterRestart.GetTokensAsync(ct);

        Assert.NotNull(restored);
        Assert.Equal("access-v18-test", restored.AccessToken);
        Assert.Equal("refresh-v18-test", restored.RefreshToken);
    }

    [Fact]
    public async Task OAuthLoginRequests_DelegatesThroughCustomPendingLoginStore()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
        var store = new RecordingPendingLoginStore();
        var requests = new OAuthLoginRequests(Options.Create(new OAuthConnectionsOptions()), clock, store);

        var (state, verifier) = await requests.BeginAsync("owner/google/default", "google-oauth", null, "principal-1", "owner", ct);
        Assert.Equal(1, store.StoreCount);
        Assert.NotEmpty(verifier);

        var claimed = await requests.TryClaimAsync(state, ct);
        Assert.NotNull(claimed);
        Assert.Equal("owner/google/default", claimed.ConnectionKey);
        Assert.Equal(verifier, claimed.CodeVerifier);
        Assert.Null(await requests.TryClaimAsync(state, ct));
    }

    [Fact]
    public async Task OAuthLoginRequests_HandlesConcurrentDelayedAsyncStoreWithoutBlocking()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
        const int concurrency = 16;
        var store = new DelayedConcurrentPendingLoginStore(concurrency);
        var requests = new OAuthLoginRequests(
            Options.Create(new OAuthConnectionsOptions { PendingLoginCapacity = 64 }),
            clock,
            store);

        // All concurrent BeginAsync calls must overlap in flight simultaneously (proving non-blocking awaits).
        var beginTasks = Enumerable.Range(0, concurrency)
            .Select(i => requests.BeginAsync($"owner/google/conn-{i}", "google-oauth", null, $"principal-{i}", "owner", ct).AsTask())
            .ToArray();

        await store.AllBeginCallsInFlight.WaitAsync(TimeSpan.FromSeconds(5), ct);
        store.ReleaseBeginCalls();

        var begun = await Task.WhenAll(beginTasks);
        Assert.Equal(concurrency, begun.Select(b => b.State).Distinct(StringComparer.Ordinal).Count());

        // Concurrent TryClaimAsync calls must also overlap in flight and preserve single-use claim semantics.
        var claimTasks = begun
            .Select(b => requests.TryClaimAsync(b.State, ct).AsTask())
            .ToArray();

        await store.AllClaimCallsInFlight.WaitAsync(TimeSpan.FromSeconds(5), ct);
        store.ReleaseClaimCalls();

        var claimed = await Task.WhenAll(claimTasks);
        for (var i = 0; i < concurrency; i++)
        {
            Assert.NotNull(claimed[i]);
            Assert.Equal($"owner/google/conn-{i}", claimed[i]!.ConnectionKey);
            Assert.Equal(begun[i].CodeVerifier, claimed[i]!.CodeVerifier);
        }

        // Second claim for any already-claimed state must return null.
        store.ResetClaimGateForImmediateCompletion();
        Assert.Null(await requests.TryClaimAsync(begun[0].State, ct));
    }

    [Fact]
    public async Task OrleansOAuthPendingLoginStore_AwaitsGrainAndPropagatesCancellation()
    {
        var ct = TestContext.Current.CancellationToken;
        var grain = new FakeDelayedOAuthPendingLoginGrain();
        var store = new OrleansOAuthPendingLoginStore(new SingleGrainFactory(grain));
        var now = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        var login = new PendingLogin("owner/google/default", "google-oauth", "verifier-1", null, "principal-1", "owner", now.AddMinutes(10));

        // Round-trip async store and single-use claim through the "global" grain.
        Assert.True(await store.TryStoreAsync("state-1", login, 128, now, ct));
        var claimed = await store.TryClaimAsync("state-1", now, ct);
        Assert.NotNull(claimed);
        Assert.Equal(login.ConnectionKey, claimed.ConnectionKey);
        Assert.Equal(login.CodeVerifier, claimed.CodeVerifier);
        Assert.Null(await store.TryClaimAsync("state-1", now, ct));

        // In-flight cancellation must cancel the caller without blocking on the grain task.
        grain.BlockNextCall();
        using var cts = new CancellationTokenSource();
        var pendingStoreTask = store.TryStoreAsync("state-cancelled", login, 128, now, cts.Token).AsTask();
        Assert.False(pendingStoreTask.IsCompleted);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pendingStoreTask);
        grain.ReleaseBlockedCall();
    }

    [Fact]
    public async Task GoogleDriveAndGmailTools_ExposeInlineGridCraftAndApprovalGating()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder().Build();
        GoogleDriveSoftware.ConfigureServices(services, config);
        GmailSoftware.ConfigureServices(services, config);
        using var provider = services.BuildServiceProvider();
        var contributors = provider.GetServices<ISoftwareToolContributor>().ToArray();

        var drive = contributors.First(static c => c.DescribeTools().Any(static t => t.Name == "gdrive_open_inline"));
        var openArgs = JsonDocument.Parse("{\"fileName\":\"Q4.xlsx\",\"uri\":\"storage://gdrive/Q4.xlsx\"}").RootElement;
        var openResult = await drive.InvokeAsync(new BrainId("owner"), "gdrive_open_inline", openArgs, TestContext.Current.CancellationToken);
        Assert.Contains("\"kind\":\"embedded_app\"", openResult, StringComparison.Ordinal);
        Assert.Contains("\"appId\":\"gridcraft\"", openResult, StringComparison.Ordinal);

        var gmail = contributors.First(static c => c.DescribeTools().Any(static t => t.Name == "gmail_list_threads"));
        var tools = gmail.DescribeTools();
        Assert.Contains(tools, static t => t.Name == "gmail_list_threads" && !t.RequiresApproval);
        Assert.Contains(tools, static t => t.Name == "gmail_send_draft" && t.RequiresApproval);
    }

    private sealed class StubOkHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }

    private sealed class TestHttpMessageHandlerBuilder(IServiceProvider services) : HttpMessageHandlerBuilder
    {
        public override string? Name { get; set; } = "test";
        public override HttpMessageHandler PrimaryHandler { get; set; } = new StubOkHandler();
        public override IList<DelegatingHandler> AdditionalHandlers { get; } = [];
        public override IServiceProvider Services { get; } = services;
        public override HttpMessageHandler Build() => CreateHandlerPipeline(PrimaryHandler, AdditionalHandlers);
    }

    private sealed class InMemorySealedTokenStore : ISealedTokenStore
    {
        public SealedSecret? Current { get; private set; }
        public Task<SealedSecret?> LoadAsync(CancellationToken ct = default) => Task.FromResult(Current);
        public Task SaveAsync(SealedSecret secret, CancellationToken ct = default)
        {
            Current = secret;
            return Task.CompletedTask;
        }
    }

    private sealed class PassThroughTestSealer : ISecretSealer
    {
        public SealedSecret Seal(string name, string plaintext) => new() { KeyId = "test", Cipher = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(plaintext)) };
        public string Open(SealedSecret secret) => System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(secret.Cipher));
        public Task<SealedSecret> Seal(string brainId, string name, string plaintext) => Task.FromResult(Seal(name, plaintext));
        public Task<string> Open(string brainId, SealedSecret secret) => Task.FromResult(Open(secret));
        public SealedSecret SealContext(string account, string context, ReadOnlySpan<byte> plaintext) => new() { KeyId = "test", Cipher = Convert.ToBase64String(plaintext) };
        public byte[] OpenContext(string account, string context, SealedSecret secret) => Convert.FromBase64String(secret.Cipher);
    }

    private sealed class RecordingPendingLoginStore : IOAuthPendingLoginStore
    {
        private readonly Dictionary<string, PendingLogin> _items = new(StringComparer.Ordinal);
        public int StoreCount { get; private set; }

        public ValueTask<bool> TryStoreAsync(string state, PendingLogin login, int capacity, DateTimeOffset now, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            _ = capacity;
            _ = now;
            StoreCount++;
            _items[state] = login;
            return ValueTask.FromResult(true);
        }

        public ValueTask<PendingLogin?> TryClaimAsync(string state, DateTimeOffset now, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            _ = now;
            return ValueTask.FromResult(_items.Remove(state, out var found) ? found : null);
        }
    }

    private sealed class DelayedConcurrentPendingLoginStore(int expectedConcurrency) : IOAuthPendingLoginStore
    {
        private readonly ConcurrentDictionary<string, PendingLogin> _items = new(StringComparer.Ordinal);
        private readonly TaskCompletionSource _allBeginInFlight = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _releaseBegin = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _allClaimInFlight = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource _releaseClaim = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _inFlightBegins;
        private int _inFlightClaims;

        public Task AllBeginCallsInFlight => _allBeginInFlight.Task;
        public Task AllClaimCallsInFlight => _allClaimInFlight.Task;

        public void ReleaseBeginCalls() => _releaseBegin.TrySetResult();
        public void ReleaseClaimCalls() => _releaseClaim.TrySetResult();

        public void ResetClaimGateForImmediateCompletion()
        {
            var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            completed.TrySetResult();
            _releaseClaim = completed;
        }

        public async ValueTask<bool> TryStoreAsync(string state, PendingLogin login, int capacity, DateTimeOffset now, CancellationToken ct = default)
        {
            _ = capacity;
            _ = now;
            if (Interlocked.Increment(ref _inFlightBegins) >= expectedConcurrency)
            {
                _allBeginInFlight.TrySetResult();
            }

            await _releaseBegin.Task.WaitAsync(ct);
            _items[state] = login;
            return true;
        }

        public async ValueTask<PendingLogin?> TryClaimAsync(string state, DateTimeOffset now, CancellationToken ct = default)
        {
            _ = now;
            if (Interlocked.Increment(ref _inFlightClaims) >= expectedConcurrency)
            {
                _allClaimInFlight.TrySetResult();
            }

            await _releaseClaim.Task.WaitAsync(ct);
            return _items.TryRemove(state, out var found) ? found : null;
        }
    }

    private sealed class FakeDelayedOAuthPendingLoginGrain : IOAuthPendingLoginGrain
    {
        private readonly ConcurrentDictionary<string, OAuthPendingLoginRecord> _items = new(StringComparer.Ordinal);
        private TaskCompletionSource? _blocker;

        public void BlockNextCall() => _blocker = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void ReleaseBlockedCall() => _blocker?.TrySetResult();

        public async Task<bool> TryStoreAsync(string state, OAuthPendingLoginRecord login, int capacity, DateTimeOffset now)
        {
            _ = capacity;
            _ = now;
            if (_blocker is { } blocker)
            {
                await blocker.Task;
            }
            else
            {
                await Task.Yield();
            }

            _items[state] = login;
            return true;
        }

        public async Task<OAuthPendingLoginRecord?> TryClaimAsync(string state, DateTimeOffset now)
        {
            _ = now;
            await Task.Yield();
            return _items.TryRemove(state, out var found) ? found : null;
        }
    }

    private sealed class SingleGrainFactory(IOAuthPendingLoginGrain grain) : IGrainFactory
    {
        public TGrainInterface GetGrain<TGrainInterface>(string primaryKey, string? grainClassNamePrefix = null)
            where TGrainInterface : IGrainWithStringKey
        {
            Assert.Equal("global", primaryKey);
            return (TGrainInterface)(object)grain;
        }

        public TGrainInterface GetGrain<TGrainInterface>(Guid primaryKey, string? grainClassNamePrefix = null) where TGrainInterface : IGrainWithGuidKey => throw new NotSupportedException();
        public TGrainInterface GetGrain<TGrainInterface>(long primaryKey, string? grainClassNamePrefix = null) where TGrainInterface : IGrainWithIntegerKey => throw new NotSupportedException();
        public TGrainInterface GetGrain<TGrainInterface>(Guid primaryKey, string keyExtension, string? grainClassNamePrefix = null) where TGrainInterface : IGrainWithGuidCompoundKey => throw new NotSupportedException();
        public TGrainInterface GetGrain<TGrainInterface>(long primaryKey, string keyExtension, string? grainClassNamePrefix = null) where TGrainInterface : IGrainWithIntegerCompoundKey => throw new NotSupportedException();
        public IGrain GetGrain(Type grainInterfaceType, Guid grainPrimaryKey) => throw new NotSupportedException();
        public IGrain GetGrain(Type grainInterfaceType, long grainPrimaryKey) => throw new NotSupportedException();
        public IGrain GetGrain(Type grainInterfaceType, string grainPrimaryKey) => throw new NotSupportedException();
        public IGrain GetGrain(Type grainInterfaceType, Guid grainPrimaryKey, string keyExtension) => throw new NotSupportedException();
        public IGrain GetGrain(Type grainInterfaceType, long grainPrimaryKey, string keyExtension) => throw new NotSupportedException();
        public TGrainObserverInterface CreateObjectReference<TGrainObserverInterface>(IGrainObserver obj) where TGrainObserverInterface : IGrainObserver => throw new NotSupportedException();
        public void DeleteObjectReference<TGrainObserverInterface>(IGrainObserver obj) where TGrainObserverInterface : IGrainObserver => throw new NotSupportedException();
        public TGrainInterface GetGrain<TGrainInterface>(GrainId grainId) where TGrainInterface : IAddressable => throw new NotSupportedException();
        public IAddressable GetGrain(GrainId grainId) => throw new NotSupportedException();
        public IAddressable GetGrain(GrainId grainId, GrainInterfaceType interfaceType) => throw new NotSupportedException();
        public IAddressable GetGrain(Type grainInterfaceType, IdSpan grainPrimaryKey) => throw new NotSupportedException();
        public IAddressable GetGrain(Type grainInterfaceType, IdSpan grainPrimaryKey, string? grainClassNamePrefix) => throw new NotSupportedException();
    }
}
