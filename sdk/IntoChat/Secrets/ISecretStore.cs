using IntoChat.Capabilities.Secrets;

namespace IntoChat.Secrets;

public sealed record SecretDeclaration(
    string Key,
    string Label,
    bool Required = false,
    string[]? AllowedSniHosts = null);

public interface ISecretStore
{
    Task<SecretRef> SetAsync(string name, string label, string plaintextValue, CancellationToken ct = default);

    Task<SecretRef?> FindAsync(string name, CancellationToken ct = default);

    Task RemoveAsync(string name, CancellationToken ct = default);
}
