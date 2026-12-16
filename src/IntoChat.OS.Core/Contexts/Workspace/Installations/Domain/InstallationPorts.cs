using DigitalBrain.State;

namespace IntoChat.OS.Modules.Apps.Installations;

/// <summary>The durable CAS that keeps capability payloads out of grain state.</summary>
public interface ICapabilityCas
{
    ValueTask<string> PutAsync(string brain, ReadOnlyMemory<byte> content, CancellationToken ct = default);

    ValueTask<byte[]?> GetAsync(string brain, string casHash, CancellationToken ct = default);
}

/// <summary>Adapts the brain's <see cref="IBrainCasStore"/> port; used when no more specific store is registered.</summary>
internal sealed class BrainCasStoreAdapter(IBrainCasStore? inner) : ICapabilityCas
{
    private readonly IBrainCasStore? _inner = inner;

    public async ValueTask<string> PutAsync(string brain, ReadOnlyMemory<byte> content, CancellationToken ct = default)
    {
        if (_inner is null)
        {
            return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(content.Span));
        }

        return await _inner.PutContentAsync(new DigitalBrain.BrainId(brain), content, ct).ConfigureAwait(false);
    }

    public async ValueTask<byte[]?> GetAsync(string brain, string casHash, CancellationToken ct = default)
        => _inner is null ? null : await _inner.GetContentAsync(new DigitalBrain.BrainId(brain), casHash, ct).ConfigureAwait(false);
}

/// <summary>Content-addressed store used when no CAS is registered in a minimal host.</summary>
internal sealed class MemoryCapabilityCas : ICapabilityCas
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> _blobs = new(StringComparer.OrdinalIgnoreCase);

    public ValueTask<string> PutAsync(string brain, ReadOnlyMemory<byte> content, CancellationToken ct = default)
    {
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(content.Span));
        _blobs[$"{brain}:{hash}"] = content.ToArray();
        return ValueTask.FromResult(hash);
    }

    public ValueTask<byte[]?> GetAsync(string brain, string casHash, CancellationToken ct = default)
        => ValueTask.FromResult(_blobs.TryGetValue($"{brain}:{casHash}", out var content) ? content.ToArray() : null);
}

/// <summary>The metadata catalog of capabilities: the shipped feature catalog plus the Marketplace index and CAS.</summary>
public interface ICapabilityCatalog
{
    Task<CapabilityArtifact?> Resolve(string publisher, string slug, string? version, string? digest, CancellationToken ct = default);

    Task<bool> IsPublished(string publisher, string slug, CancellationToken ct = default);

    /// <summary>Installs artifact metadata after its payload was stored in CAS; returns the artifact read back.</summary>
    Task<CapabilityArtifact> Publish(CapabilityArtifact artifact, CancellationToken ct = default);
}

/// <summary>One install decision's consent: the digest the person accepted, checked against the artifact's requirements.</summary>
public interface ICapabilityConsentPolicy
{
    /// <summary>True when <paramref name="consent"/> is the digest of <paramref name="requirements"/> (or any digest for an empty set).</summary>
    bool Accepted(CapabilityRequirements requirements, string? consent);
}

/// <summary>The default consent policy: an empty requirement set needs no digest; otherwise the digest must match exactly.</summary>
public sealed class DigestConsentPolicy : ICapabilityConsentPolicy
{
    public static DigestConsentPolicy Instance { get; } = new();

    public bool Accepted(CapabilityRequirements requirements, string? consent)
    {
        if (requirements.IsEmpty && requirements.RequiredContracts.Length == 0 && requirements.ScreenAppKeys.Length == 0)
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(consent))
        {
            return false;
        }

