using System.Net;
using System.Security.Claims;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Kernel;
using DigitalBrain.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Runtime.Http.Tests.Integration;

public sealed class JournalTailEndpointFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly NeuronId Publisher = NeuronId.Parse("b1/tail.counter/a");

    [Fact]
    public async Task TailWithoutASessionIs401AndAnotherBrainIs403()
    {
        using var history = new LockedHistory();
        await using var app = await Start(history);
        using var client = Client(app);

        var open = await client.GetAsync("/brains/b1/journal/tail", Ct);
        using var other = new HttpRequestMessage(HttpMethod.Get, "/brains/b2/journal/tail");
        other.Headers.Add("X-Test-Caller", "user");
        var denied = await client.SendAsync(other, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, open.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Fact]
    public async Task TwoSignalsAppendedWithinTheWindowArriveInOneEvent()
    {
        var clock = new DigitalBrain.Testing.TestClock(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
        using var history = new LockedHistory();
        history.Append(new Tick(1));
        await using var app = await Start(history, clock: clock);
        using var client = Client(app);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/brains/b1/journal/tail?since=0");
        request.Headers.Add("X-Test-Caller", "user");
        using var streamCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var responseTask = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, streamCts.Token);
        await clock.AdvanceWhenScheduledAsync(expectedDue: TimeSpan.FromMilliseconds(100), ct: Ct);
        using var response = await responseTask;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(streamCts.Token));

        var first = await NextEvent(reader);
        var second = await ReadBatchedSecondEventAsync(history, clock, reader);
        streamCts.Cancel();
        response.Dispose();

        AssertBatchedEvents(first, second);
    }

    private static async Task<(string Type, JsonDocument Data)> ReadBatchedSecondEventAsync(LockedHistory history, DigitalBrain.Testing.TestClock clock, StreamReader reader)
    {
        history.Append(new Tick(2));
        await clock.AdvanceWhenScheduledAsync(expectedDue: TimeSpan.FromMilliseconds(100), advanceBy: TimeSpan.FromMilliseconds(60), ct: Ct);
        history.Append(new Tick(3));
        await AsyncWait.EventuallyAsync(() => history.IdleCursor >= 3, ct: Ct);
        clock.Advance(TimeSpan.FromMilliseconds(40));
        return await NextEvent(reader);
    }

    private static void AssertBatchedEvents((string Type, JsonDocument Data) first, (string Type, JsonDocument Data) second)
    {
        Assert.Equal("journaled-signal", first.Type);
        Assert.Equal([1L], Sequences(first.Data));
        Assert.Equal("journaled-signal", second.Type);
        Assert.Equal([2L, 3L], Sequences(second.Data));
        var signal = second.Data.RootElement.GetProperty("signals")[0];
        Assert.Equal("tail.tick", signal.GetProperty("alias").GetString());
        Assert.Equal(Publisher.ToString(), signal.GetProperty("publisher").GetString());
        Assert.True(signal.TryGetProperty("at", out _));
        Assert.False(signal.TryGetProperty("signal", out _));
    }

    [Fact]
    public async Task MappingTheModuleSurfacesExposesTheTail()
    {
        using var history = new LockedHistory();
        history.Append(new Tick(1));
        await using var app = await Start(history, surfaces: true);
        using var client = Client(app);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/brains/b1/journal/tail");
        request.Headers.Add("X-Test-Caller", "user");
        using var streamCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, streamCts.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(streamCts.Token));

        var first = await NextEvent(reader);
        streamCts.Cancel();
        Assert.Equal([1L], Sequences(first.Data));
    }

    private static long[] Sequences(JsonDocument data)
        => [.. data.RootElement.GetProperty("signals").EnumerateArray().Select(item => item.GetProperty("seq").GetInt64())];

    private static async Task<(string Type, JsonDocument Data)> NextEvent(StreamReader reader)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        string? type = null;
        string? data = null;
        while (await reader.ReadLineAsync(timeout.Token) is { } line)
        {
            if (line.StartsWith("event: ", StringComparison.Ordinal)) { type = line[7..]; }
            else if (line.StartsWith("data: ", StringComparison.Ordinal)) { data = line[6..]; }
            else if (line.Length == 0 && data is not null) { return (type ?? "message", JsonDocument.Parse(data)); }
        }

        throw new InvalidOperationException("The stream ended.");
    }

    private static HttpClient Client(WebApplication app) => new() { BaseAddress = new Uri(app.Urls.First()) };

    private static async Task<WebApplication> Start(ISignalHistory history, bool surfaces = false, TimeProvider? clock = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development",
            ApplicationName = typeof(JournalTailEndpointFacts).Assembly.GetName().Name,
            ContentRootPath = Path.GetTempPath(),
        });
        builder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddKeyedSingleton<IIdentity>(Capability.Identity.V1Id, new TailFakeIdentity());
        builder.Services.AddSingleton<Func<BrainId, ISignalHistory>>(_ => history);
        if (clock is not null) { builder.Services.AddKeyedSingleton<TimeProvider>(typeof(JournalTailEndpoints), clock); }
        var app = builder.Build();
        app.Use(async (http, next) =>
        {
            if (http.Request.Headers.ContainsKey("X-Test-Caller"))
            {
                http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(SessionClaims.Principal, "ada")], "TestAuth"));
            }
            await next(http);
        });
        if (surfaces) { app.MapModuleHttpSurfaces(); }
        else { JournalTailEndpoints.Map(app); }
        await app.StartAsync();
        return app;
    }

    private sealed class LockedHistory : ISignalHistory, IDisposable
    {
        private readonly Lock _gate = new();
        private readonly InMemorySignalHistory _inner = new();
        private readonly SemaphoreSlim _appended = new(0);
        private long _idleCursor;

        public long IdleCursor => Volatile.Read(ref _idleCursor);

        public void Dispose() => _appended.Dispose();

        public void Append(Signal signal)
        {
            lock (_gate) { _inner.Append(Publisher, signal, DateTimeOffset.UtcNow); }
            _appended.Release();
        }

        public async IAsyncEnumerable<JournaledSignal> Watch(long since, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            var cursor = since;
            while (true)
            {
                var page = await Read(cursor, SignalPage.MaxLimit, ct);
                foreach (var item in page.Signals)
                {
                    cursor = item.Sequence;
                    yield return item;
                }

                if (page.Signals.Count == 0)
                {
                    Volatile.Write(ref _idleCursor, cursor);
                    await _appended.WaitAsync(ct);
                }
            }
        }

        public Task<SignalPage> Read(NeuronId publisher, long since, int limit, CancellationToken ct)
        {
            lock (_gate) { return _inner.Read(publisher, since, limit, ct); }
        }

        public Task<SignalPage> Read(long since, int limit, CancellationToken ct)
        {
            lock (_gate) { return _inner.Read(since, limit, ct); }
        }

        public Task<SignalPage> ReadTrace(string traceId, long since, int limit, CancellationToken ct)
        {
            lock (_gate) { return _inner.ReadTrace(traceId, since, limit, ct); }
        }
    }

    private sealed class TailFakeIdentity : IIdentity
    {
        public Task<Account?> ReadAccount(string accountId, CancellationToken cancellationToken = default) => Task.FromResult<Account?>(null);
        public Task<Account?> OwnerOfBrain(string brainId, CancellationToken cancellationToken = default) => Task.FromResult<Account?>(null);
        public Task EnsureAccount(Account account, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<BrainProvision> CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BrainProvision> EnsureBrain(Member owner, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BrainProvision> ProvisionOwner(Member owner, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> IsRegistered(string principalId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<BrainProvision> RegisterPrincipal(string principalId, string displayName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BrainProvision?> CompleteRegistration(string principalId, CancellationToken cancellationToken = default) => Task.FromResult<BrainProvision?>(null);
        public Task<IReadOnlyList<BrainEntry>> BrainsOf(string principalId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<BrainEntry>>([]);
        public Task<BrainKind> KindOf(string brainScopeId, CancellationToken cancellationToken = default) => Task.FromResult(BrainKind.Personal);
        public Task<bool> BrainExists(string brainScopeId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<Member?> Membership(string brainScopeId, string principalId, CancellationToken cancellationToken = default)
            => Task.FromResult<Member?>(brainScopeId != "b1" ? null : new Member { PrincipalId = principalId, AccountId = "account1", BrainId = brainScopeId, Role = MemberRole.Owner, DisplayName = "User", JoinedAt = DateTimeOffset.UtcNow });
        public Task<Member?> EnsureMember(Member member, CancellationToken cancellationToken = default) => Task.FromResult<Member?>(member);
        public Task RemoveMember(string brainScopeId, string accountId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RemovePrincipalMember(string brainScopeId, string principalId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}

[Signal("tail.tick")]
public sealed record Tick(int Value) : Signal;
