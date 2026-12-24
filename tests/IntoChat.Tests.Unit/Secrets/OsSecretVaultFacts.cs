using System.Collections.Concurrent;
using IntoChat.OS.Custody.Secrets;
using IntoChat.Sdk.Secrets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.Tests.Unit.Secrets;

public sealed class OsSecretVaultFacts
{
    [Fact]
    public async Task OsSecretVault_routes_operations_to_active_keyed_backend()
    {
        var pinVault = new InMemorySecretBackend("hanzhad/pin-vault");
        var vaultwarden = new InMemorySecretBackend("vaultwarden/server");

        var services = new ServiceCollection();
        services.AddKeyedSingleton<ISecretBackend>(pinVault.BackendId, pinVault);
        services.AddKeyedSingleton<ISecretBackend>(vaultwarden.BackendId, vaultwarden);
        services.AddSingleton<IOptionsMonitor<SecretVaultOptions>>(
            new StaticOptionsMonitor(new SecretVaultOptions { ActiveBackendId = "vaultwarden/server" }));
        services.AddSingleton<ISecretVault, OsSecretVault>();

        await using var provider = services.BuildServiceProvider();
        var vault = provider.GetRequiredService<ISecretVault>();

        var secretRef = await vault.SetAsync("openai/api-key", "sk-test-123");
        var value = await vault.GetAsync(secretRef);

        Assert.Equal("sk-test-123", value);
        Assert.Null(await pinVault.ReadAsync("openai/api-key"));
        Assert.NotNull(await vaultwarden.ReadAsync("openai/api-key"));

        await vault.DeleteAsync(secretRef);
        Assert.Null(await vault.GetAsync(secretRef));
    }

    private sealed class InMemorySecretBackend(string backendId) : ISecretBackend
    {
        private readonly ConcurrentDictionary<string, byte[]> _store = new(StringComparer.Ordinal);

        public string BackendId => backendId;

        public ValueTask<bool> IsReadyAsync(CancellationToken ct = default) => ValueTask.FromResult(true);

        public ValueTask WriteAsync(string scopedKey, ReadOnlyMemory<byte> value, CancellationToken ct = default)
        {
            _store[scopedKey] = value.ToArray();
            return ValueTask.CompletedTask;
        }

        public ValueTask<ReadOnlyMemory<byte>?> ReadAsync(string scopedKey, CancellationToken ct = default)
            => ValueTask.FromResult(_store.TryGetValue(scopedKey, out var bytes) ? (ReadOnlyMemory<byte>?)bytes : null);

        public ValueTask DeleteAsync(string scopedKey, CancellationToken ct = default)
        {
            _store.TryRemove(scopedKey, out _);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StaticOptionsMonitor(SecretVaultOptions current) : IOptionsMonitor<SecretVaultOptions>
    {
        public SecretVaultOptions CurrentValue => current;

        public SecretVaultOptions Get(string? name) => current;

        public IDisposable? OnChange(Action<SecretVaultOptions, string?> listener) => null;
    }
}
