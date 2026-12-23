using System.Net;
using System.Text;
using IntoChat.Capabilities.Connections.Integrations;
using IntoChat.Apps.Settings.Sections;
using IntoChat.Modules.AI;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.Apps;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.Tests.Unit.Modules.AI.Models;

public sealed class CloudOffloadFallbackFacts
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ModelCatalog_ResolveCloudFallbackAsync_RoutesToCloudComputeProxyWhenEntitled()
    {
        var clock = new FakeTimeProvider(Now);
        var jwt = BuildUnsignedTestJwt(Now.AddMinutes(10).ToUnixTimeSeconds(), quotaMicros: 5_000_000L, tier: "pro");
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IntoChatOS:Cloud:BaseUrl"] = "https://cloud.intochat.io",
            ["IntoChatOS:Cloud:ComputeEntitlementToken"] = jwt,
        }).Build();

        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(config)
            .AddSingleton<TimeProvider>(clock)
            .BuildServiceProvider();

        var catalog = new ModelCatalog(services, new StaticOptionsMonitor(new AiRuntimeOptions()));
        var resolved = await catalog.ResolveCloudFallbackAsync(null, ModelRole.Chat, null, requiresTools: true, "qwen3:14b", "oom", TestContext.Current.CancellationToken);

        Assert.Equal(AiProvider.OpenAICompatible, resolved.Provider);
        Assert.Equal("cloud-pro", resolved.Model);
        Assert.Equal("https://cloud.intochat.io/compute/v1", resolved.Endpoint);
        Assert.Equal("cloud-v1", resolved.Revision);
    }

    [Fact]
    public void TryReadEntitlementHint_RejectsExpiredOrExhaustedTokensForByoFallback()
    {
        var clock = new FakeTimeProvider(Now);
        var valid = BuildUnsignedTestJwt(Now.AddMinutes(5).ToUnixTimeSeconds(), 1_500L, "pro");
        Assert.True(ModelCatalog.TryReadEntitlementHint(valid, clock, out var quota, out var tier));
        Assert.Equal(1_500L, quota);
        Assert.Equal("pro", tier);

        var expired = BuildUnsignedTestJwt(Now.AddMinutes(-1).ToUnixTimeSeconds(), 1_500L, "pro");
        Assert.False(ModelCatalog.TryReadEntitlementHint(expired, clock, out _, out _));

        var exhausted = BuildUnsignedTestJwt(Now.AddMinutes(5).ToUnixTimeSeconds(), 0L, "pro");
        Assert.True(ModelCatalog.TryReadEntitlementHint(exhausted, clock, out var zeroQuota, out _));
        Assert.Equal(0L, zeroQuota);
    }

    [Fact]
    public async Task ModelCatalog_ResolveCloudFallbackAsync_FallsBackAwayFromCloudWhenQuotaZeroOrExpired()
    {
        var clock = new FakeTimeProvider(Now);
        await AssertFallsBackAwayFromCloudAsync(BuildUnsignedTestJwt(Now.AddMinutes(10).ToUnixTimeSeconds(), 0L, "pro"), clock);
        await AssertFallsBackAwayFromCloudAsync(BuildUnsignedTestJwt(Now.AddMinutes(-2).ToUnixTimeSeconds(), 5_000_000L, "pro"), clock);
    }

    private static async Task AssertFallsBackAwayFromCloudAsync(string jwt, TimeProvider clock)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IntoChatOS:Cloud:BaseUrl"] = "https://cloud.intochat.io",
            ["IntoChatOS:Cloud:ComputeEntitlementToken"] = jwt,
        }).Build();
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(config).AddSingleton(clock).AddSingleton<IAiCredentials>(new StubAiCredentials()).BuildServiceProvider();
        var catalog = new ModelCatalog(services, new StaticOptionsMonitor(new AiRuntimeOptions()));
        Assert.Null(catalog.TryResolveEntitledCloudProxy(ModelRole.Chat));
        try
        {
            var resolved = await catalog.ResolveCloudFallbackAsync(null, ModelRole.Chat, null, true, "qwen3:14b", "oom", TestContext.Current.CancellationToken);
            Assert.NotEqual("cloud-v1", resolved.Revision);
            Assert.DoesNotContain("/compute/v1", resolved.Endpoint ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }
        catch (NoProviderConfiguredException ex) { _ = ex; }
    }

    [Fact]
    public async Task CloudBillingSyncClient_SyncAsync_PopulatesVariablesFromUsageAndMintEndpoints()
    {
        using var http = new HttpClient(new StubBillingHandler());
        var client = new CloudBillingSyncClient(http);
        var snapshot = await client.SyncAsync(new Uri("https://cloud.intochat.io"), "sess-tok", TestContext.Current.CancellationToken);
        var vars = CloudBillingSyncClient.ApplyToVariables(null, snapshot);

        Assert.Equal("pro", snapshot.Tier);
        Assert.Equal(3_000_000L, snapshot.RemainingMicros);
        Assert.Equal("ent-minted-jwt", snapshot.ComputeEntitlementToken);
        Assert.Contains(vars, static v => v.Key == "cloud.billing.tier" && v.Value == "pro");
        Assert.Contains(vars, static v => v.Key == "cloud.billing.quota_remaining_micros" && v.Value == "3000000");
        Assert.Contains(vars, static v => v.Key == "cloud.billing.entitlement_token" && v.Value == "ent-minted-jwt");
    }

    private sealed class StubBillingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.RequestUri!.AbsolutePath.EndsWith("/mint", StringComparison.Ordinal)
                ? "{\"token\":\"ent-minted-jwt\",\"expiresAt\":\"2026-12-21T14:15:00Z\"}"
                : "{\"accountId\":\"acc-1\",\"orgId\":\"org-1\",\"tier\":\"pro\",\"status\":\"Active\",\"periodKey\":\"2026-12\",\"usedMicros\":7000000,\"monthlyAllowanceMicros\":10000000,\"remainingMicros\":3000000,\"utilizationRatio\":0.7,\"softWarningReached\":false,\"hardStopReached\":false,\"byoKeyFallbackRecommended\":false}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    [Fact]
    public void AiSection_CloudSubscriptionSyncView_Reflects80PercentSoftAnd100PercentHardThresholds()
    {
        var softState = new ModelsBillingSettingsState(Variables:
        [
            new UserVariableEntry("cloud.billing.tier", "Pro"),
            new UserVariableEntry("cloud.billing.quota_remaining_micros", "3000000"),
            new UserVariableEntry("cloud.billing.usage_ratio", "0.85"),
        ]);
        var softView = AiSection.CloudSubscriptionSyncView.FromState(softState);
        Assert.Equal("Tier: Pro", softView.TierLabel);
        Assert.Equal("Soft warning (80%+)", softView.StatusLabel);
        Assert.Contains("$3.00", softView.QuotaSummary, StringComparison.Ordinal);

        var hardState = new ModelsBillingSettingsState(Variables:
        [
            new UserVariableEntry("cloud.billing.tier", "Pro"),
            new UserVariableEntry("cloud.billing.quota_remaining_micros", "0"),
            new UserVariableEntry("cloud.billing.usage_ratio", "1.0"),
        ]);
        var hardView = AiSection.CloudSubscriptionSyncView.FromState(hardState);
        Assert.Equal("Hard stop (BYO fallback)", hardView.StatusLabel);
    }

    private static string BuildUnsignedTestJwt(long exp, long quotaMicros, string tier)
    {
        var h = EncodeB64("{\"alg\":\"ES256\",\"kid\":\"k1\",\"typ\":\"JWT\"}");
        var p = EncodeB64($"{{\"iss\":\"intochat-cloud\",\"sub\":\"acc-1\",\"org\":\"org-1\",\"tier\":\"{tier}\",\"scopes\":[\"frontier_inference\"],\"quota_remaining_micros\":{quotaMicros},\"exp\":{exp}}}");
        return $"{h}.{p}.{EncodeB64("sig")}";
    }

    private static string EncodeB64(string text)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class StubAiCredentials : IAiCredentials
    {
        public Task<IntegrationSnapshot> StatusOf(string id, CancellationToken ct = default)
            => Task.FromResult(new IntegrationSnapshot { IntegrationId = id, Status = IntegrationStatus.Unconfigured });
        public Task<long> GenerationOf(string id, CancellationToken ct = default) => Task.FromResult(0L);
        public Task<ReleasedIntegration> MaterializeAsync(string id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string> ReleaseSecretAsync(string id, string field, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string?> BrainKey(string brainId, AiProvider provider, CancellationToken ct = default) => Task.FromResult<string?>(null);
    }

    private sealed class StaticOptionsMonitor(AiRuntimeOptions current) : IOptionsMonitor<AiRuntimeOptions>
    {
        public AiRuntimeOptions CurrentValue => current;
        public AiRuntimeOptions Get(string? name) => current;
        public IDisposable? OnChange(Action<AiRuntimeOptions, string?> listener) => null;
    }
}
