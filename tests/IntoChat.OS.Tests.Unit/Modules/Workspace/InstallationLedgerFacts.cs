using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Installations;

namespace IntoChat.OS.Tests.Unit.Modules.Workspace;

public sealed class InstallationLedgerFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static CapabilityRequirements Requirements(string[]? contracts = null) =>
        new([], [], [], [], contracts ?? [], []);

    private static CapabilityArtifact Artifact(Dictionary<string, byte[]> blobs, string publisher, string slug, CapabilityKind kind, string version = "1.0.0", string[]? contracts = null)
    {
        var payload = System.Text.Encoding.UTF8.GetBytes($"{publisher}/{slug}@{version}");
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(payload));
        blobs[hash] = payload;
        var requirements = Requirements(contracts);
        return new CapabilityArtifact(
            new CapabilityRef(publisher, slug),
            kind,
            version,
            hash,
            hash,
            slug,
            "description",
            null,
            "Testing",
            requirements);
    }

    private sealed class FakeCas(IReadOnlyDictionary<string, byte[]> blobs) : ICapabilityCas
    {
        public ValueTask<string> PutAsync(string brain, ReadOnlyMemory<byte> content, CancellationToken ct = default)
            => ValueTask.FromResult(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(content.Span)));

        public ValueTask<byte[]?> GetAsync(string brain, string casHash, CancellationToken ct = default)
            => ValueTask.FromResult(blobs.TryGetValue(casHash, out var bytes) ? bytes : blobs.Values.FirstOrDefault());
    }

    private sealed class FakeLedger : IInstallationStore
    {
        private readonly Dictionary<string, Installation> _records = new(StringComparer.Ordinal);

        public Task<Installation[]> List(CancellationToken ct = default) => Task.FromResult(_records.Values.ToArray());

        public Task<Installation?> Read(CapabilityRef id, CancellationToken ct = default)
            => Task.FromResult(_records.GetValueOrDefault(id.Key));

        public Task<Installation> Write(Installation installation, CancellationToken ct = default)
        {
            _records[installation.Id.Key] = installation;
            return Task.FromResult(installation);
        }

        public Task<bool> Remove(CapabilityRef id, CancellationToken ct = default) => Task.FromResult(_records.Remove(id.Key));

        private readonly HashSet<string> _migrated = new(StringComparer.OrdinalIgnoreCase);

        public Task<string[]> ListMigrated(CancellationToken ct = default) => Task.FromResult(_migrated.ToArray());

        public Task MarkMigrated(string[] keys, CancellationToken ct = default)
        {
            foreach (var k in keys)
            {
                if (!string.IsNullOrWhiteSpace(k))
                {
                    _migrated.Add(k);
                }
            }
            return Task.CompletedTask;
        }
    }

    private sealed class FakeCatalog(CapabilityArtifact artifact) : ICapabilityCatalog
    {
        public Task<CapabilityArtifact?> Resolve(string publisher, string slug, string? version, string? digest, CancellationToken ct = default)
            => Task.FromResult<CapabilityArtifact?>(string.Equals(publisher, artifact.Id.Publisher, StringComparison.OrdinalIgnoreCase)
                && string.Equals(slug, artifact.Id.Slug, StringComparison.OrdinalIgnoreCase)
                ? artifact
                : null);

        public Task<bool> IsPublished(string publisher, string slug, CancellationToken ct = default) => Task.FromResult(true);

        public Task<CapabilityArtifact> Publish(CapabilityArtifact artifact, CancellationToken ct = default) => Task.FromResult(artifact);
    }

    [Fact]
    public void CapabilityRef_normalizes_publisher_and_slug_case_insensitively()
    {
        var left = new CapabilityRef("@Acct-Alice", "My-Exp");
        var right = CapabilityRef.Parse("acct-alice/my-exp");
        Assert.Equal(left, right);
        Assert.Equal("acct-alice/my-exp", left.Key);
    }

    [Fact]
    public void Requirements_digest_matches_AppConsent_for_pure_app_requirements()
    {
        var requires = new AppRequirements(SemanticTypes: ["email.body"], Connectors: ["gmail"], Capabilities: ["mail.read"]);
        var capability = CapabilityRequirements.Of(requires);
        Assert.Equal(AppConsent.Of(requires), capability.Digest());
        Assert.Equal(requires, capability.ToAppRequirements());
    }

    [Fact]
    public async Task InstallationService_install_update_uninstall_flows_through_consent_cas_and_ledger()
    {
        var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var artifact = Artifact(blobs, "acct-alice", "exp-one", CapabilityKind.Experience, contracts: ["conversation"]);
        var cas = new FakeCas(blobs);
        var ledger = new FakeLedger();
        var service = new InstallationService(ledger, new FakeCatalog(artifact), cas, DigestConsentPolicy.Instance, new NoOpCapabilityCompiler(), new NoCapabilityCheck());

        var needsConsent = await service.InstallAsync("brain-a", new InstallationRequest(artifact.Id, artifact.Kind), ct: Ct);
        Assert.Equal(InstallationOutcomeKind.NeedsConsent, needsConsent.Kind);
        Assert.Empty(await service.ListAsync(Ct));

        var installed = await service.InstallAsync("brain-a", new InstallationRequest(artifact.Id, artifact.Kind, Consent: artifact.Requirements.Digest()), ct: Ct);
        Assert.True(installed.Ok);
        Assert.NotNull(installed.Installation);
        Assert.True(installed.Installation!.Enabled);

        var updated = await service.UpdateAsync("brain-a", new InstallationRequest(artifact.Id, artifact.Kind, Consent: artifact.Requirements.Digest()), ct: Ct);
        Assert.True(updated.Ok);

        Assert.True(await service.UninstallAsync("brain-a", artifact.Id, Ct));
        Assert.Empty(await service.ListAsync(Ct));
    }

    [Fact]
    public async Task InstallationService_refuses_a_payload_whose_cas_hash_does_not_match()
    {
        var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var artifact = Artifact(blobs, "acct-alice", "app-one", CapabilityKind.App);
        var tampered = artifact with { CasHash = new string('0', 64) };
        var service = new InstallationService(
            new FakeLedger(),
            new FakeCatalog(tampered),
            new FakeCas(blobs),
            DigestConsentPolicy.Instance,
            new NoOpCapabilityCompiler(),
            new NoCapabilityCheck());

        var outcome = await service.InstallAsync("brain-a", new InstallationRequest(tampered.Id, tampered.Kind, Consent: tampered.Requirements.Digest()), ct: Ct);
        Assert.Equal(InstallationOutcomeKind.Refused, outcome.Kind);
        Assert.Contains("hash", outcome.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Install_requires_explicit_experience_digest_and_accepts_it_when_it_matches()
    {
        var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var artifact = Artifact(blobs, "acct-alice", "exp-digest", CapabilityKind.Experience, contracts: ["conversation"]);
        var service = new InstallationService(
            new FakeLedger(),
            new FakeCatalog(artifact),
            new FakeCas(blobs),
            DigestConsentPolicy.Instance,
            new NoOpCapabilityCompiler(),
            new NoCapabilityCheck());

        var refused = await service.InstallAsync("brain-a", new InstallationRequest(artifact.Id, artifact.Kind, Consent: "wrong"), ct: Ct);
        Assert.Equal(InstallationOutcomeKind.NeedsConsent, refused.Kind);

        var accepted = await service.InstallAsync("brain-a", new InstallationRequest(artifact.Id, artifact.Kind, Consent: artifact.Requirements.Digest()), ct: Ct);
        Assert.True(accepted.Ok);
    }

    [Fact]
    public async Task MarketplaceBlobStore_roundtrips_bundles_by_cas_hash()
    {
        var store = new MarketplaceBlobStore();
        var bundle = new ExperienceBundle(
            new ExperienceManifest("acct-alice/exp", "acct-alice", "1.0.0", "Exp", "Summary", "sparkles", "Experience", [], [], string.Empty, 0, 0, 0),
            [],
            [],
            []);
        var hash = await store.PutJsonAsync(bundle, MarketplaceContractsJson.Default.ExperienceBundle, Ct);
        var read = await store.GetJsonAsync(hash, MarketplaceContractsJson.Default.ExperienceBundle, Ct);
        Assert.NotNull(read);
        Assert.Equal("acct-alice/exp", read!.Manifest.ExperienceId);
    }

    [Fact]
    public async Task InstallationLedgerNeuron_writes_reads_lists_and_removes_records()
    {
        using var kernel = IntoChat.OS.Tests.TestEdge.Authority.EnterKernel(new BrainId("system"));
        await using var os = TestOS.Local();
        os.Register<InstallationLedgerNeuron>();
        var ledger = os.Get<IInstallationStore>(new NeuronId(new BrainId("owner"), "apps.installations", "main"));
        using var caller = os.Edge.Enter(os.Edge.Person("owner", "owner", new BrainId("owner")));

        var artifact = new CapabilityArtifact(
            new CapabilityRef("acct-alice", "exp-one"),
            CapabilityKind.Experience,
            "1.0.0",
            new string('a', 64),
            new string('b', 64),
            "Exp One",
            "Summary",
            null,
            "Experience",
            Requirements());

        var record = new Installation(
            artifact.Id,
            artifact.Kind,
            artifact.Version,
            artifact.Digest,
            artifact.CasHash,
            artifact.Requirements,
            [],
            Enabled: true,
            DateTimeOffset.UtcNow,
            Name: artifact.Id.Slug,
            Title: artifact.Title);

        var written = await ledger.Write(record, Ct);
        Assert.Equal(record.Id, written.Id);
        var read = await ledger.Read(record.Id, Ct);
        Assert.NotNull(read);
        Assert.Equal(record.CasHash, read!.CasHash);
        Assert.Single(await ledger.List(Ct));

        Assert.True(await ledger.Remove(record.Id, Ct));
        Assert.Empty(await ledger.List(Ct));
    }

    [Fact]
    public async Task InstallationLedgerNeuron_migrates_legacy_experience_ids_on_load_and_normalizes_duplicates_on_write()
    {
        using var kernel = IntoChat.OS.Tests.TestEdge.Authority.EnterKernel(new BrainId("system"));
        await using var os = TestOS.Local();
        os.Register<InstallationLedgerNeuron>();
        var ledger = os.Get<IInstallationStore>(new NeuronId(new BrainId("owner"), "apps.installations", "main"));
        using var caller = os.Edge.Enter(os.Edge.Person("owner", "owner", new BrainId("owner")));

        var legacyOne = new Installation(
            CapabilityRef.Parse("into-chat/software-engineering"),
            CapabilityKind.Experience,
            "1.0.0",
            new string('a', 64),
            new string('b', 64),
            Requirements(),
            [],
            Enabled: true,
            DateTimeOffset.UtcNow.AddMinutes(-2),
            Name: "software-engineering",
            Title: "Software Engineering");

        var legacyTwo = legacyOne with
        {
            Id = CapabilityRef.Parse("SoftwareEngineering"),
            InstalledAt = DateTimeOffset.UtcNow,
        };

        var legacyExpPrefix = legacyOne with
        {
            Id = CapabilityRef.Parse("exp:RemoveBackground"),
            Name = "remove-background",
            Title = "Remove Background",
        };

        await ledger.Write(legacyOne, Ct);
        await ledger.Write(legacyTwo, Ct);
        await ledger.Write(legacyExpPrefix, Ct);

        var all = await ledger.List(Ct);
        Assert.Equal(2, all.Length);
        Assert.Contains(all, static r => r.Id.Key == "intochat/software-engineering" && r.Kind == CapabilityKind.Skill);
        Assert.Contains(all, static r => r.Id.Key == "intochat/remove-background" && r.Kind == CapabilityKind.Skill);
        Assert.NotNull(await ledger.Read(CapabilityRef.Parse("into-chat/software-engineering"), Ct));
        Assert.NotNull(await ledger.Read(CapabilityRef.Parse("RemoveBackground"), Ct));
    }
}
