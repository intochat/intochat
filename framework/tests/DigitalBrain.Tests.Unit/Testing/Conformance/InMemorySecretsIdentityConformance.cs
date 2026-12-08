using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Modules;
using DigitalBrain.Testing.Conformance;
using DigitalBrain.Testing.Conformance.Identity;
using DigitalBrain.Testing.Conformance.Secrets;

namespace DigitalBrain.Testing.Tests.Unit.Conformance;

public sealed class InMemorySecretsIdentityConformance
{
    [Fact]
    public async Task InMemorySecrets_StoresResolvesSealsOpensAndDeniesForeignCallersWithoutLeakingSecrets()
    {
        var ct = TestContext.Current.CancellationToken;
        var callers = new AmbientCallerScope();
        var secrets = new InMemorySecrets(callers) { Declarations = KitDeclarations.Identity };
        secrets.Provide(KitDeclarations.NamedSecret.Name, KitDeclarations.NamedSecret.Value);

        var ada = new Caller(new Actor.Person("kit-ada", "kit-ada-account"), new BrainId("kit-ada-brain"));
        var bob = new Caller(new Actor.Person("kit-bob", "kit-bob-account"), new BrainId("kit-bob-brain"));

        DigitalBrain.Capabilities.Secrets.SecretRef secret;
        using (callers.As(ada))
        {
            secret = await secrets.Set("api-key", "API Key", "secret-val-123", ct);
            Assert.DoesNotContain("secret-val-123", secret.Reference, StringComparison.Ordinal);
            Assert.Equal("secret-val-123", await secrets.Resolve(secret, ct));

            var sealedBytes = await secrets.Seal("ctx-1", "payload"u8.ToArray(), ct);
            Assert.Equal("payload"u8.ToArray(), await secrets.Open("ctx-1", sealedBytes, ct));
        }

        using (callers.As(bob))
        {
            await Assert.ThrowsAnyAsync<Exception>(() => secrets.Resolve(secret, ct));
        }

        Assert.All(secrets.Log, line => Assert.DoesNotContain("secret-val-123", line, StringComparison.Ordinal));
    }

    [Fact]
    public async Task InMemoryIdentity_ProvisionsBrainsManagesMembersAndEnforcesOwnerGrants()
    {
        var ct = TestContext.Current.CancellationToken;
        var callers = new AmbientCallerScope();
        var identity = new InMemoryIdentity(callers) { Declarations = KitDeclarations.Identity };

        var provision = await identity.SignIn("p-ada", ct);
        Assert.NotEmpty(provision.BrainId);
        Assert.Contains(await identity.BrainsOf("p-ada", ct), b => b == new BrainEntry(provision.BrainId, BrainKind.Personal));

        var owner = new Caller(new Actor.Person("p-ada", provision.AccountId), new BrainId(provision.BrainId));
        var stranger = new Caller(new Actor.Person("p-bob", "acc-bob"), new BrainId(provision.BrainId));
        var sampleGrant = new Grant { AppId = "notes", SemanticTypeId = "kit.note", Mode = GrantMode.Always, WorkspaceId = provision.BrainId };

        using (callers.As(stranger))
        {
            await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() => identity.GrantAsOwner(sampleGrant, ct));
        }

        using (callers.As(owner))
        {
            _ = await identity.GrantAsOwner(sampleGrant, ct);
            Assert.Single(await identity.ListGrants(provision.BrainId, ct));
            await identity.RevokeAsOwner("notes", "kit.note", GrantMode.Always, ct);
            Assert.Empty(await identity.ListGrants(provision.BrainId, ct));
        }
    }
}

internal static class KitDeclarations
{
    public const string PrivilegedModule = "kit-auth";

    public static KitNamedSecret NamedSecret { get; } = new(PrivilegedModule, "kit-issuer:SigningKey", $"v-{Guid.NewGuid():N}");

    public static ModuleDeclarations Identity { get; } = new([new ModuleManifest([], [], [], [], [Secret.Named("kit-issuer")])
    {
        Id = PrivilegedModule,
        Privileged = [new(Capability.Identity.V1, "Issue"), new(Capability.Identity.V1, "End"), new(Capability.Identity.V1, "Validate")],
    }]);
}
