using System.Reflection;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Software.Marketplace.Contracts.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Features;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using Orleans;
using Orleans.Runtime;
using Orleans.Serialization.Invocation;
using Xunit;

namespace IntoChat.Tests.Unit.Marketplace;

public sealed class MarketplaceWriteGuardFacts
{
    private static readonly MethodInfo UpsertMethod = typeof(IMarketplace).GetMethod(nameof(IMarketplace.Upsert))!;
    private static readonly MethodInfo RemoveMethod = typeof(IMarketplace).GetMethod(nameof(IMarketplace.Remove))!;

    [Fact]
    public async Task Upsert_AllowsMarketplaceScreen_ForInstalledPublisher()
    {
        var guard = new MarketplaceWriteGuard(new FeatureCatalog([]));
        var listing = new MarketplaceListing("installed", new AppSource.Brain("GitHub", "github"), "github", "GitHub", "GitHub connector", "1.6.0", null);
        var ctx = new FakeContext(
            new FakeMarketplace(),
            GrainId.Create("app.marketplace", "owner/main"),
            UpsertMethod,
            [listing]);

        await guard.Invoke(ctx);

        Assert.True(ctx.Invoked);
    }

    [Fact]
    public async Task Remove_AllowsMarketplaceScreen_ForInstalledPublisher()
    {
        var listing = new MarketplaceListing("installed", new AppSource.Brain("GitHub", "github"), "github", "GitHub", "GitHub connector", "1.6.0", null);
        var guard = new MarketplaceWriteGuard(new FeatureCatalog([]));
        var ctx = new FakeContext(
            new FakeMarketplace(listing),
            GrainId.Create("app.marketplace", "owner/main"),
            RemoveMethod,
            ["installed", "github"]);

        await guard.Invoke(ctx);

        Assert.True(ctx.Invoked);
    }

    [Fact]
    public async Task Upsert_RejectsNonMarketplaceGrain_ForInstalledPublisher()
    {
        var guard = new MarketplaceWriteGuard(new FeatureCatalog([]));
        var listing = new MarketplaceListing("installed", new AppSource.Brain("GitHub", "github"), "github", "GitHub", "GitHub connector", "1.6.0", null);
        var ctx = new FakeContext(
            new FakeMarketplace(),
            GrainId.Create("app.other", "owner/main"),
            UpsertMethod,
            [listing]);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => guard.Invoke(ctx));
        Assert.False(ctx.Invoked);
    }

    [Fact]
    public async Task Upsert_RejectsMarketplaceScreen_ForNonInstalledPublisher()
    {
        var guard = new MarketplaceWriteGuard(new FeatureCatalog([]));
        var listing = new MarketplaceListing("acme", new AppSource.Brain("acme", "widget"), "widget", "Widget", "Widget app", "1.0.0", null);
        var ctx = new FakeContext(
            new FakeMarketplace(),
            GrainId.Create("app.marketplace", "owner/main"),
            UpsertMethod,
            [listing]);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => guard.Invoke(ctx));
        Assert.False(ctx.Invoked);
    }

    private sealed class FakeMarketplace(MarketplaceListing? existing = null) : IMarketplace
    {
        public Task<MarketplaceListing[]> List() => Task.FromResult(existing is null ? Array.Empty<MarketplaceListing>() : [existing]);
        public Task<MarketplaceListing?> Read(string publisher, string name) => Task.FromResult(existing);
        public Task Upsert(MarketplaceListing listing) => Task.CompletedTask;
        public Task Remove(string publisher, string name) => Task.CompletedTask;
        public Task<PublicProfileMetadata?> ReadPublicProfile(string handle) => Task.FromResult<PublicProfileMetadata?>(null);
        public Task<PublicProfileMetadata[]> SearchPublicProfiles(string prefix, int take = 10) => Task.FromResult(Array.Empty<PublicProfileMetadata>());
        public Task UpsertPublicProfile(PublicProfileMetadata profile) => Task.CompletedTask;
    }

    private sealed class FakeContext(
        IMarketplace grain,
        GrainId? sourceId,
        MethodInfo interfaceMethod,
        object?[] args) : IIncomingGrainCallContext
    {
        public bool Invoked { get; private set; }
        public object Grain => grain;
        public IAddressable? Target => grain;
        public GrainId? SourceId => sourceId;
        public GrainId TargetId => GrainId.Create("apps.marketplace", IMarketplace.Key);
        public GrainInterfaceType InterfaceType => default;
        public string InterfaceName => nameof(IMarketplace);
        public string MethodName => interfaceMethod.Name;
        public IInvokable Request { get; } = new FakeRequest(args);
        public IGrainContext TargetContext => throw new NotSupportedException();
        public MethodInfo ImplementationMethod => interfaceMethod;
        public MethodInfo InterfaceMethod => interfaceMethod;
        public object? Result { get; set; }
        public Response? Response { get; set; }

        public Task Invoke()
        {
            Invoked = true;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeRequest(object?[] args) : IInvokable
    {
        public int GetArgumentCount() => args.Length;
        public object? GetArgument(int index) => args[index];
        public void SetArgument(int index, object value) => args[index] = value;
        public string GetMethodName() => string.Empty;
        public string GetInterfaceName() => string.Empty;
        public string GetActivityName() => string.Empty;
        public Type GetInterfaceType() => typeof(IMarketplace);
        public MethodInfo GetMethod() => throw new NotSupportedException();
        public object? GetTarget() => null;
        public void SetTarget(ITargetHolder holder) { }
        public ValueTask<Response> Invoke() => throw new NotSupportedException();
        public void Dispose() { }
    }
}
