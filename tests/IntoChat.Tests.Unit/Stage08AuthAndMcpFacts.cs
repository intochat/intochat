using System.Net;
using System.Text.Json;
using Google.Software.Drive;
using Google.Software.Gmail;
using IntoChat.Host.Http.OAuth;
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
    public void OAuthLoginRequests_DelegatesThroughCustomPendingLoginStore()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
        var store = new RecordingPendingLoginStore();
        var requests = new OAuthLoginRequests(Options.Create(new OAuthConnectionsOptions()), clock, store);

        var (state, verifier) = requests.Begin("owner/google/default", "google-oauth", null, "principal-1", "owner");
        Assert.Equal(1, store.StoreCount);
        Assert.NotEmpty(verifier);

        Assert.True(requests.TryClaim(state, out var claimed));
        Assert.Equal("owner/google/default", claimed.ConnectionKey);
        Assert.Equal(verifier, claimed.CodeVerifier);
        Assert.False(requests.TryClaim(state, out _));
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

        public bool TryStore(string state, PendingLogin login, int capacity, DateTimeOffset now)
        {
            _ = capacity;
            _ = now;
            StoreCount++;
            _items[state] = login;
            return true;
        }

        public bool TryClaim(string state, DateTimeOffset now, out PendingLogin login)
        {
            _ = now;
            if (_items.Remove(state, out var found))
            {
                login = found;
                return true;
            }

            login = null!;
            return false;
        }
    }
}
