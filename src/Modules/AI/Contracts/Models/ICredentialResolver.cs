using DigitalBrain;

namespace IntoChat.OS.Modules.AI.Models;

/// <summary>
/// Resolves cloud AI provider API keys from per-brain Vault storage with fallback to host configuration.
/// </summary>
public interface ICredentialResolver
{
    ValueTask<string?> ResolveApiKeyAsync(BrainId brainId, AiProvider provider, CancellationToken ct = default);
}