        var expected = requirements.Digest();
        if (string.Equals(consent.Trim(), expected, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // App requirements without experience-only fields keep the historic AppConsent digest.
        return requirements.RequiredContracts.Length == 0
            && requirements.ScreenAppKeys.Length == 0
            && string.Equals(consent.Trim(), AppConsent.Of(requirements.ToAppRequirements()), StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Compiles a capability's payload before it is recorded as installed.</summary>
public interface ICapabilityCompiler
{
    Task CompileAsync(CapabilityArtifact artifact, ReadOnlyMemory<byte> payload, CancellationToken ct = default);
}

/// <summary>A compiler that accepts every artifact (apps compile on deploy; only packages need an edge precompile).</summary>
internal sealed class NoOpCapabilityCompiler : ICapabilityCompiler
{
    public Task CompileAsync(CapabilityArtifact artifact, ReadOnlyMemory<byte> payload, CancellationToken ct = default) => Task.CompletedTask;
}

/// <summary>Verifies a capability's requirements are satisfied by the brain before anything is installed.</summary>
public interface ICapabilityCheck
{
    Task<string?> Missing(string brain, CapabilityRequirements requirements, CancellationToken ct = default);
}

internal sealed class NoCapabilityCheck : ICapabilityCheck
{
    public Task<string?> Missing(string brain, CapabilityRequirements requirements, CancellationToken ct = default)
        => Task.FromResult<string?>(null);
}

/// <summary>The one per-brain ledger of installations. Implemented by the <c>apps.installations</c> neuron.</summary>
public interface IInstallationStore
{
    Task<Installation[]> List(CancellationToken ct = default);

    Task<Installation?> Read(CapabilityRef id, CancellationToken ct = default);

    Task<Installation> Write(Installation installation, CancellationToken ct = default);

    Task<bool> Remove(CapabilityRef id, CancellationToken ct = default);

    Task<string[]> ListMigrated(CancellationToken ct = default);

    Task MarkMigrated(string[] keys, CancellationToken ct = default);
}

/// <summary>Outcome of the one install/update/uninstall pipeline for any capability kind.</summary>
public enum InstallationOutcomeKind
{
    Installed = 0,
    NeedsConsent = 1,
    Refused = 2,
}

public sealed record InstallationOutcome(
    InstallationOutcomeKind Kind,
    CapabilityRef? Id,
    string? CasHash = null,
    Installation? Installation = null,
    CapabilityRequirements? Requirements = null,
    string? Message = null)
{
    public bool Ok => Kind == InstallationOutcomeKind.Installed;

    public static InstallationOutcome Installed(Installation installation, string? casHash = null)
        => new(InstallationOutcomeKind.Installed, installation.Id, casHash ?? installation.CasHash, installation, installation.Requirements);

    public static InstallationOutcome NeedsConsent(CapabilityRef id, CapabilityRequirements requirements, string? message = null)
        => new(InstallationOutcomeKind.NeedsConsent, id, null, null, requirements, message ?? "Review what this capability asks for, then install again.");

    public static InstallationOutcome Refused(CapabilityRef? id, string message)
        => new(InstallationOutcomeKind.Refused, id, null, null, null, message);
}

/// <summary>The request every install/update goes through, whatever the capability kind.</summary>
public sealed record InstallationRequest(
    CapabilityRef Id,
    CapabilityKind Kind,
    string? Version = null,
    string? Digest = null,
    string? Consent = null,
    Dictionary<string, string>? Bindings = null,
    Guid OperationId = default,
    string? Name = null);

/// <summary>
/// The one install pipeline: validate consent digest, check capabilities, fetch/create the CAS payload, verify the CAS
/// hash, compile when needed, write the <see cref="Installation"/> and let the ledger publish <see cref="InstallationChanged"/>.
/// </summary>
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
        if (artifact is null)
        {
            return InstallationOutcome.Refused(request.Id, $"'{request.Id}' is not in the catalog.");
        }

        return await ApplyAsync(brain, request, artifact, updating: null, ct).ConfigureAwait(true);
    }

    public async Task<InstallationOutcome> UpdateAsync(string brain, InstallationRequest request, CapabilityArtifact? artifact = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var current = await store.Read(request.Id, ct).ConfigureAwait(true);
        if (current is null)
        {
            return InstallationOutcome.Refused(request.Id, $"'{request.Id}' is not installed.");
        }

        artifact ??= await catalog.Resolve(request.Id.Publisher, request.Id.Slug, request.Version, request.Digest, ct).ConfigureAwait(true);
        if (artifact is null)
        {
            return InstallationOutcome.Refused(request.Id, $"'{request.Id}' is not in the catalog.");
        }

        return await ApplyAsync(brain, request, artifact, updating: current, ct).ConfigureAwait(true);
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
        if (current is null)
        {
            return InstallationOutcome.Refused(id, $"'{id}' is not installed.");
        }

        if (current.Enabled == enabled)
        {
            return InstallationOutcome.Installed(current);
        }

        var written = await store.Write(current.WithEnabled(enabled), ct).ConfigureAwait(true);
        return InstallationOutcome.Installed(written);
    }

    private async Task<InstallationOutcome> ApplyAsync(
        string brain,
        InstallationRequest request,
        CapabilityArtifact artifact,
        Installation? updating,
        CancellationToken ct)
    {
        var requirements = artifact.Requirements;
        var toConsent = updating is null
            ? requirements
            : CapabilityRequirements.Added(updating.Requirements, requirements);
        var consentNeeded = !_consent.Accepted(toConsent, request.Consent)
            && (updating is null || !toConsent.IsEmpty || toConsent.RequiredContracts.Length > 0 || toConsent.ScreenAppKeys.Length > 0);
        if (consentNeeded)
        {
            var shown = updating is null ? requirements : toConsent;
            return InstallationOutcome.NeedsConsent(artifact.Id, shown);
        }

        if (await _check.Missing(brain, requirements, ct).ConfigureAwait(true) is { Length: > 0 } missing)
        {
            return InstallationOutcome.Refused(artifact.Id, missing);
        }

        var payload = await cas.GetAsync(brain, artifact.CasHash, ct).ConfigureAwait(true);
        if (payload is null || payload.Length == 0)
        {
            return InstallationOutcome.Refused(artifact.Id, $"The content of '{artifact.Id}' is not in the content store.");
        }

        var actualHash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(payload));
        if (!string.Equals(actualHash, artifact.CasHash, StringComparison.OrdinalIgnoreCase))
        {
            return InstallationOutcome.Refused(artifact.Id, $"The content of '{artifact.Id}' failed its CAS hash verification.");
        }

        await _compiler.CompileAsync(artifact, payload, ct).ConfigureAwait(true);

        var installation = new Installation(
            Id: artifact.Id,
            Kind: artifact.Kind,
            Version: artifact.Version,
            Digest: artifact.Digest,
            CasHash: artifact.CasHash,
            Requirements: requirements,
            Bindings: request.Bindings is { Count: > 0 } bindings
                ? StringEntry.From(bindings)
                : updating?.Bindings ?? [],
            Enabled: true,
            InstalledAt: updating?.InstalledAt ?? _time.GetUtcNow(),
            Name: request.Name ?? updating?.Name,
            Title: artifact.Title,
            Consent: requirements.IsEmpty && requirements.RequiredContracts.Length == 0 && requirements.ScreenAppKeys.Length == 0
                ? null
                : requirements.Digest(),
            Source: artifact.Source ?? updating?.Source);

        var written = await store.Write(installation, ct).ConfigureAwait(true);
        return InstallationOutcome.Installed(written, artifact.CasHash);
    }
}
