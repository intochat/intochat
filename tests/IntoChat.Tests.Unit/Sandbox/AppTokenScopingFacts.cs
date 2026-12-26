using System.Text.Json;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Confirmation;
using IntoChat.Sdk.Tools.Confirmation;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Kernel.Sandbox;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.AI.Ino;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host;
using IntoChat.Sdk.Sandbox.Wire;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.Tests.Unit.Sandbox;

[NeuronAlias("demo.widgets")]
public interface IDemoWidgetContract
{
    Task<string> ListWidgetsAsync(CancellationToken ct = default);

    [PersonOnly("Deleting widgets permanently mutates production state.")]
    Task DeleteWidgetAsync(string widgetId, CancellationToken ct = default);
}

[IntoChat.Access.Internal]
[NeuronAlias("demo.internal")]
public interface IDemoInternalContract
{
    Task SecretOpAsync();
}

public sealed class AppTokenScopingFacts
{
    private static AppTokenService CreateTokens(TimeProvider? time = null, int ttlMinutes = 30)
        => new(
            Options.Create(new SandboxOptions
            {
                TokenSigningMaterial = "unit-test-signing-material-32bytes!",
                TokenTtlMinutes = ttlMinutes,
            }),
            time);

    [Fact]
    public void ContractDiscoveryFindsNeuronContractInterfacesAndPersonOnlyMethods()
    {
        ContractCatalog.Register(
            ContractCatalog.Describe(typeof(IDemoWidgetContract)),
            ContractCatalog.Describe(typeof(IDemoInternalContract)),
            ContractCatalog.Describe(typeof(IBrainMemory)));
        var contracts = ContractCatalog.Discover();

        var demo = Assert.Single(contracts, c => c.FullName == typeof(IDemoWidgetContract).FullName);
        Assert.Equal("demo.widgets", demo.Alias);
        var listMethod = Assert.Single(demo.Methods, m => m.Name == nameof(IDemoWidgetContract.ListWidgetsAsync));
        Assert.False(listMethod.RequiresPersonApproval);
        var deleteMethod = Assert.Single(demo.Methods, m => m.Name == nameof(IDemoWidgetContract.DeleteWidgetAsync));
        Assert.True(deleteMethod.RequiresPersonApproval);
        Assert.Contains("mutates production state", deleteMethod.ApprovalReason, StringComparison.OrdinalIgnoreCase);

        // Internal and authority contracts are never exposed for orchestration discovery.
        Assert.DoesNotContain(contracts, c => c.FullName == typeof(IDemoInternalContract).FullName);
        Assert.DoesNotContain(contracts, c => c.FullName == typeof(IConfirmations).FullName);

        // Registered contracts (demo.widgets, ai.memory) are discoverable and filterable by alias.
        var scoped = ContractCatalog.Discover(filterAliases: ["demo.widgets", IBrainMemory.NeuronType]);
        Assert.Contains(scoped, c => c.FullName == typeof(IDemoWidgetContract).FullName);
        Assert.Contains(scoped, c => c.FullName == typeof(IBrainMemory).FullName);
        Assert.DoesNotContain(scoped, c => c.FullName == typeof(IDemoInternalContract).FullName);
    }

