using System.Reflection;
using IntoChat.Access;
using IntoChat.Apps.Skills;
using IntoChat.Invocation;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Serialization.Invocation;

namespace IntoChat.Modules.Apps.Tests.Unit.Marketplace;

public sealed class MarketplaceAuthorizationFacts
{
    private static readonly NeuronId MarketplaceId = new(new BrainId("system"), "apps.marketplace", "main");

    private static SoftwareSkillPackage CreateSkillBundle(string publisher, string skillId, string title = "Sample Skill")
    {
        SoftwareBehaviorScript[] scripts = [new("sample/script", "await Task.CompletedTask;")];
        var manifest = new SoftwareSkillManifest(
            SkillId: skillId,
            Publisher: publisher,
            Version: "1.0.0",
            Title: title,
            Summary: "Test skill package",
            Icon: "sparkles",
            Category: "Skill",
            RequiredEntityContracts: ["conversation"],
            CompiledHeadCount: 0,
            ZettelCount: 0,
            RuleCount: 0,
            ScriptCount: scripts.Length,
            FeatureCount: 0,
            TotalSizeBytes: 0L,
            Sha256: string.Empty,
            PublishedAt: DateTimeOffset.UtcNow);
        var digest = SoftwareSkillPackage.ComputeDigest(manifest, [], [], null, scripts, [], null);
        return new SoftwareSkillPackage(
            Manifest: manifest with { Sha256 = digest },
            CompiledHeads: [],
            WeightBlobs: [],
            Expertise: null,
            Scripts: scripts,
            FeatureFiles: [],
            EvalCertificate: new EvalCertificate(digest, 1, 1.0, 0.5, 0.5, 0.0, 0, 0, 0, DateTimeOffset.UtcNow, string.Empty, string.Empty),
            PublisherSignatureBase64: string.Empty,
            Sha256: digest);
    }

    private static (ServiceProvider Services, TestHost Os, IMarketplace Marketplace) CreateHarness()
    {
        var services = new ServiceCollection()
            .AddSingleton(new FeatureCatalog([typeof(IntoChat.Modules.Apps.WorkspaceModule).Assembly]))
            .AddSingleton(new BuiltInSkillRegistration(LottieCreatorSkill.Bundle))
            .BuildServiceProvider();

        var os = TestHost.Local(o => o.Services = services).RegisterCatalog();
        var marketplace = os.Get<IMarketplace>(MarketplaceId);
        return (services, os, marketplace);
    }

    [Fact]
    public async Task UpsertSkill_EnforcesFailClosedCallerAndPublisherOwnership()
    {
        var (services, os, marketplace) = CreateHarness();
        await using var _ = os;
        using var __ = services;

        var aliceBundle = CreateSkillBundle("acct-alice", "acct-alice/my-skill");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertSkill(aliceBundle));

        using (os.Edge.Enter(os.Edge.Person("alice", "", new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertSkill(aliceBundle));
        }

        using (os.Edge.Enter(os.Edge.App("my-app", new Actor.Person("alice", "acct-alice"), new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertSkill(aliceBundle));
        }

        using (os.Edge.Enter(os.Edge.Agent(new Actor.Person("alice", "acct-alice"), new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertSkill(aliceBundle));
        }

        using (os.Edge.Enter(os.Edge.Person("alice", "acct-alice", new BrainId("alice"))))
        {
            var intoChatSpoof = CreateSkillBundle("into-chat", "into-chat/spoofed");
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertSkill(intoChatSpoof));

            var intoChatPrefixSpoof = CreateSkillBundle("acct-alice", "into-chat/spoofed-id");
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertSkill(intoChatPrefixSpoof));

            var osSpoof = CreateSkillBundle(BuiltInSoftware.Publisher, $"{BuiltInSoftware.Publisher}/spoofed");
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertSkill(osSpoof));

            var otherPublisher = CreateSkillBundle("acct-bob", "acct-bob/not-mine");
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertSkill(otherPublisher));

