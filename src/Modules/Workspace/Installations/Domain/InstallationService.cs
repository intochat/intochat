namespace IntoChat.OS.Modules.Apps.Installations;

public sealed class InstallationService(
    IInstallationStore store,
    ICapabilityCatalog catalog,
    ICapabilityCas cas,
    ICapabilityConsentPolicy? consent = null,
    ICapabilityCompiler? compiler = null,
    ICapabilityCheck? check = null,
    TimeProvider? time = null)
{
    private readonly ICapabilityConsentPolicy _consent = consent ?? DigestConsentPolicy.Instance;
    private readonly ICapabilityCompiler _compiler = compiler ?? new NoOpCapabilityCompiler();
    private readonly ICapabilityCheck _check = check ?? new NoCapabilityCheck();
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public Task<Installation[]> ListAsync(CancellationToken ct = default) => store.List(ct);
    public Task<Installation?> ReadAsync(CapabilityRef id, CancellationToken ct = default) => store.Read(id, ct);
    public Task<string[]> ListMigratedAsync(CancellationToken ct = default) => store.ListMigrated(ct);
    public Task MarkMigratedAsync(IReadOnlyCollection<string> keys, CancellationToken ct = default)
        => keys.Count == 0 ? Task.CompletedTask : store.MarkMigrated([.. keys], ct);

    public async Task<InstallationOutcome> InstallAsync(string brain, InstallationRequest request, CapabilityArtifact? artifact = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        artifact ??= await catalog.Resolve(request.Id.Publisher, request.Id.Slug, request.Version, request.Digest, ct).ConfigureAwait(true);
        return artifact is null
            ? InstallationOutcome.Refused(request.Id, $"'{request.Id}' is not in the catalog.")
            : await ApplyAsync(brain, request, artifact, updating: null, ct).ConfigureAwait(true);
    }

    public async Task<InstallationOutcome> UpdateAsync(string brain, InstallationRequest request, CapabilityArtifact? artifact = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var current = await store.Read(request.Id, ct).ConfigureAwait(true);
        if (current is null) { return InstallationOutcome.Refused(request.Id, $"'{request.Id}' is not installed."); }
        artifact ??= await catalog.Resolve(request.Id.Publisher, request.Id.Slug, request.Version, request.Digest, ct).ConfigureAwait(true);
        return artifact is null
            ? InstallationOutcome.Refused(request.Id, $"'{request.Id}' is not in the catalog.")
            : await ApplyAsync(brain, request, artifact, updating: current, ct).ConfigureAwait(true);
    }

    public Task<bool> UninstallAsync(string brain, CapabilityRef id, CancellationToken ct = default)
    {
        _ = brain;
        return store.Remove(id, ct);
    }

    public async Task<InstallationOutcome> SetEnabledAsync(string brain, CapabilityRef id, bool enabled, CancellationToken ct = default)
    {
        _ = brain;
        var current = await store.Read(id, ct).ConfigureAwait(true);
        if (current is null) { return InstallationOutcome.Refused(id, $"'{id}' is not installed."); }
        if (current.Enabled == enabled) { return InstallationOutcome.Installed(current); }
        return InstallationOutcome.Installed(await store.Write(current.WithEnabled(enabled), ct).ConfigureAwait(true));
    }

    private async Task<InstallationOutcome> ApplyAsync(
        string brain, InstallationRequest request, CapabilityArtifact artifact, Installation? updating, CancellationToken ct)
    {
        var requirements = artifact.Requirements;
        var toConsent = updating is null ? requirements : CapabilityRequirements.Added(updating.Requirements, requirements);
        var consentNeeded = !_consent.Accepted(toConsent, request.Consent)
            && (updating is null || !toConsent.IsEmpty || toConsent.RequiredContracts.Length > 0 || toConsent.ScreenAppKeys.Length > 0);
        if (consentNeeded) { return InstallationOutcome.NeedsConsent(artifact.Id, updating is null ? requirements : toConsent); }
        if (await _check.Missing(brain, requirements, ct).ConfigureAwait(true) is { Length: > 0 } missing)
        { return InstallationOutcome.Refused(artifact.Id, missing); }
        var payload = await cas.GetAsync(brain, artifact.CasHash, ct).ConfigureAwait(true);
        if (payload is null || payload.Length == 0) { return InstallationOutcome.Refused(artifact.Id, $"The content of '{artifact.Id}' is not in the content store."); }
        if (!CanonicalSha256.Matches(payload, artifact.CasHash))
        { return InstallationOutcome.Refused(artifact.Id, $"The content of '{artifact.Id}' failed its CAS hash verification."); }
        await _compiler.CompileAsync(artifact, payload, ct).ConfigureAwait(true);
        var bindings = request.Bindings is { Count: > 0 } b ? StringEntry.From(b) : updating?.Bindings ?? [];
        var consentDigest = requirements.IsEmpty && requirements.RequiredContracts.Length == 0 && requirements.ScreenAppKeys.Length == 0 ? null : requirements.Digest();
        var written = await store.Write(new Installation(artifact.Id, artifact.Kind, artifact.Version, artifact.Digest, artifact.CasHash,
            requirements, bindings, true, updating?.InstalledAt ?? _time.GetUtcNow(), request.Name ?? updating?.Name,
            artifact.Title, consentDigest, artifact.Source ?? updating?.Source), ct).ConfigureAwait(true);
        return InstallationOutcome.Installed(written, artifact.CasHash);
    }
}
