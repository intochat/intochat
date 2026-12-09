using System.Reflection;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Testing;
using IntoChat.CreativeStudio;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Runtime;
using Orleans.Serialization.Invocation;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Marketplace;

public sealed class MarketplaceAuthorizationFacts
{
    private static readonly NeuronId MarketplaceId = new(new BrainId("system"), "apps.marketplace", "main");

    private static ExperienceBundle CreateExperienceBundle(string publisher, string experienceId, string title = "Sample Experience")
    {
        var manifest = new ExperienceManifest(
            ExperienceId: experienceId,
            Publisher: publisher,
            Version: "1.0.0",
            Title: title,
            Summary: "Test experience bundle",
            Icon: "sparkles",
            Category: "Experience",
            ScreenAppKeys: [],
            RequiredContracts: ["conversation"],
            Sha256: string.Empty,
            ScriptCount: 1,
            FeatureCount: 0,
            OwnerRuleCount: 0,
            IsPublic: true);

        return new ExperienceBundle(
            Manifest: manifest,
            Scripts: [new ExperienceBehaviorScript("sample/script", "await Task.CompletedTask;")],
            FeatureFiles: [],
            OwnerRules: []).WithComputedDigest();
    }

    private static (ServiceProvider Services, TestOS Os, IMarketplace Marketplace) CreateHarness()
    {
        var services = new ServiceCollection()
            .AddSingleton(new FeatureCatalog([typeof(AppsModule).Assembly]))
            .AddSingleton(new ShippedExperienceRegistration(CreativeStudioExperience.ToExperienceBundle()))
            .BuildServiceProvider();

        var os = TestOS.Local(o => o.Services = services).RegisterCatalog();
        var marketplace = os.Get<IMarketplace>(MarketplaceId);
        return (services, os, marketplace);
    }

    [Fact]
    public async Task UpsertExperience_EnforcesFailClosedCallerAndPublisherOwnership()
    {
        var (services, os, marketplace) = CreateHarness();
        await using var _ = os;
        using var __ = services;

        var aliceBundle = CreateExperienceBundle("acct-alice", "acct-alice/my-exp");

        // Null caller (unentered) must be rejected.
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertExperience(aliceBundle));

        // Blank-account Actor.Person must be rejected (no unauthenticated bypass).
        using (os.Edge.Enter(os.Edge.Person("alice", "", new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertExperience(aliceBundle));
        }

        // Actor.App must be rejected.
        using (os.Edge.Enter(os.Edge.App("my-app", new Actor.Person("alice", "acct-alice"), new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertExperience(aliceBundle));
        }

        // Actor.Agent must be rejected.
        using (os.Edge.Enter(os.Edge.Agent(new Actor.Person("alice", "acct-alice"), new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertExperience(aliceBundle));
        }

        // Spoofing reserved "into-chat" or shipped "os" publisher as a person must be rejected.
        using (os.Edge.Enter(os.Edge.Person("alice", "acct-alice", new BrainId("alice"))))
        {
            var intoChatSpoof = CreateExperienceBundle("into-chat", "into-chat/spoofed");
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertExperience(intoChatSpoof));

            var intoChatPrefixSpoof = CreateExperienceBundle("acct-alice", "into-chat/spoofed-id");
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertExperience(intoChatPrefixSpoof));

            var osSpoof = CreateExperienceBundle(ShippedApps.Publisher, $"{ShippedApps.Publisher}/spoofed");
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertExperience(osSpoof));

            var otherPublisher = CreateExperienceBundle("acct-bob", "acct-bob/not-mine");
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertExperience(otherPublisher));

