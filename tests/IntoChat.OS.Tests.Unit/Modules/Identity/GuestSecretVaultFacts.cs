using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Secrets;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Secrets;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Authority;

// A try-* guest keeps secrets in RAM for the life of its ephemeral brain: it stores them without claiming the brain, apps acting
// for it in that brain resolve them, nobody else does, and they vanish when the brain expires or move out when it is claimed.
public sealed class GuestSecretVaultFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static EdgeAuthority Edge => IntoChat.OS.Tests.TestEdge.Authority;

    [Fact]
    public async Task AGuestStoresASecretInRamAndAnAppActingForItResolvesIt()
    {
        var (vault, store, durable, ambient, guest, _) = Arrange();

        ambient.Current = Edge.Guest(guest, guest, new BrainId(guest));
        var stored = await vault.Set("muncly-token", "Muncly", "sk-live-guest-value", Ct);

        Assert.Equal(SecretVaultStatus.Ok, stored.Status);
        Assert.Equal($"secret://{guest}/muncly-token", stored.Secret!.Reference);
        Assert.Equal(0, durable.Sets);
        Assert.Equal(1, store.Count);

        ambient.Current = Edge.App("muncly", new Actor.Person(guest, guest), new BrainId(guest));
        var resolved = await vault.Resolve(stored.Secret, Ct);
        Assert.Equal("sk-live-guest-value", resolved.Value);
    }

    [Fact]
    public async Task AnAppActingForTheGuestCannotWriteItsVault()
    {
        var (vault, store, durable, ambient, guest, _) = Arrange();

        ambient.Current = Edge.App("muncly", new Actor.Person(guest, guest), new BrainId(guest));
        await vault.Set("muncly-token", "Muncly", "sk-live-guest-value", Ct);

        Assert.Equal(0, store.Count);
        Assert.Equal(1, durable.Sets);
    }

    [Fact]
    public async Task AnotherBrainNeverResolvesAGuestsSecret()
    {
        var (vault, _, _, ambient, guest, _) = Arrange();
        ambient.Current = Edge.Guest(guest, guest, new BrainId(guest));
        var stored = (await vault.Set("muncly-token", "Muncly", "sk-live-guest-value", Ct)).Secret!;

        ambient.Current = Edge.Person("mallory", "mallory", new BrainId("brain-mallory"));
        Assert.NotEqual(SecretVaultStatus.Ok, (await vault.Resolve(stored, Ct)).Status);

        // The guest's principal in another brain is not the guest's brain either.
        ambient.Current = Edge.App("muncly", new Actor.Person(guest, guest), new BrainId("brain-mallory"));
        Assert.NotEqual(SecretVaultStatus.Ok, (await vault.Resolve(stored, Ct)).Status);
    }

    [Fact]
    public async Task SecretsLeaveRamWhenTheGuestBrainExpires()
    {
        var (vault, store, _, ambient, guest, clock) = Arrange();
        ambient.Current = Edge.Guest(guest, guest, new BrainId(guest));
        var stored = (await vault.Set("muncly-token", "Muncly", "sk-live-guest-value", Ct)).Secret!;

        clock.Advance(BrainResidency.Ephemeral.DefaultIdleTtl + TimeSpan.FromMinutes(1));

        Assert.NotEqual(SecretVaultStatus.Ok, (await vault.Resolve(stored, Ct)).Status);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public async Task ClaimMovesTheGuestsSecretsIntoTheDurableVaultAndThenOutOfRam()
    {
        var (vault, store, _, ambient, guest, _) = Arrange();
        ambient.Current = Edge.Guest(guest, guest, new BrainId(guest));
        await vault.Set("muncly-token", "Muncly", "sk-live-guest-value", Ct);
        await vault.Set("openai", "OpenAI", "sk-guest-openai", Ct);
        var durable = new Dictionary<string, string>(StringComparer.Ordinal);

        var stored = await store.PromoteAsync(guest, name => Task.FromResult(durable.ContainsKey(name)),
            secret => { durable[secret.Name] = secret.Value; return Task.CompletedTask; });

        Assert.Equal(2, stored);
        Assert.Equal("sk-live-guest-value", durable["muncly-token"]);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public async Task ClaimNeverOverwritesASecretTheOwnerAlreadyHolds()
    {
        var (vault, store, _, ambient, guest, _) = Arrange();
        ambient.Current = Edge.Guest(guest, guest, new BrainId(guest));
        await vault.Set("openai", "OpenAI", "sk-guest-openai", Ct);
        await vault.Set("muncly-token", "Muncly", "sk-live-guest-value", Ct);
        var durable = new Dictionary<string, string>(StringComparer.Ordinal) { ["openai"] = "sk-owner-own-key" };

        var stored = await store.PromoteAsync(guest, name => Task.FromResult(durable.ContainsKey(name)),
            secret => { durable[secret.Name] = secret.Value; return Task.CompletedTask; });

        Assert.Equal(1, stored);
        Assert.Equal("sk-owner-own-key", durable["openai"]);
        Assert.Equal("sk-live-guest-value", durable["muncly-token"]);
    }

    [Fact]
    public async Task AFailedDurableWriteKeepsEveryGuestSecretInRam()
    {
        var (vault, store, _, ambient, guest, _) = Arrange();
        ambient.Current = Edge.Guest(guest, guest, new BrainId(guest));
        var stored = (await vault.Set("muncly-token", "Muncly", "sk-live-guest-value", Ct)).Secret!;
        await vault.Set("openai", "OpenAI", "sk-guest-openai", Ct);
        var writes = 0;

        await Assert.ThrowsAsync<InvalidOperationException>(() => store.PromoteAsync(guest, _ => Task.FromResult(false),
            _ => ++writes == 2 ? throw new InvalidOperationException("vault unavailable") : Task.CompletedTask));

        Assert.Equal(2, store.Count);
        ambient.Current = Edge.App("muncly", new Actor.Person(guest, guest), new BrainId(guest));
        Assert.Equal("sk-live-guest-value", (await vault.Resolve(stored, Ct)).Value);
    }

    [Fact]
    public async Task APersistentBrainUsesTheDurableVault()
    {
        var (vault, store, durable, ambient, _, _) = Arrange();
        ambient.Current = Edge.Person("alice", "alice", new BrainId("alice"));

        await vault.Set("openai", "OpenAI", "sk-alice", Ct);

        Assert.Equal(1, durable.Sets);
        Assert.Equal(0, store.Count);
    }

    private static (GuestSecretVault Vault, EphemeralSecretStore Store, RecordingVault Durable, Ambient Ambient, string Guest, Clock Clock) Arrange()
    {
        var clock = new Clock();
        var registry = new EphemeralBrainRegistry(clock, Options.Create(new EphemeralBrainOptions()));
        var guest = registry.Mint().BrainId;
        Assert.True(GuestSurface.IsGuestPrincipal(guest));
        var store = new EphemeralSecretStore(() => registry);
        var durable = new RecordingVault();
        var ambient = new Ambient();
        return (new GuestSecretVault(durable, store, ambient), store, durable, ambient, guest, clock);
    }

    private sealed class Ambient : ICallerAmbient
    {
        public Caller? Current { get; set; }
    }

    private sealed class RecordingVault : ISecretVaultPort
    {
        public int Sets { get; private set; }

        public Task<SecretVaultResult> Set(string name, string label, string value, CancellationToken cancellationToken)
        {
            Sets++;
            return Task.FromResult(SecretVaultResult.Denied);
        }

        public Task<SecretVaultStatus> Remove(string name, CancellationToken cancellationToken) => Task.FromResult(SecretVaultStatus.Denied);

        public Task<SecretVaultResult> Resolve(SecretRef secret, CancellationToken cancellationToken) => Task.FromResult(SecretVaultResult.NotFound);
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        public void Advance(TimeSpan delta) => now += delta;
        public override DateTimeOffset GetUtcNow() => now;
    }
}