            await marketplace.UpsertSkill(aliceBundle);
            var stored = await marketplace.ReadSkill("acct-alice/my-skill");
            Assert.NotNull(stored);
            Assert.Equal("acct-alice", stored!.Manifest.Publisher);
            Assert.Equal(64, stored.Sha256.Length);
        }
    }

    [Fact]
    public async Task RemoveSkill_EnforcesFailClosedCallerAndReservedPublisherImmutability()
    {
        var (services, os, marketplace) = CreateHarness();
        await using var _ = os;
        using var __ = services;

        var aliceBundle = CreateSkillBundle("acct-alice", "acct-alice/removable");
        using (os.Edge.Enter(os.Edge.Person("alice", "acct-alice", new BrainId("alice"))))
        {
            await marketplace.UpsertSkill(aliceBundle);
        }

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.RemoveSkill("acct-alice/removable"));

        using (os.Edge.Enter(os.Edge.Person("alice", "", new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.RemoveSkill("acct-alice/removable"));
        }

        using (os.Edge.Enter(os.Edge.App("my-app", new Actor.Person("alice", "acct-alice"), new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.RemoveSkill("acct-alice/removable"));
        }

        using (os.Edge.Enter(os.Edge.Agent(new Actor.Person("alice", "acct-alice"), new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.RemoveSkill("acct-alice/removable"));
        }

        using (os.Edge.Enter(os.Edge.Person("bob", "acct-bob", new BrainId("bob"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.RemoveSkill("acct-alice/removable"));
        }

        using (os.Edge.Enter(os.Edge.Person("alice", "acct-alice", new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.RemoveSkill(LottieCreatorSkill.SkillId));

            await marketplace.RemoveSkill("acct-alice/removable");
            Assert.Null(await marketplace.ReadSkill("acct-alice/removable"));
        }
    }

    [Fact]
    public async Task UpsertPublicProfile_RejectsCrossBrainSpoofingBlankAccountReservedHandlesAndHijacking()
    {
        var (services, os, marketplace) = CreateHarness();
        await using var _ = os;
        using var __ = services;

        var aliceProfile = new PublicProfileMetadata("alice", "alice", "Alice", "Builder", string.Empty, []);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertPublicProfile(aliceProfile));

        using (os.Edge.Enter(os.Edge.Person("alice", "", new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertPublicProfile(aliceProfile));
        }

        using (os.Edge.Enter(os.Edge.App("my-app", new Actor.Person("alice", "acct-alice"), new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertPublicProfile(aliceProfile));
        }

        using (os.Edge.Enter(os.Edge.Agent(new Actor.Person("alice", "acct-alice"), new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertPublicProfile(aliceProfile));
        }

        using (os.Edge.Enter(os.Edge.Person("alice", "acct-alice", new BrainId("alice"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                marketplace.UpsertPublicProfile(aliceProfile with { Handle = "into-chat" }));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                marketplace.UpsertPublicProfile(aliceProfile with { Handle = BuiltInSoftware.Publisher }));

            await marketplace.UpsertPublicProfile(aliceProfile);
            var stored = await marketplace.ReadPublicProfile("alice");
            Assert.NotNull(stored);
            Assert.Equal("alice", stored!.BrainId);
        }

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
    public async Task MarketplaceWriteGuard_BlocksReservedSkillWritesForNonKernelNonModuleCallers()
    {
        RuntimeProtocol.Register(MarketplaceContractsJson.Default);
        var catalog = new FeatureCatalog([typeof(IntoChat.Modules.Apps.WorkspaceModule).Assembly]);
        var ambient = new MutableCallerAmbient();
        var sp = new ServiceCollection()
            .AddSingleton<ICallerAmbient>(ambient)
            .BuildServiceProvider();
        using var _ = sp;

        var guard = new MarketplaceWriteGuard(catalog, sp);
        var reservedBundle = CreateSkillBundle("into-chat", "into-chat/software-engineering");
        var targetGrainId = GrainId.Create("apps.marketplace", IMarketplace.Key);
        var upsertMethod = typeof(IMarketplace).GetMethod(nameof(IMarketplace.UpsertSkill))!;
        var removeMethod = typeof(IMarketplace).GetMethod(nameof(IMarketplace.RemoveSkill))!;

        ambient.Current = null;
        var nullCtx = new MarketplaceGrainCallContext(targetGrainId, upsertMethod, [reservedBundle]);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => guard.Invoke(nullCtx));
        Assert.False(nullCtx.Invoked);

        ambient.Current = IntoChat.Tests.TestEdge.Authority.Person("alice", "acct-alice", new BrainId("alice"));
        var personCtx = new MarketplaceGrainCallContext(targetGrainId, upsertMethod, [reservedBundle]);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => guard.Invoke(personCtx));
        Assert.False(personCtx.Invoked);

        var removeCtx = new MarketplaceGrainCallContext(targetGrainId, removeMethod, ["into-chat/software-engineering"]);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => guard.Invoke(removeCtx));
        Assert.False(removeCtx.Invoked);

        ambient.Current = IntoChat.Tests.TestEdge.Authority.Kernel(new BrainId("system"));
        var kernelCtx = new MarketplaceGrainCallContext(targetGrainId, upsertMethod, [reservedBundle]);
        await guard.Invoke(kernelCtx);
        Assert.True(kernelCtx.Invoked);

        ambient.Current = IntoChat.Tests.TestEdge.Authority.Module("apps.marketplace", new BrainId("system"));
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
