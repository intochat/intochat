using System.Reflection;
using System.Text.Json;

namespace DigitalBrain.Capabilities.Secrets.Tests.Unit;

public sealed class SecretsContractFacts
{
    [Fact]
    public async Task SecretsCapabilityAndLegacyVaultPortEnforceShapesAndValueRedaction()
    {
        var ct = TestContext.Current.CancellationToken;
        var attribute = typeof(ISecrets).GetCustomAttribute<CapabilityAttribute>();
        Assert.NotNull(attribute);
        Assert.Equal(Capability.Secrets.V1, attribute.Id);

        var parameters = typeof(ISecrets).GetMethods().SelectMany(method => method.GetParameters()).ToList();
        Assert.NotEmpty(parameters);
        Assert.DoesNotContain(parameters, parameter => parameter.ParameterType.Name.Contains("Caller", StringComparison.Ordinal));
        Assert.Equal(["Named", "Open", "Remove", "Resolve", "Seal", "Set"], typeof(ISecrets).GetMethods().Select(method => method.Name).Order(StringComparer.Ordinal));
        Assert.Equal(typeof(Task<SecretRef>), typeof(ISecrets).GetMethod("Set")!.ReturnType);
        Assert.Equal(typeof(Task<string>), typeof(ISecrets).GetMethod("Resolve")!.ReturnType);
        Assert.Equal(typeof(SecretRef), typeof(ISecrets).GetMethod("Resolve")!.GetParameters()[0].ParameterType);

        var portParams = typeof(ISecretVaultPort).GetMethods().SelectMany(method => method.GetParameters()).ToList();
        Assert.NotEmpty(portParams);
        Assert.DoesNotContain(portParams, parameter => parameter.ParameterType.Name.Contains("Caller", StringComparison.Ordinal));

        ISecrets secrets = new MemorySecrets();
        var reference = await secrets.Set("github", "GitHub token", "s3cr3t-value", ct);
        Assert.True(reference.IsSet);
        Assert.DoesNotContain("s3cr3t-value", reference.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("s3cr3t-value", JsonSerializer.Serialize(reference), StringComparison.Ordinal);
        Assert.Equal("s3cr3t-value", await secrets.Resolve(reference, ct));

        await secrets.Remove("github", ct);
        var error = await Assert.ThrowsAsync<SecretNotFound>(() => secrets.Resolve(reference, ct));
        Assert.Equal("github", error.Name);
        await Assert.ThrowsAsync<SecretNotFound>(() => secrets.Resolve(SecretRef.Unset("github", "GitHub token"), ct));

        ISecretVaultPort port = new LegacyPort();
        Assert.Null(await port.Seal("auth/totp/p", new byte[] { 1 }, ct));
        Assert.Null(await port.Open("auth/totp/p", new SealedSecret { Cipher = "AAAA", KeyId = "k" }, ct));
        Assert.Equal(SecretVaultStatus.Denied, (await port.Named("signin-issuer", ct)).Status);
    }

    [Fact]
    public void SecretRefSealedSecretAndErrorsRoundTripWithoutLeakingValues()
    {
        var sealedSecret = new SealedSecret { Cipher = "AAAA", KeyId = "k1" };
        var sealedJson = JsonSerializer.Serialize(sealedSecret);
        Assert.Equal("""{"cipher":"AAAA","keyId":"k1"}""", sealedJson);
        Assert.Equal(sealedSecret, JsonSerializer.Deserialize<SealedSecret>(sealedJson));

        var named = SecretRef.Unset(SecretRef.NamedPrefix + "signin-issuer:SigningKey", "signin-issuer:SigningKey");
        Assert.True(named.IsNamed);
        Assert.False(new SecretRef { Reference = "brain/github" }.IsNamed);
        Assert.DoesNotContain("isNamed", JsonSerializer.Serialize(named), StringComparison.OrdinalIgnoreCase);

        var reference = new SecretRef { Reference = "github", Label = "GitHub token", Status = SecretStatus.Set };
        var json = JsonSerializer.Serialize(reference);
        Assert.Equal(reference, JsonSerializer.Deserialize<SecretRef>(json));
        Assert.Contains("\"reference\":\"github\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("isSet", json, StringComparison.OrdinalIgnoreCase);

        var defaultRef = new SecretRef();
        Assert.False(defaultRef.IsSet);
        Assert.Equal("", defaultRef.Reference);

        var unset = SecretRef.Unset("github", "GitHub token");
        Assert.Equal((SecretStatus.Unset, "github", "GitHub token"), (unset.Status, unset.Reference, unset.Label));
        Assert.Equal(["IsNamed", "IsSet", "Label", "Reference", "Status"], typeof(SecretRef).GetProperties().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal("secret github (set)", reference.ToString());
        Assert.Equal("secret github (unset)", SecretRef.Unset("github", "x").ToString());

        var notFound = new SecretNotFound("github");
        var denied = new SecretDenied("github");
        Assert.Equal(("secret not-found: github", "not-found"), (notFound.Message, notFound.Code));
        Assert.Equal(("secret denied: github", "denied"), (denied.Message, denied.Code));
        Assert.IsAssignableFrom<SecretException>(denied);
        Assert.Throws<ArgumentException>(() => new SecretNotFound(" "));
    }

    private sealed class MemorySecrets : ISecrets
    {
        private readonly Dictionary<string, string> values = new(StringComparer.Ordinal);
        public Task<SecretRef> Set(string name, string label, string value, CancellationToken cancellationToken = default)
        {
            values[name] = value;
            return Task.FromResult(new SecretRef { Reference = name, Label = label, Status = SecretStatus.Set });
        }
        public Task Remove(string name, CancellationToken cancellationToken = default) { values.Remove(name); return Task.CompletedTask; }
        public Task<string> Resolve(SecretRef secret, CancellationToken cancellationToken = default) =>
            secret.IsSet && values.TryGetValue(secret.Reference, out var value) ? Task.FromResult(value) : Task.FromException<string>(new SecretNotFound(secret.Reference));
        public Task<SealedSecret> Seal(string context, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<byte[]> Open(string context, SealedSecret sealedSecret, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SecretRef> Named(string name, CancellationToken cancellationToken = default) => throw new SecretDenied(name);
    }

    private sealed class LegacyPort : ISecretVaultPort
    {
        public Task<SecretVaultResult> Set(string name, string label, string value, CancellationToken cancellationToken) => Task.FromResult(SecretVaultResult.Denied);
        public Task<SecretVaultStatus> Remove(string name, CancellationToken cancellationToken) => Task.FromResult(SecretVaultStatus.Denied);
        public Task<SecretVaultResult> Resolve(SecretRef secret, CancellationToken cancellationToken) => Task.FromResult(SecretVaultResult.Denied);
    }
}