    [Fact]
    public void ScopedTokenRoundTripsAllowedContractsAndRejectsTampering()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 18, 0, 0, TimeSpan.Zero));
        var tokens = CreateTokens(clock);

        var scopedToken = tokens.IssueScoped(new BrainId("brain-1"), "orch-abc123", ["ai.memory", "github", "github"]);
        Assert.True(tokens.TryVerify(scopedToken, out var verified));
        Assert.NotNull(verified);
        Assert.True(verified.IsScoped);
        Assert.Equal("brain-1", verified.BrainId);
        Assert.Equal("orch-abc123", verified.AppKey);
        Assert.NotNull(verified.AllowedContracts);
        Assert.Equal(["ai.memory", "github"], verified.AllowedContracts);

        // Tampering with the payload to widen AllowedContracts breaks the HMAC signature.
        var parts = scopedToken.Split('.');
        Assert.Equal(2, parts.Length);
        var forgedPayload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            BrainId = "brain-1",
            AppKey = "orch-abc123",
            ExpiresUnix = clock.GetUtcNow().AddMinutes(10).ToUnixTimeSeconds(),
            AllowedContracts = new[] { "github", "ai.memory", "gmail", "files" },
        });
        var forgedSegment = Convert.ToBase64String(forgedPayload).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var tamperedToken = $"{forgedSegment}.{parts[1]}";
        Assert.False(tokens.TryVerify(tamperedToken, out _));

        // Expiration invalidates the scoped token.
        clock.Advance(TimeSpan.FromMinutes(31));
        Assert.False(tokens.TryVerify(scopedToken, out _));
    }

    [Fact]
    public void UnscopedLegacyTokenRemainsUnscopedAndAuthorityScopeMintingIsRefused()
    {
        var tokens = CreateTokens();

        var legacy = tokens.Issue("brain-1", "app-legacy");
        Assert.True(tokens.TryVerify(legacy, out var verified));
        Assert.NotNull(verified);
        Assert.False(verified.IsScoped);
        Assert.Null(verified.AllowedContracts);

        Assert.Throws<UnauthorizedAccessException>(() =>
            tokens.IssueScoped(new BrainId("brain-1"), "orch-bad", ["ai.memory", typeof(IConfirmations).FullName!]));
    }

    [Fact]
    public async Task SandboxEdgeEndpointsRejectsOutOfScopeContractsWith403AndAllowsGrantedScope()
    {
        ContractCatalog.Register(ContractCatalog.Describe(typeof(IDemoWidgetContract)));
        var tokens = CreateTokens();
        var token = tokens.IssueScoped(new BrainId("brain-scope"), "orch-run-1", ["demo.widgets", IBrainMemory.NeuronType]);
        Assert.True(tokens.TryVerify(token, out var identity));
        Assert.NotNull(identity);

        // In-scope contracts pass scope enforcement.
        SandboxEdgeEndpoints.EnforceTokenScope(identity, typeof(IBrainMemory).FullName!);
        SandboxEdgeEndpoints.EnforceTokenScope(identity, typeof(IDemoWidgetContract).FullName!);
        SandboxEdgeEndpoints.EnforceTokenScope(identity, IBrainMemory.NeuronType);
        SandboxEdgeEndpoints.EnforceTokenScope(identity, "demo.widgets");

        // Out-of-scope contracts are rejected with 403 Forbidden by InvokeEdgeAsync.
        var services = new ServiceCollection().BuildServiceProvider();

        string[] disallowedContracts =
        [
            typeof(IConfirmations).FullName!,
            "ungranted.contract",
            "files",
        ];

        foreach (var disallowed in disallowedContracts)
        {
            var outcome = await SandboxEdgeEndpoints.InvokeEdgeAsync(
                identity,
                new SandboxInvokeRequest(disallowed, "Read", null, "[]"),
                services,
                TestContext.Current.CancellationToken);

            Assert.Equal(StatusCodes.Status403Forbidden, outcome.StatusCode);
            Assert.NotNull(outcome.Response.Error);
        }

        // Empty-scope token denies every contract invocation.
        var emptyToken = tokens.IssueScoped(new BrainId("brain-scope"), "orch-run-empty", []);
        Assert.True(tokens.TryVerify(emptyToken, out var emptyIdentity));
        var emptyOutcome = await SandboxEdgeEndpoints.InvokeEdgeAsync(
            emptyIdentity!,
            new SandboxInvokeRequest(typeof(IBrainMemory).FullName!, nameof(IBrainMemory.SearchMemory), null, "[]"),
            services,
            TestContext.Current.CancellationToken);
        Assert.Equal(StatusCodes.Status403Forbidden, emptyOutcome.StatusCode);
    }
}
