using DigitalBrain.State;

namespace IntoChat.OS.Modules.Apps.Installations;

public interface ICapabilityCas
{
    ValueTask<string> PutAsync(string brain, ReadOnlyMemory<byte> content, CancellationToken ct = default);
    ValueTask<byte[]?> GetAsync(string brain, string casHash, CancellationToken ct = default);
}

internal sealed class BrainCasStoreAdapter(IBrainCasStore? inner) : ICapabilityCas
{
    private readonly IBrainCasStore? _inner = inner;

    public async ValueTask<string> PutAsync(string brain, ReadOnlyMemory<byte> content, CancellationToken ct = default)
        => _inner is null ? CanonicalSha256.Hex(content.Span) : await _inner.PutContentAsync(new DigitalBrain.BrainId(brain), content, ct).ConfigureAwait(false);

    public async ValueTask<byte[]?> GetAsync(string brain, string casHash, CancellationToken ct = default)
        => _inner is null ? null : await _inner.GetContentAsync(new DigitalBrain.BrainId(brain), casHash, ct).ConfigureAwait(false);
}

internal sealed class MemoryCapabilityCas : ICapabilityCas
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> _blobs = new(StringComparer.OrdinalIgnoreCase);

    public ValueTask<string> PutAsync(string brain, ReadOnlyMemory<byte> content, CancellationToken ct = default)
    {
        var hash = CanonicalSha256.Hex(content.Span);
        _blobs[$"{brain}:{hash}"] = content.ToArray();
        return ValueTask.FromResult(hash);
    }

    public ValueTask<byte[]?> GetAsync(string brain, string casHash, CancellationToken ct = default)
        => ValueTask.FromResult(_blobs.TryGetValue($"{brain}:{casHash}", out var content) ? content.ToArray() : null);
}

public interface ICapabilityCatalog
{
    Task<CapabilityArtifact?> Resolve(string publisher, string slug, string? version, string? digest, CancellationToken ct = default);
    Task<bool> IsPublished(string publisher, string slug, CancellationToken ct = default);
    Task<CapabilityArtifact> Publish(CapabilityArtifact artifact, CancellationToken ct = default);
}

public interface ICapabilityConsentPolicy
{
    bool Accepted(CapabilityRequirements requirements, string? consent);
}

public sealed class DigestConsentPolicy : ICapabilityConsentPolicy
{
    public static DigestConsentPolicy Instance { get; } = new();

    public bool Accepted(CapabilityRequirements requirements, string? consent)
    {
        if (requirements.IsEmpty && requirements.RequiredContracts.Length == 0 && requirements.ScreenAppKeys.Length == 0) { return true; }
        if (string.IsNullOrWhiteSpace(consent)) { return false; }
        if (string.Equals(consent.Trim(), requirements.Digest(), StringComparison.OrdinalIgnoreCase)) { return true; }
        return requirements.RequiredContracts.Length == 0
            && requirements.ScreenAppKeys.Length == 0
            && string.Equals(consent.Trim(), AppConsent.Of(requirements.ToAppRequirements()), StringComparison.OrdinalIgnoreCase);
    }
}

public interface ICapabilityCompiler
{
    Task CompileAsync(CapabilityArtifact artifact, ReadOnlyMemory<byte> payload, CancellationToken ct = default);
}

internal sealed class NoOpCapabilityCompiler : ICapabilityCompiler
{
    public Task CompileAsync(CapabilityArtifact artifact, ReadOnlyMemory<byte> payload, CancellationToken ct = default) => Task.CompletedTask;
}

public interface ICapabilityCheck
{
    Task<string?> Missing(string brain, CapabilityRequirements requirements, CancellationToken ct = default);
}

internal sealed class NoCapabilityCheck : ICapabilityCheck
{
    public Task<string?> Missing(string brain, CapabilityRequirements requirements, CancellationToken ct = default) => Task.FromResult<string?>(null);
}

public interface IInstallationStore
{
    Task<Installation[]> List(CancellationToken ct = default);
    Task<Installation?> Read(CapabilityRef id, CancellationToken ct = default);
    Task<Installation> Write(Installation installation, CancellationToken ct = default);
    Task<bool> Remove(CapabilityRef id, CancellationToken ct = default);
    Task<string[]> ListMigrated(CancellationToken ct = default);
    Task MarkMigrated(string[] keys, CancellationToken ct = default);
}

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
    public static InstallationOutcome Refused(CapabilityRef? id, string message) => new(InstallationOutcomeKind.Refused, id, null, null, null, message);
}

public sealed record InstallationRequest(
    CapabilityRef Id, CapabilityKind Kind, string? Version = null, string? Digest = null,
    string? Consent = null, Dictionary<string, string>? Bindings = null, Guid OperationId = default, string? Name = null);
