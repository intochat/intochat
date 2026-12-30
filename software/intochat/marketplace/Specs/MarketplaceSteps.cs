using System.Diagnostics.Metrics;
using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Software.Marketplace.Contracts.Marketplace;
using IntoChat.Software.Marketplace.Internal;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using IntoChat.Sdk.UI;
using IntoChat.Telemetry;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Marketplace.Specs;

[Binding]
public sealed class MarketplaceSteps : IDisposable
{
    private SoftwareDescriptor? _descriptor;
    private SoftwareSkillPackage? _bundle;
    private SkillSafetyScanReport? _scanReport;
    private MarketplaceCatalog? _catalog;
    private InMemoryPersistentState<MarketplaceScreenState>? _screenState;
    private MarketplaceScreen? _screen;
    private InMemorySkillSignerTrustStore? _trustStore;
    private StubRemoteSkillBundleFetcher? _bundleFetcher;
    private string? _lastRenderedJson;
    private readonly MeterListener _meterListener;
    private long _tabViews;
    private long _installs;
    private long _safetyScans;

    public MarketplaceSteps()
    {
        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == IntoChatTelemetry.ServiceName)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _meterListener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "intochat.marketplace.tab_views") { Interlocked.Add(ref _tabViews, measurement); }
            else if (instrument.Name == "intochat.marketplace.installs") { Interlocked.Add(ref _installs, measurement); }
            else if (instrument.Name == "intochat.marketplace.safety_scans") { Interlocked.Add(ref _safetyScans, measurement); }
        });
        _meterListener.Start();
    }

    public void Dispose() => _meterListener.Dispose();

    [Given("the Marketplace software package descriptor")]
    public void GivenDescriptor() => _descriptor = MarketplacePackage.Descriptor;

    [Then("the marketplace package id is {string}")]
    public void ThenPackageIdIs(string expected)
    {
        Assert.NotNull(_descriptor);
        Assert.Equal(expected, _descriptor!.Id.ToString());
    }

    [Then("the marketplace isolation is HostTrusted")]
    public void ThenIsolationIsHostTrusted()
    {
        Assert.NotNull(_descriptor);
        Assert.Equal(SoftwareIsolation.HostTrusted, _descriptor!.Isolation);
    }

    [Then("the marketplace descriptor declares neuron {string}")]
    public void ThenDeclaresNeuron(string neuronName)
    {
        Assert.NotNull(_descriptor);
        Assert.Contains(_descriptor!.NeuronTypes, t => t.Name == neuronName);
    }

    [Given("a skill bundle published by {string} with script code {string}")]
    public void GivenSkillBundle(string skillId, string code)
    {
        var manifest = new SoftwareSkillManifest(
            skillId,
            "Test Skill",
            "1.0.0",
            "Test",
            skillId.Split('/')[0],
            "MIT",
            "test",
            [],
            0,
            0,
            0,
            1,
            0,
            0,
            string.Empty,
            TimeProvider.System.GetUtcNow());
        _bundle = new SoftwareSkillPackage(
            manifest,
            CompiledHeads: [],
            WeightBlobs: [],
            Expertise: null,
            Scripts: [new SoftwareBehaviorScript("Main.cs", code)],
            FeatureFiles: [],
            OwnerRules: [],
            EvalCertificate: null!,
            Sha256: string.Empty,
            PublisherSignatureBase64: string.Empty);
    }

    [When("BundlePrivacyAndSafetyScanner scans the bundle")]
    public void WhenScannerScans()
    {
        _scanReport = BundlePrivacyAndSafetyScanner.Scan(_bundle!, requireSigned: false, requireFeatureFiles: false);
    }

    [Then("the scan fails with a finding containing {string}")]
    public void ThenScanFailsWith(string expectedSubstring)
    {
        Assert.NotNull(_scanReport);
        Assert.False(_scanReport!.Passed);
        Assert.Contains(_scanReport.Findings, f => f.Contains(expectedSubstring, StringComparison.Ordinal));
    }

    [Then("no publisher namespace spoofing finding is reported")]
    public void ThenNoSpoofingFinding()
    {
        Assert.NotNull(_scanReport);
        Assert.DoesNotContain(_scanReport!.Findings, f => f.Contains("forbidden from declaring", StringComparison.Ordinal));
    }

    [Given("an in-memory MarketplaceCatalog grain")]
    public void GivenInMemoryCatalog()
    {
        var state = new InMemoryPersistentState<MarketplaceState>();
        _catalog = new MarketplaceCatalog(state, callerAmbient: OrleansCallerAmbient.Instance);
    }

    [When("listing {string} named {string} version {string} is upserted")]
    public async Task WhenListingUpserted(string publisher, string name, string version)
    {
        using var scope = OrleansCallerAmbient.Instance.Enter(Caller.OfPerson(new BrainId("alice"), "alice"));
        await _catalog!.Upsert(new MarketplaceListing(publisher, new AppSource.Shipped(), name, name, "Test", version, null));
    }

    [Then("MarketplaceCatalog lists {string}")]
    public async Task ThenCatalogLists(string fullId)
    {
        var list = await _catalog!.List();
        Assert.Contains(list, l => $"{l.Publisher}/{l.Name}" == fullId);
    }

    [When("listing {string} named {string} is removed")]
    public async Task WhenListingRemoved(string publisher, string name)
    {
        using var scope = OrleansCallerAmbient.Instance.Enter(Caller.OfPerson(new BrainId("alice"), "alice"));
        await _catalog!.Remove(publisher, name);
    }

    [Then("MarketplaceCatalog no longer lists {string}")]
    public async Task ThenCatalogNoLongerLists(string fullId)
    {
        var list = await _catalog!.List();
        Assert.DoesNotContain(list, l => $"{l.Publisher}/{l.Name}" == fullId);
    }

    [Given("the owner opens {string}")]
    public async Task GivenOwnerOpensScreen(string screenAlias)
    {
        Assert.Equal("app.marketplace", screenAlias);
        _screenState = new InMemoryPersistentState<MarketplaceScreenState>();
        (_trustStore, _bundleFetcher) = CreateSignedBundleFixtures();
        _screen = new MarketplaceScreen(
            _screenState,
            remoteBundleFetcher: _bundleFetcher,
            skillSignerTrustStore: _trustStore);
        await _screen.On(new MarketplaceOpen("discover"));
        _lastRenderedJson = SerializeView();
    }

    [Given("the owner opens {string} with a failing catalog store")]
    public async Task GivenOwnerOpensScreenWithFailingCatalog(string screenAlias)
    {
        Assert.Equal("app.marketplace", screenAlias);
        _screenState = new InMemoryPersistentState<MarketplaceScreenState>();
        (_trustStore, _bundleFetcher) = CreateSignedBundleFixtures();
        var failingFactory = new FailingMarketplaceGrainFactory(new FailingMarketplaceGrain());
        _screen = new MarketplaceScreen(
            _screenState,
            grains: failingFactory,
            remoteBundleFetcher: _bundleFetcher,
            skillSignerTrustStore: _trustStore);
        await _screen.On(new MarketplaceOpen("discover"));
        _lastRenderedJson = SerializeView();
    }

    [Then("the rendered view contains tabs {string}")]
    public void ThenRenderedViewContainsTabs(string expectedCsv)
    {
        Assert.NotNull(_lastRenderedJson);
        Assert.Contains("\"key\":\"tabs:store\"", _lastRenderedJson, StringComparison.Ordinal);
        foreach (var tab in expectedCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            Assert.Contains($"\"id\":\"{tab}\"", _lastRenderedJson, StringComparison.Ordinal);
        }
        Assert.Contains("assets/brands/artcraft/gridcraft.png", _lastRenderedJson, StringComparison.Ordinal);
        Assert.Contains("assets/icons/brands/github.png", _lastRenderedJson, StringComparison.Ordinal);
        Assert.True(Interlocked.Read(ref _tabViews) >= 1);
    }

    [Then("the rendered view contains 0 CodeBlock nodes and 0 MasterDetail nodes")]
    public void ThenZeroCodeBlockAndMasterDetail()
    {
        Assert.NotNull(_lastRenderedJson);
        Assert.DoesNotContain("\"kind\":\"codeBlock\"", _lastRenderedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"kind\":\"masterDetail\"", _lastRenderedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"kind\":\"emptyState\"", _lastRenderedJson, StringComparison.Ordinal);
    }

    [When("the owner switches to tab {string} and clicks Install on {string}")]
    public async Task WhenOwnerSwitchesTabAndClicksInstall(string tab, string packageId)
    {
        await _screen!.On(new MarketplaceSetTab(tab));
        await _screen.On(new MarketplaceRequestInstall(packageId));
        _lastRenderedJson = SerializeView();
    }

    [Then("{string} opens listing plain-English permissions")]
    public void ThenModalOpensListingPermissions(string modalKey)
    {
        Assert.NotNull(_lastRenderedJson);
        Assert.Contains($"\"key\":\"{modalKey}\"", _lastRenderedJson, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"btn:confirm-install\"", _lastRenderedJson, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"perm:", _lastRenderedJson, StringComparison.Ordinal);
    }

    [Then("{string} opens listing manifest metadata {string}, {string}, {string}, and permission {string}")]
    public void ThenModalOpensListingManifestMetadata(string modalKey, string title, string publisher, string version, string permission)
    {
        ThenModalOpensListingPermissions(modalKey);
        Assert.Contains(title, _lastRenderedJson, StringComparison.Ordinal);
        Assert.Contains(publisher, _lastRenderedJson, StringComparison.Ordinal);
        Assert.Contains(version, _lastRenderedJson, StringComparison.Ordinal);
        Assert.Contains(permission, _lastRenderedJson, StringComparison.Ordinal);
    }

    [When("the owner clicks {string}")]
    public async Task WhenOwnerClicksControl(string controlKey)
    {
        Assert.Equal("btn:confirm-install", controlKey);
        var pending = _screenState!.State.PendingConsentId;
        Assert.False(string.IsNullOrWhiteSpace(pending));
        await _screen!.On(new MarketplaceConfirmInstall(pending!));
        _lastRenderedJson = SerializeView();
    }

    [Then("{string} appears in the {string} tab with status {string}")]
    public async Task ThenPackageAppearsInTabWithStatus(string packageId, string tab, string status)
    {
        await _screen!.On(new MarketplaceSetTab(tab));
        _lastRenderedJson = SerializeView();
        Assert.Contains($"\"key\":\"card:{packageId}\"", _lastRenderedJson, StringComparison.Ordinal);
        Assert.Contains(status, _lastRenderedJson, StringComparison.Ordinal);
        Assert.True(Interlocked.Read(ref _installs) >= 1);
    }

    [When("the owner submits an unsafe link {string}")]
    public async Task WhenOwnerSubmitsUnsafeLink(string url)
    {
        await _screen!.On(new MarketplaceOpenLinkModal());
        await _screen.On(new MarketplaceSubmitLink(url));
        _lastRenderedJson = SerializeView();
    }

    [Then("the link modal reports a safety error")]
    public void ThenLinkModalReportsSafetyError()
    {
        Assert.NotNull(_lastRenderedJson);
        Assert.Contains("\"key\":\"modal:install-link\"", _lastRenderedJson, StringComparison.Ordinal);
        Assert.Contains("Only signed https://", _lastRenderedJson, StringComparison.Ordinal);
        Assert.True(Interlocked.Read(ref _safetyScans) >= 1);
    }

    [When("the owner submits an unverified link {string}")]
    public async Task WhenOwnerSubmitsUnverifiedLink(string url)
    {
        await _screen!.On(new MarketplaceOpenLinkModal());
        await _screen.On(new MarketplaceSubmitLink(url));
        _lastRenderedJson = SerializeView();
    }

    [Then("the link modal stays open with a verification error and adds no custom cards")]
    public void ThenLinkModalStaysOpenWithVerificationError()
    {
        Assert.NotNull(_lastRenderedJson);
        Assert.Contains("\"key\":\"modal:install-link\"", _lastRenderedJson, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(_screenState!.State.LinkModalError));
        Assert.Null(_screenState.State.PendingConsentId);
        Assert.Empty(_screenState.State.CustomLinkItems ?? []);
    }

    [When("the owner submits a signed link {string}")]
    public async Task WhenOwnerSubmitsSignedLink(string url)
    {
        await _screen!.On(new MarketplaceSubmitLink(url));
        _lastRenderedJson = SerializeView();
        Assert.True(Interlocked.Read(ref _safetyScans) >= 2);
    }

    [When("the owner submits an internal catalog link {string}")]
    public async Task WhenOwnerSubmitsInternalCatalogLink(string url)
    {
        await _screen!.On(new MarketplaceSubmitLink(url));
        _lastRenderedJson = SerializeView();
    }

    [Then("{string} is not installed and {string} is displayed without {string}")]
    public void ThenPackageNotInstalledAndErrorDisplayed(string packageId, string bannerKey, string forbiddenStatus)
    {
        Assert.NotNull(_lastRenderedJson);
        Assert.DoesNotContain(packageId, _screenState!.State.InstalledIds ?? [], StringComparer.OrdinalIgnoreCase);
        Assert.Contains($"\"key\":\"{bannerKey}\"", _lastRenderedJson, StringComparison.Ordinal);
        Assert.NotEqual(forbiddenStatus, _screenState.State.Status);
        Assert.DoesNotContain(forbiddenStatus, _lastRenderedJson, StringComparison.Ordinal);
    }

    [When("the owner clicks Uninstall on {string}")]
    public async Task WhenOwnerClicksUninstall(string packageId)
    {
        await _screen!.On(new MarketplaceRequestUninstall(packageId));
        _lastRenderedJson = SerializeView();
    }

    [Then("{string} opens for {string} and {string} remains installed")]
    public void ThenUninstallConfirmOpensAndPackageRemainsInstalled(string modalKey, string title, string packageId)
    {
        Assert.NotNull(_lastRenderedJson);
        Assert.Contains($"\"key\":\"{modalKey}\"", _lastRenderedJson, StringComparison.Ordinal);
        Assert.Contains(title, _lastRenderedJson, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"btn:confirm-uninstall\"", _lastRenderedJson, StringComparison.Ordinal);
        Assert.Contains(packageId, _screenState!.State.InstalledIds ?? [], StringComparer.OrdinalIgnoreCase);
    }

    [When("the owner confirms uninstall of {string}")]
    public async Task WhenOwnerConfirmsUninstall(string packageId)
    {
        await _screen!.On(new MarketplaceConfirmUninstall(packageId));
        _lastRenderedJson = SerializeView();
    }

    [Then("{string} is no longer installed and {string} is displayed")]
    public void ThenPackageRemovedAndUndoDisplayed(string packageId, string bannerKey)
    {
        Assert.NotNull(_lastRenderedJson);
        Assert.DoesNotContain(packageId, _screenState!.State.InstalledIds ?? [], StringComparer.OrdinalIgnoreCase);
        Assert.Contains($"\"key\":\"{bannerKey}\"", _lastRenderedJson, StringComparison.Ordinal);
    }

    [Then("the rendered view contains no internal architecture jargon")]
    public void ThenRenderedViewContainsNoInternalJargon()
    {
        Assert.NotNull(_lastRenderedJson);
        string[] forbidden = ["SignedOfficial", "Zone C", "Out-of-Process IPC", "IntoChat.Kernel", "MSIX installer", "stdio NDJSON IPC"];
        foreach (var term in forbidden)
        {
            Assert.DoesNotContain(term, _lastRenderedJson, StringComparison.Ordinal);
        }
    }

    private string SerializeView()
        => ViewValidation.Serialize(_screen!.Render());

    private static (InMemorySkillSignerTrustStore TrustStore, StubRemoteSkillBundleFetcher Fetcher) CreateSignedBundleFixtures()
    {
        var (priv, pub) = SkillBundleSigning.GenerateRandomKeyPair();
        var trustStore = InMemorySkillSignerTrustStore.ForSinglePublisherKey("acme", pub);
        var issuedAt = new DateTimeOffset(2026, 12, 29, 0, 0, 0, TimeSpan.Zero);

        var manifest = new SoftwareSkillManifest(
            SkillId: "acme/jira-sync",
            Publisher: "acme",
            Version: "2.4.1",
            Title: "Jira Sync",
            Summary: "Two-way Jira issue triage and sprint context.",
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
            PublishedAt: issuedAt);

        var feature = new SoftwareFeatureFile(
            Path: "features/jira-sync.feature",
            Content: "Feature: jira-sync\n  Scenario: Verify\n    Given a signed bundle\n    When scanned\n    Then verification passes\n");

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
            IssuedAt: issuedAt,
            SignerPublicKey: string.Empty,
            SignatureBase64: string.Empty);

        var signedBundle = SkillBundleSigning.SignBundle(
            new SoftwareSkillPackage(
                Manifest: manifest,
                CompiledHeads: [],
                WeightBlobs: [],
                Expertise: null,
                Scripts: [],
                FeatureFiles: [feature],
                EvalCertificate: cert,
                PublisherSignatureBase64: string.Empty,
                Sha256: string.Empty),
            priv,
            pub);

        var validPayload = JsonSerializer.SerializeToUtf8Bytes(signedBundle, MarketplaceContractsJson.Default.SoftwareSkillPackage);
        var tamperedPayload = JsonSerializer.SerializeToUtf8Bytes(
            signedBundle with { Manifest = signedBundle.Manifest with { Title = "Tampered Title" } },
            MarketplaceContractsJson.Default.SoftwareSkillPackage);

        var responses = new Dictionary<string, RemoteBundleFetchResult>(StringComparer.OrdinalIgnoreCase)
        {
            ["https://packages.intochat.os/acme/jira-sync.intochatskill"] = RemoteBundleFetchResult.Ok(validPayload),
            ["https://packages.intochat.os/acme/tampered.intochatskill"] = RemoteBundleFetchResult.Ok(tamperedPayload),
        };

        return (trustStore, new StubRemoteSkillBundleFetcher(responses));
    }

    private sealed class StubRemoteSkillBundleFetcher(Dictionary<string, RemoteBundleFetchResult> responses)
        : IRemoteSkillBundleFetcher
    {
        public Task<RemoteBundleFetchResult> FetchAsync(Uri uri, CancellationToken ct = default)
            => Task.FromResult(responses.TryGetValue(uri.AbsoluteUri, out var result)
                ? result
                : RemoteBundleFetchResult.Fail("Package not found (HTTP 404)."));
    }

    private sealed class FailingMarketplaceGrain : IMarketplace
    {
        public Task<MarketplaceListing[]> List() => Task.FromResult<MarketplaceListing[]>([]);
        public Task<MarketplaceListing?> Read(string publisher, string name) => Task.FromResult<MarketplaceListing?>(null);
        public Task Upsert(MarketplaceListing listing) => Task.FromException(new InvalidOperationException("Catalog storage unavailable."));
        public Task Remove(string publisher, string name) => Task.FromException(new InvalidOperationException("Catalog storage unavailable."));
        public Task<PublicProfileMetadata?> ReadPublicProfile(string handle) => Task.FromResult<PublicProfileMetadata?>(null);
        public Task<PublicProfileMetadata[]> SearchPublicProfiles(string prefix, int take = 10) => Task.FromResult<PublicProfileMetadata[]>([]);
        public Task UpsertPublicProfile(PublicProfileMetadata profile) => Task.CompletedTask;
    }

    private sealed class FailingMarketplaceGrainFactory(IMarketplace marketplace) : Orleans.IGrainFactory
    {
        public TGrainInterface GetGrain<TGrainInterface>(string primaryKey, string? grainClassNamePrefix = null)
            where TGrainInterface : Orleans.IGrainWithStringKey
            => marketplace is TGrainInterface typed ? typed : throw new NotSupportedException();

        public TGrainInterface GetGrain<TGrainInterface>(Guid primaryKey, string? grainClassNamePrefix = null)
            where TGrainInterface : Orleans.IGrainWithGuidKey => throw new NotSupportedException();
        public TGrainInterface GetGrain<TGrainInterface>(long primaryKey, string? grainClassNamePrefix = null)
            where TGrainInterface : Orleans.IGrainWithIntegerKey => throw new NotSupportedException();
        public TGrainInterface GetGrain<TGrainInterface>(Guid primaryKey, string keyExtension, string? grainClassNamePrefix = null)
            where TGrainInterface : Orleans.IGrainWithGuidCompoundKey => throw new NotSupportedException();
        public TGrainInterface GetGrain<TGrainInterface>(long primaryKey, string keyExtension, string? grainClassNamePrefix = null)
            where TGrainInterface : Orleans.IGrainWithIntegerCompoundKey => throw new NotSupportedException();
        public TGrainInterface GetGrain<TGrainInterface>(Orleans.Runtime.GrainId grainId) where TGrainInterface : Orleans.Runtime.IAddressable => throw new NotSupportedException();
        public Orleans.Runtime.IAddressable GetGrain(Orleans.Runtime.GrainId grainId) => throw new NotSupportedException();
        public Orleans.Runtime.IAddressable GetGrain(Orleans.Runtime.GrainId grainId, Orleans.Runtime.GrainInterfaceType interfaceType) => throw new NotSupportedException();
        public Orleans.IGrain GetGrain(Type grainInterfaceType, Guid grainPrimaryKey) => throw new NotSupportedException();
        public Orleans.IGrain GetGrain(Type grainInterfaceType, long grainPrimaryKey) => throw new NotSupportedException();
        public Orleans.IGrain GetGrain(Type grainInterfaceType, string grainPrimaryKey) => throw new NotSupportedException();
        public Orleans.IGrain GetGrain(Type grainInterfaceType, Guid grainPrimaryKey, string keyExtension) => throw new NotSupportedException();
        public Orleans.IGrain GetGrain(Type grainInterfaceType, long grainPrimaryKey, string keyExtension) => throw new NotSupportedException();
        public Orleans.Runtime.IAddressable GetGrain(Type interfaceType, Orleans.Runtime.IdSpan grainKey) => throw new NotSupportedException();
        public Orleans.Runtime.IAddressable GetGrain(Type interfaceType, Orleans.Runtime.IdSpan grainKey, string grainClassNamePrefix) => throw new NotSupportedException();
        public TGrainObserverInterface CreateObjectReference<TGrainObserverInterface>(Orleans.IGrainObserver obj) where TGrainObserverInterface : Orleans.IGrainObserver => throw new NotSupportedException();
        public void DeleteObjectReference<TGrainObserverInterface>(Orleans.IGrainObserver obj) where TGrainObserverInterface : Orleans.IGrainObserver => throw new NotSupportedException();
    }
}