            // Real authenticated Actor.Person publishing under their own account succeeds.
            await marketplace.UpsertExperience(aliceBundle);
            var stored = await marketplace.ReadExperience("acct-alice/my-exp");
            Assert.NotNull(stored);
            Assert.Equal("acct-alice", stored!.Manifest.Publisher);
            Assert.Equal(64, stored.Sha256.Length);
        }
    }

    [Fact]
    public async Task RemoveExperience_EnforcesFailClosedCallerAndReservedPublisherImmutability()
    {
        var (services, os, marketplace) = CreateHarness();
        await using var _ = os;
        using var __ = services;

        var aliceBundle = CreateExperienceBundle("acct-alice", "acct-alice/removable");
        using (os.Edge.Enter(os.Edge.Person("alice", "acct-alice", new BrainId("alice"))))
        {
            await marketplace.UpsertExperience(aliceBundle);
        }

        // Unauthenticated, blank account, App, Agent, and other Person cannot remove it.
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.RemoveExperience("acct-alice/removable"));

        using (os.Edge.Enter(os.Edge.Person("alice", "", new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.RemoveExperience("acct-alice/removable"));
        }

        using (os.Edge.Enter(os.Edge.App("my-app", new Actor.Person("alice", "acct-alice"), new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.RemoveExperience("acct-alice/removable"));
        }

        using (os.Edge.Enter(os.Edge.Agent(new Actor.Person("alice", "acct-alice"), new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.RemoveExperience("acct-alice/removable"));
        }

        using (os.Edge.Enter(os.Edge.Person("bob", "acct-bob", new BrainId("bob"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.RemoveExperience("acct-alice/removable"));
        }

        // Reserved shipped Experiences cannot be removed by a person caller.
        using (os.Edge.Enter(os.Edge.Person("alice", "acct-alice", new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.RemoveExperience(CreativeStudioExperience.Id));

            // Owner removes their own Experience cleanly.
            await marketplace.RemoveExperience("acct-alice/removable");
            Assert.Null(await marketplace.ReadExperience("acct-alice/removable"));
        }
    }

    [Fact]
    public async Task UpsertPublicProfile_RejectsCrossBrainSpoofingBlankAccountReservedHandlesAndHijacking()
    {
        var (services, os, marketplace) = CreateHarness();
        await using var _ = os;
        using var __ = services;

        var aliceProfile = new PublicProfileMetadata("alice", "alice", "Alice", "Builder", string.Empty, []);

        // Null caller must be rejected.
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertPublicProfile(aliceProfile));

        // Blank-account Actor.Person must be rejected.
        using (os.Edge.Enter(os.Edge.Person("alice", "", new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertPublicProfile(aliceProfile));
        }

        // Actor.App and Actor.Agent must be rejected even with matching BrainId.
        using (os.Edge.Enter(os.Edge.App("my-app", new Actor.Person("alice", "acct-alice"), new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertPublicProfile(aliceProfile));
        }

        using (os.Edge.Enter(os.Edge.Agent(new Actor.Person("alice", "acct-alice"), new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertPublicProfile(aliceProfile));
        }

        // Reserved handles cannot be claimed.
        using (os.Edge.Enter(os.Edge.Person("alice", "acct-alice", new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                marketplace.UpsertPublicProfile(aliceProfile with { Handle = "into-chat" }));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                marketplace.UpsertPublicProfile(aliceProfile with { Handle = ShippedApps.Publisher }));

            // Legitimate owner claims handle "alice".
            await marketplace.UpsertPublicProfile(aliceProfile);
            var stored = await marketplace.ReadPublicProfile("alice");
            Assert.NotNull(stored);
            Assert.Equal("alice", stored!.BrainId);
        }

        // Another brain cannot spoof Alice's BrainId or hijack Alice's handle under Bob's BrainId.
        using (os.Edge.Enter(os.Edge.Person("bob", "acct-bob", new BrainId("bob"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                marketplace.UpsertPublicProfile(new PublicProfileMetadata("bob", "alice", "Spoof", string.Empty, string.Empty, [])));

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                marketplace.UpsertPublicProfile(new PublicProfileMetadata("alice", "bob", "Hijack", string.Empty, string.Empty, [])));
        }
    }

    [Fact]
    public async Task SearchPublicProfilesMatchesOnlyTheTypedPrefix()
    {
        var (services, os, marketplace) = CreateHarness();
        await using var _ = os;
        using var __ = services;

        using (os.Edge.Enter(os.Edge.Person("alice", "acct-alice", new BrainId("alice"))))
        {
            await marketplace.UpsertPublicProfile(new PublicProfileMetadata("alice", "alice", "Alice", "bio", string.Empty, []));
        }

        using (os.Edge.Enter(os.Edge.Person("carol", "acct-carol", new BrainId("carol"))))
        {
            await marketplace.UpsertPublicProfile(new PublicProfileMetadata("alicia", "carol", "Alicia", string.Empty, string.Empty, []));
        }

        using (os.Edge.Enter(os.Edge.Person("bob", "acct-bob", new BrainId("bob"))))
        {
            await marketplace.UpsertPublicProfile(new PublicProfileMetadata("bob", "bob", "Bob", string.Empty, string.Empty, []));
            Assert.Equal(["alice", "alicia"], (await marketplace.SearchPublicProfiles("ALI")).Select(static p => p.Handle));
            Assert.Empty(await marketplace.SearchPublicProfiles("x"));
            Assert.Empty(await marketplace.SearchPublicProfiles(string.Empty));
        }
    }

    [Fact]
    public async Task MarketplaceWriteGuard_BlocksReservedExperienceWritesForNonKernelNonModuleCallers()
    {
        RuntimeProtocol.Register(MarketplaceContractsJson.Default);
        var catalog = new FeatureCatalog([typeof(AppsModule).Assembly]);
        var ambient = new MutableCallerAmbient();
        var sp = new ServiceCollection()
            .AddSingleton<ICallerAmbient>(ambient)
            .BuildServiceProvider();
        using var _ = sp;

        var guard = new MarketplaceWriteGuard(catalog, sp);
        var reservedBundle = CreateExperienceBundle("into-chat", "into-chat/software-engineering");
        var targetGrainId = GrainId.Create("apps.marketplace", IMarketplace.Key);
        var upsertMethod = typeof(IMarketplace).GetMethod(nameof(IMarketplace.UpsertExperience))!;
        var removeMethod = typeof(IMarketplace).GetMethod(nameof(IMarketplace.RemoveExperience))!;

        // Non-kernel / non-module (person or null) caller is blocked by MarketplaceWriteGuard.
        ambient.Current = null;
        var nullCtx = new MarketplaceGrainCallContext(targetGrainId, upsertMethod, [reservedBundle]);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => guard.Invoke(nullCtx));
        Assert.False(nullCtx.Invoked);

        ambient.Current = IntoChat.OS.Tests.TestEdge.Authority.Person("alice", "acct-alice", new BrainId("alice"));
        var personCtx = new MarketplaceGrainCallContext(targetGrainId, upsertMethod, [reservedBundle]);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => guard.Invoke(personCtx));
        Assert.False(personCtx.Invoked);

        var removeCtx = new MarketplaceGrainCallContext(targetGrainId, removeMethod, ["into-chat/software-engineering"]);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => guard.Invoke(removeCtx));
        Assert.False(removeCtx.Invoked);

        // Kernel caller is allowed through.
        ambient.Current = IntoChat.OS.Tests.TestEdge.Authority.Kernel(new BrainId("system"));
        var kernelCtx = new MarketplaceGrainCallContext(targetGrainId, upsertMethod, [reservedBundle]);
        await guard.Invoke(kernelCtx);
        Assert.True(kernelCtx.Invoked);

        // Module caller is allowed through.
        ambient.Current = IntoChat.OS.Tests.TestEdge.Authority.Module("apps.marketplace", new BrainId("system"));
        var moduleCtx = new MarketplaceGrainCallContext(targetGrainId, removeMethod, ["into-chat/software-engineering"]);
        await guard.Invoke(moduleCtx);
        Assert.True(moduleCtx.Invoked);
    }

    private sealed class MutableCallerAmbient : ICallerAmbient
    {
        public Caller? Current { get; set; }
    }

    private sealed class MarketplaceGrainCallContext : IIncomingGrainCallContext
    {
        private readonly DummyMarketplaceGrain _grain = new();

        public MarketplaceGrainCallContext(GrainId targetId, MethodInfo method, object?[] arguments)
        {
            TargetId = targetId;
            InterfaceMethod = method;
            var proxy = DispatchProxy.Create<IInvokable, InvokableProxy>();
            ((InvokableProxy)(object)proxy).Arguments = arguments;
            Request = proxy;
        }

        public bool Invoked { get; private set; }
        public GrainId TargetId { get; }
        public GrainId? SourceId => null;
        public string InterfaceName => typeof(IMarketplace).FullName!;
        public string MethodName => InterfaceMethod.Name;
        public object Grain => _grain;
        public IInvokable Request { get; }
        public object? Result { get; set; }
        public Response? Response { get; set; }
        public MethodInfo InterfaceMethod { get; }
        public MethodInfo ImplementationMethod => InterfaceMethod;
        public IGrainContext TargetContext => null!;
        public GrainInterfaceType InterfaceType => default;

        public Task Invoke()
        {
            Invoked = true;
            return Task.CompletedTask;
        }
    }

    private sealed class DummyMarketplaceGrain : IMarketplace
    {
        public Task<MarketplaceListing[]> List() => Task.FromResult<MarketplaceListing[]>([]);
        public Task<MarketplaceListing?> Read(string publisher, string name) => Task.FromResult<MarketplaceListing?>(null);
        public Task Upsert(MarketplaceListing listing) => Task.CompletedTask;
        public Task Remove(string publisher, string name) => Task.CompletedTask;
        public Task<ExperienceManifest[]> ListExperiences() => Task.FromResult<ExperienceManifest[]>([]);
        public Task<ExperienceBundle?> ReadExperience(string experienceId) => Task.FromResult<ExperienceBundle?>(null);
        public Task UpsertExperience(ExperienceBundle bundle) => Task.CompletedTask;
        public Task RemoveExperience(string experienceId) => Task.CompletedTask;
        public Task<PublicProfileMetadata?> ReadPublicProfile(string handle) => Task.FromResult<PublicProfileMetadata?>(null);
        public Task<PublicProfileMetadata[]> SearchPublicProfiles(string prefix, int take = 10) => Task.FromResult(Array.Empty<PublicProfileMetadata>());
        public Task UpsertPublicProfile(PublicProfileMetadata profile) => Task.CompletedTask;
    }

    public class InvokableProxy : DispatchProxy
    {
        public object?[] Arguments { get; set; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
        {
            "GetArgumentCount" => Arguments.Length,
            "GetArgument" => args is [int index] && index >= 0 && index < Arguments.Length ? Arguments[index] : null,
            _ => targetMethod?.ReturnType is { IsValueType: true } valueType && valueType != typeof(void)
                ? Activator.CreateInstance(valueType)
                : null,
        };
    }
}
