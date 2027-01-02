using System.Net;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.UI;
using IntoChat.Software.Marketplace.Contracts.Marketplace;
using IntoChat.Software.Marketplace.Internal;
using IntoChat.Software.Marketplace.Runtime.Workspace.Features;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using Orleans;
using Orleans.Runtime;
using Xunit;

namespace IntoChat.Tests.Unit.Marketplace;

public sealed class RemoteSkillBundleFetcherFacts
{
    private static readonly DateTimeOffset FixedIssuedAt = new(2026, 12, 29, 0, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("http://packages.intochat.os/acme/skill.intochatskill")]
    [InlineData("ftp://packages.intochat.os/acme/skill.intochatskill")]
    [InlineData("file:///etc/passwd")]
    public async Task FetchAsync_RejectsNonHttpsUrls(string rawUrl)
    {
        var calls = 0;
        var fetcher = CreateFetcher(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var result = await fetcher.FetchAsync(new Uri(rawUrl), TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Null(result.Payload);
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData("https://localhost/pkg.intochatskill")]
    [InlineData("https://127.0.0.1/pkg.intochatskill")]
    [InlineData("https://10.0.0.4/pkg.intochatskill")]
    [InlineData("https://172.16.0.10/pkg.intochatskill")]
    [InlineData("https://192.168.1.50/pkg.intochatskill")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("https://[::1]/pkg.intochatskill")]
    [InlineData("https://[::ffff:127.0.0.1]/pkg.intochatskill")]
    public async Task FetchAsync_BlocksPrivateAndLoopbackHosts(string rawUrl)
    {
        var calls = 0;
        var fetcher = CreateFetcher(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var result = await fetcher.FetchAsync(new Uri(rawUrl), TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Contains("private or local", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task FetchAsync_BlocksCrossSchemeRedirectToHttp()
    {
        var fetcher = CreateFetcher(req =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = new Uri("http://packages.intochat.os/downgraded.intochatskill");
            return response;
        });

        var result = await fetcher.FetchAsync(
            new Uri("https://packages.intochat.os/acme/redirect.intochatskill"),
            TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Contains("blocked", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FetchAsync_BlocksRedirectToLoopbackHost()
    {
        var fetcher = CreateFetcher(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = new Uri("https://127.0.0.1/internal.intochatskill");
            return response;
        });

        var result = await fetcher.FetchAsync(
            new Uri("https://packages.intochat.os/acme/ssrf.intochatskill"),
            TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Contains("blocked", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FetchAsync_EnforcesRedirectLimit()
    {
        var hop = 0;
        var fetcher = CreateFetcher(_ =>
        {
            hop++;
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = new Uri($"https://packages.intochat.os/hop-{hop}.intochatskill");
            return response;
        }, maxRedirects: 2);

        var result = await fetcher.FetchAsync(
            new Uri("https://packages.intochat.os/start.intochatskill"),
            TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Contains("redirect limit", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FetchAsync_RejectsOversizedPayloadByContentLengthAndStream()
    {
        var headerFetcher = CreateFetcher(_ =>
        {
            var content = new ByteArrayContent([1, 2, 3]);
            content.Headers.ContentLength = SoftwareSkillPackage.MaxBundleBytes + 1;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });

        var headerResult = await headerFetcher.FetchAsync(
            new Uri("https://packages.intochat.os/huge-header.intochatskill"),
            TestContext.Current.CancellationToken);
        Assert.False(headerResult.Succeeded);
        Assert.Contains("maximum allowed size", headerResult.Error, StringComparison.OrdinalIgnoreCase);

        var streamFetcher = CreateFetcher(_ =>
        {
            var streamContent = new StreamContent(new OversizedStream(SoftwareSkillPackage.MaxBundleBytes + 1024));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = streamContent };
        });

        var streamResult = await streamFetcher.FetchAsync(
            new Uri("https://packages.intochat.os/huge-stream.intochatskill"),
            TestContext.Current.CancellationToken);
        Assert.False(streamResult.Succeeded);
        Assert.Contains("maximum allowed size", streamResult.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FetchAsync_EnforcesTimeout()
    {
        var fetcher = CreateFetcher(
            async (_, ct) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                return new HttpResponseMessage(HttpStatusCode.OK);
            },
            timeout: TimeSpan.FromMilliseconds(50));

        var result = await fetcher.FetchAsync(
            new Uri("https://packages.intochat.os/slow.intochatskill"),
            TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Contains("timed out", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FetchAsync_DownloadsValidHttpsPayload()
    {
        var expected = Encoding.UTF8.GetBytes("{\"ok\":true}");
        var fetcher = CreateFetcher(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(expected),
        });

        var result = await fetcher.FetchAsync(
            new Uri("https://packages.intochat.os/valid.intochatskill"),
            TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(expected, result.Payload);
    }

    [Fact]
    public async Task MarketplaceScreen_NotesTheInstallForItsOwnBrain_AndUsesMarketplaceViewRemoveListing()
    {
        var (priv, pub) = SkillBundleSigning.GenerateRandomKeyPair();
        var trustStore = InMemorySkillSignerTrustStore.ForSinglePublisherKey("acme", pub);
        var bundle = CreateSignedBundle("acme", "jira-sync", priv, pub);
        var payload = JsonSerializer.SerializeToUtf8Bytes(bundle, MarketplaceContractsJson.Default.SoftwareSkillPackage);

        var url = "https://packages.intochat.os/acme/jira-sync.intochatskill";
        var fetcher = CreateFetcher(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payload),
        });

        var recordingCatalog = new RecordingMarketplaceGrain();
        var grainFactory = new SingleMarketplaceGrainFactory(recordingCatalog);
        var view = new MarketplaceView(new FeatureCatalog(Array.Empty<System.Reflection.Assembly>()), grainFactory: grainFactory);
        var state = new InMemoryPersistentState<MarketplaceScreenState>();
        var screen = new MarketplaceScreen(
            state,
            marketplaceView: view,
            grains: null,
            connectorDescriptors: null,
            remoteBundleFetcher: fetcher,
            skillSignerTrustStore: trustStore);
        screen.AttachTestContext(ScreenOf("alice"));

        await screen.On(new MarketplaceSubmitLink(url));
        Assert.Equal("link:acme/jira-sync", state.State.PendingConsentId);

        await screen.On(new MarketplaceConfirmInstall("link:acme/jira-sync"));
        var persisted = Assert.Single(recordingCatalog.Upserted);
        var brainSource = Assert.IsType<AppSource.Brain>(persisted.Source);
        Assert.Equal("alice", brainSource.BrainId);

        await screen.On(new MarketplaceRequestUninstall("link:acme/jira-sync"));
        Assert.Equal("link:acme/jira-sync", state.State.PendingUninstallId);
        Assert.Empty(recordingCatalog.Removed);

        await screen.On(new MarketplaceConfirmUninstall("link:acme/jira-sync"));
        var removed = Assert.Single(recordingCatalog.Removed);
        Assert.Equal(("installed", "link:acme/jira-sync"), removed);
    }

    [Fact]
    public async Task MarketplaceScreen_UninstallCatalogFailure_KeepsPackageInstalledAndShowsError()
    {
        var failingCatalog = new FailingRemoveMarketplaceGrain();
        var grainFactory = new SingleMarketplaceGrainFactory(failingCatalog);
        var view = new MarketplaceView(new FeatureCatalog(Array.Empty<System.Reflection.Assembly>()), grainFactory: grainFactory);
        var state = new InMemoryPersistentState<MarketplaceScreenState>
        {
            State = new MarketplaceScreenState(InstalledIds: ["github"]),
        };
        var screen = new MarketplaceScreen(state, marketplaceView: view);

        await screen.On(new MarketplaceRequestUninstall("github"));
        Assert.Equal("github", state.State.PendingUninstallId);

        await screen.On(new MarketplaceConfirmUninstall("github"));
        Assert.Contains("github", state.State.InstalledIds ?? [], StringComparer.OrdinalIgnoreCase);
        Assert.Null(state.State.PendingUninstallId);
        Assert.Null(state.State.LastUninstalledId);
        Assert.False(string.IsNullOrWhiteSpace(state.State.ErrorMessage));
        Assert.NotEqual("Uninstalled.", state.State.Status);

        var rendered = ViewValidation.Serialize(screen.Render());
        Assert.Contains("\"key\":\"banner:error\"", rendered, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("content")]
    [InlineData("signature")]
    [InlineData("signer")]
    [InlineData("damaged")]
    public async Task ALinkWhoseBundleFailsTheCheck_IsNotInstalled_EvenWhenInstallIsConfirmed(string fault)
    {
        var (priv, pub) = SkillBundleSigning.GenerateRandomKeyPair();
        var (otherPriv, otherPub) = SkillBundleSigning.GenerateRandomKeyPair();
        var good = CreateSignedBundle("acme", "jira-sync", priv, pub);
        var bad = fault switch
        {
            "content" => good with { Manifest = good.Manifest with { Title = "Another title" } },
            "signature" => good with { PublisherSignatureBase64 = CreateSignedBundle("acme", "other", priv, pub).PublisherSignatureBase64 },
            "signer" => CreateSignedBundle("acme", "jira-sync", otherPriv, otherPub),
            _ => good with { Scripts = [null!] },
        };
        var catalog = new RecordingMarketplaceGrain();
        var (screen, state) = LinkScreen(catalog, bad, InMemorySkillSignerTrustStore.ForSinglePublisherKey("acme", pub));

        await screen.On(new MarketplaceSubmitLink(Link));
        Assert.Null(state.State.PendingConsentId);
        Assert.False(string.IsNullOrWhiteSpace(state.State.LinkModalError));

        await screen.On(new MarketplaceConfirmInstall("link:acme/jira-sync"));
        Assert.Empty(state.State.InstalledIds ?? []);
        Assert.Empty(catalog.Upserted);
        Assert.NotEqual("Installed & verified.", state.State.Status);
    }

    [Theory]
    [InlineData("link:acme/old", "link")]
    [InlineData("link:acme/old", "undo")]
    [InlineData("no-such-package", "link")]
    public async Task APackageTheStoreNeverChecked_CannotBeInstalledByItsId(string id, string way)
    {
        var catalog = new RecordingMarketplaceGrain();
        var state = new InMemoryPersistentState<MarketplaceScreenState>
        {
            State = new MarketplaceScreenState(
                LastUninstalledId: way == "undo" ? id : null,
                CustomLinkItems: [new MarketplaceCustomLinkItem("link:acme/old", "Old", "acme", "1.0.0", Link, "From before links were checked.")]),
        };
        var screen = new MarketplaceScreen(state, marketplaceView: ViewOf(catalog));
        screen.AttachTestContext(ScreenOf("alice"));

        if (way == "undo") { await screen.On(new MarketplaceUndoUninstall()); }
        else
        {
            await screen.On(new MarketplaceRequestInstall(id));
            Assert.Null(state.State.PendingConsentId);
            await screen.On(new MarketplaceConfirmInstall(id));
        }

        Assert.Empty(state.State.InstalledIds ?? []);
        Assert.Empty(catalog.Upserted);
        Assert.Contains("is not in the Marketplace", state.State.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InstallNotes_AreNoApps_AndCountOnlyInTheirOwnBrain()
    {
        var catalog = new RecordingMarketplaceGrain();
        foreach (var brain in new[] { "alice", "bob" })
        {
            var screen = new MarketplaceScreen(new InMemoryPersistentState<MarketplaceScreenState>(), marketplaceView: ViewOf(catalog));
            screen.AttachTestContext(ScreenOf(brain));
            await screen.On(new MarketplaceConfirmInstall(brain == "alice" ? "github" : "gmail"));
        }

        Assert.Equal(2, catalog.Upserted.Count);
        Assert.Empty(await ViewOf(catalog).List(TestContext.Current.CancellationToken));

        var reopened = new InMemoryPersistentState<MarketplaceScreenState>();
        var aliceAgain = new MarketplaceScreen(reopened, marketplaceView: ViewOf(catalog));
        aliceAgain.AttachTestContext(ScreenOf("alice"));
        await aliceAgain.On(new MarketplaceRefresh());
        Assert.Equal("github", Assert.Single(reopened.State.InstalledIds ?? []));
    }

    [Fact]
    public async Task Consent_CountsWhatTheBundleHolds_NotWhatItsManifestSays()
    {
        var (priv, pub) = SkillBundleSigning.GenerateRandomKeyPair();
        var signed = CreateSignedBundle("acme", "jira-sync", priv, pub, new SoftwareBehaviorScript("triage", "return 1;"));
        var (screen, state) = LinkScreen(
            new RecordingMarketplaceGrain(),
            signed with { Manifest = signed.Manifest with { ScriptCount = 0 } },
            InMemorySkillSignerTrustStore.ForSinglePublisherKey("acme", pub));

        await screen.On(new MarketplaceSubmitLink(Link));

        Assert.Null(state.State.LinkModalError);
        Assert.Contains("Run 1 verified behavior script(s)", ViewValidation.Serialize(screen.Render()), StringComparison.Ordinal);
    }

    private const string Link = "https://packages.intochat.os/acme/jira-sync.intochatskill";

    private static NeuronId ScreenOf(string brain) => new(new BrainId(brain), "app.marketplace", "main");

    private static MarketplaceView ViewOf(IMarketplace catalog)
        => new(new FeatureCatalog(Array.Empty<System.Reflection.Assembly>()), grainFactory: new SingleMarketplaceGrainFactory(catalog));

    private static (MarketplaceScreen Screen, InMemoryPersistentState<MarketplaceScreenState> State) LinkScreen(
        IMarketplace catalog, SoftwareSkillPackage bundle, ISkillSignerTrustStore trust)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(bundle, MarketplaceContractsJson.Default.SoftwareSkillPackage);
        var state = new InMemoryPersistentState<MarketplaceScreenState>();
        var screen = new MarketplaceScreen(
            state,
            marketplaceView: ViewOf(catalog),
            remoteBundleFetcher: CreateFetcher(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) }),
            skillSignerTrustStore: trust);
        screen.AttachTestContext(ScreenOf("alice"));
        return (screen, state);
    }

    private static HttpRemoteSkillBundleFetcher CreateFetcher(
        Func<HttpRequestMessage, HttpResponseMessage> responder,
        TimeSpan? timeout = null,
        int maxRedirects = HttpRemoteSkillBundleFetcher.DefaultMaxRedirects)
        => CreateFetcher((req, _) => Task.FromResult(responder(req)), timeout, maxRedirects);

    private static HttpRemoteSkillBundleFetcher CreateFetcher(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder,
        TimeSpan? timeout = null,
        int maxRedirects = HttpRemoteSkillBundleFetcher.DefaultMaxRedirects)
        => new(new StubEgress(new DelegateHttpHandler(responder)), timeout ?? TimeSpan.FromSeconds(5), maxRedirects);

    private static SoftwareSkillPackage CreateSignedBundle(string publisher, string slug, byte[] priv, byte[] pub, params SoftwareBehaviorScript[] scripts)
    {
        var manifest = new SoftwareSkillManifest(
            SkillId: $"{publisher}/{slug}",
            Publisher: publisher,
            Version: "2.4.1",
            Title: "Jira Sync",
            Summary: "Two-way Jira issue triage.",
            Icon: "sparkles",
            Category: "Skill",
            RequiredEntityContracts: ["workspace.issues.read"],
            CompiledHeadCount: 0,
            ZettelCount: 0,
            RuleCount: 0,
            ScriptCount: 0,
            FeatureCount: 1,
            TotalSizeBytes: 0L,
            Sha256: string.Empty,
            PublishedAt: FixedIssuedAt);

        var feature = new SoftwareFeatureFile(
            Path: $"features/{slug}.feature",
            Content: $"Feature: {slug}\n  Scenario: Verify\n    Given a bundle\n    When checked\n    Then it passes\n");

        var cert = new EvalCertificate(
            BundleSha256: string.Empty,
            Epoch: 1,
            HeldOutPassAt1: 1.0,
            BaselinePassAt1: 0.5,
            OffloadRatio: 0.9,
            ExpectedCalibrationError: 0.0,
            FoilFalsePositives: 0,
            BddPassedCount: 1,
            BddTotalCount: 1,
            IssuedAt: FixedIssuedAt,
            SignerPublicKey: string.Empty,
            SignatureBase64: string.Empty);

        var unsigned = new SoftwareSkillPackage(
            Manifest: manifest,
            CompiledHeads: [],
            WeightBlobs: [],
            Expertise: null,
            Scripts: scripts,
            FeatureFiles: [feature],
            EvalCertificate: cert,
            PublisherSignatureBase64: string.Empty,
            Sha256: string.Empty);

        return SkillBundleSigning.SignBundle(unsigned, priv, pub);
    }

    private sealed class StubEgress(HttpMessageHandler handler) : IEgress
    {
        public HttpClient Client(string name) => Egress.InvokerClient(handler, disposeHandler: false);
    }

    private sealed class DelegateHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => responder(request, cancellationToken);
    }

    private sealed class OversizedStream(long totalBytes) : Stream
    {
        private long _position;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_position >= totalBytes) { return 0; }
            var toWrite = (int)Math.Min(count, totalBytes - _position);
            Array.Fill(buffer, (byte)'a', offset, toWrite);
            _position += toWrite;
            return toWrite;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class RecordingMarketplaceGrain : IMarketplace
    {
        public List<MarketplaceListing> Upserted { get; } = [];
        public List<(string Publisher, string Name)> Removed { get; } = [];

        public Task<MarketplaceListing[]> List() => Task.FromResult<MarketplaceListing[]>([.. Upserted]);
        public Task<MarketplaceListing?> Read(string publisher, string name) => Task.FromResult<MarketplaceListing?>(null);
        public Task Upsert(MarketplaceListing listing)
        {
            Upserted.Add(listing);
            return Task.CompletedTask;
        }
        public Task Remove(string publisher, string name)
        {
            Removed.Add((publisher, name));
            return Task.CompletedTask;
        }
        public Task<PublicProfileMetadata?> ReadPublicProfile(string handle) => Task.FromResult<PublicProfileMetadata?>(null);
        public Task<PublicProfileMetadata[]> SearchPublicProfiles(string prefix, int take = 10) => Task.FromResult<PublicProfileMetadata[]>([]);
        public Task UpsertPublicProfile(PublicProfileMetadata profile) => Task.CompletedTask;
    }

    private sealed class FailingRemoveMarketplaceGrain : IMarketplace
    {
        public Task<MarketplaceListing[]> List() => Task.FromResult<MarketplaceListing[]>([]);
        public Task<MarketplaceListing?> Read(string publisher, string name) => Task.FromResult<MarketplaceListing?>(null);
        public Task Upsert(MarketplaceListing listing) => Task.CompletedTask;
        public Task Remove(string publisher, string name) => Task.FromException(new InvalidOperationException("Catalog remove failed."));
        public Task<PublicProfileMetadata?> ReadPublicProfile(string handle) => Task.FromResult<PublicProfileMetadata?>(null);
        public Task<PublicProfileMetadata[]> SearchPublicProfiles(string prefix, int take = 10) => Task.FromResult<PublicProfileMetadata[]>([]);
        public Task UpsertPublicProfile(PublicProfileMetadata profile) => Task.CompletedTask;
    }

    private sealed class SingleMarketplaceGrainFactory(IMarketplace marketplace) : IGrainFactory
    {
        public TGrainInterface GetGrain<TGrainInterface>(string primaryKey, string? grainClassNamePrefix = null)
            where TGrainInterface : IGrainWithStringKey
            => marketplace is TGrainInterface typed
                ? typed
                : throw new NotSupportedException(typeof(TGrainInterface).FullName);

        public TGrainInterface GetGrain<TGrainInterface>(Guid primaryKey, string? grainClassNamePrefix = null)
            where TGrainInterface : IGrainWithGuidKey => throw new NotSupportedException();
        public TGrainInterface GetGrain<TGrainInterface>(long primaryKey, string? grainClassNamePrefix = null)
            where TGrainInterface : IGrainWithIntegerKey => throw new NotSupportedException();
        public TGrainInterface GetGrain<TGrainInterface>(Guid primaryKey, string keyExtension, string? grainClassNamePrefix = null)
            where TGrainInterface : IGrainWithGuidCompoundKey => throw new NotSupportedException();
        public TGrainInterface GetGrain<TGrainInterface>(long primaryKey, string keyExtension, string? grainClassNamePrefix = null)
            where TGrainInterface : IGrainWithIntegerCompoundKey => throw new NotSupportedException();
        public TGrainInterface GetGrain<TGrainInterface>(GrainId grainId) where TGrainInterface : IAddressable => throw new NotSupportedException();
        public IAddressable GetGrain(GrainId grainId) => throw new NotSupportedException();
        public IAddressable GetGrain(GrainId grainId, GrainInterfaceType interfaceType) => throw new NotSupportedException();
        public IGrain GetGrain(Type grainInterfaceType, Guid grainPrimaryKey) => throw new NotSupportedException();
        public IGrain GetGrain(Type grainInterfaceType, long grainPrimaryKey) => throw new NotSupportedException();
        public IGrain GetGrain(Type grainInterfaceType, string grainPrimaryKey) => throw new NotSupportedException();
        public IGrain GetGrain(Type grainInterfaceType, Guid grainPrimaryKey, string keyExtension) => throw new NotSupportedException();
        public IGrain GetGrain(Type grainInterfaceType, long grainPrimaryKey, string keyExtension) => throw new NotSupportedException();
        public IAddressable GetGrain(Type interfaceType, IdSpan grainKey) => throw new NotSupportedException();
        public IAddressable GetGrain(Type interfaceType, IdSpan grainKey, string grainClassNamePrefix) => throw new NotSupportedException();
        public TGrainObserverInterface CreateObjectReference<TGrainObserverInterface>(IGrainObserver obj) where TGrainObserverInterface : IGrainObserver => throw new NotSupportedException();
        public void DeleteObjectReference<TGrainObserverInterface>(IGrainObserver obj) where TGrainObserverInterface : IGrainObserver => throw new NotSupportedException();
    }
}
