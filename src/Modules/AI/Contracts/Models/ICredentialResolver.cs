using DigitalBrain;

namespace IntoChat.OS.Modules.AI.Models;

public sealed record ResolvedCredentials(string? ApiKey, string? Endpoint = null);

/// <summary>
/// Resolves cloud AI provider credentials from per-brain Vault storage with fallback to host configuration.
/// </summary>
public interface ICredentialResolver
{
    ValueTask<ResolvedCredentials> ResolveAsync(BrainId? brainId, AiProvider provider, CancellationToken ct = default);
}
