using System.Text;
using IntoChat.Sdk.Secrets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Custody.Secrets;

public sealed class SecretVaultOptions
{
    public const string SectionName = "IntoChat:Secrets";

    public string ActiveBackendId { get; set; } = "hanzhad/pin-vault";
}

public sealed class OsSecretVault(
    IServiceProvider services,
    IOptionsMonitor<SecretVaultOptions> options) : ISecretVault
{
    public async ValueTask<ScopedSecretRef> SetAsync(string key, string value, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);

        var backend = ResolveBackend();
        var bytes = Encoding.UTF8.GetBytes(value);
        await backend.WriteAsync(key, bytes, ct);
        return new ScopedSecretRef(key);
    }

    public async ValueTask<string?> GetAsync(ScopedSecretRef reference, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reference.Key);

        var backend = ResolveBackend();
        var bytes = await backend.ReadAsync(reference.Key, ct);
        return bytes is { } data ? Encoding.UTF8.GetString(data.Span) : null;
    }

    public async ValueTask DeleteAsync(ScopedSecretRef reference, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reference.Key);

        var backend = ResolveBackend();
        await backend.DeleteAsync(reference.Key, ct);
    }

    private ISecretBackend ResolveBackend()
    {
        var backendId = options.CurrentValue.ActiveBackendId;
        if (string.IsNullOrWhiteSpace(backendId))
        {
            throw new InvalidOperationException("No active secret backend is configured.");
        }

        return services.GetKeyedService<ISecretBackend>(backendId)
            ?? throw new InvalidOperationException($"Secret backend '{backendId}' is not registered.");
    }
}
