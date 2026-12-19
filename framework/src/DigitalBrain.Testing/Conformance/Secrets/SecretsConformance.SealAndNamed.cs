using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Secrets;
using Xunit;

namespace DigitalBrain.Testing.Conformance.Secrets;

public abstract partial class SecretsConformance<TSecrets>
{
    [Fact(Timeout = Timeout)]
    public async Task SealThenOpenRoundTrips()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var seed = RandomNumberGenerator.GetBytes(20);
        var context = $"auth/totp/{NewName()}";
        using (s.Callers.As(Owner))
        {
            var sealedSecret = await s.Secrets.Seal(context, seed, ct).ConfigureAwait(false);
            Assert.Equal(seed, await s.Secrets.Open(context, sealedSecret, ct).ConfigureAwait(false));
            Assert.Empty(await s.Secrets.Open($"{context}/empty", await s.Secrets.Seal($"{context}/empty", ReadOnlyMemory<byte>.Empty, ct).ConfigureAwait(false), ct).ConfigureAwait(false));
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task OpenWithOtherContextIsDenied()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var context = $"auth/totp/{NewName()}";
        using (s.Callers.As(Owner))
        {
            var sealedSecret = await s.Secrets.Seal(context, RandomNumberGenerator.GetBytes(20), ct).ConfigureAwait(false);
            await Assert.ThrowsAsync<SecretDenied>(() => s.Secrets.Open($"auth/totp/{NewName()}", sealedSecret, ct)).ConfigureAwait(false);
            var bytes = Convert.FromBase64String(sealedSecret.Cipher);
            bytes[^1] ^= 0x01;
            await Assert.ThrowsAsync<SecretDenied>(() => s.Secrets.Open(context, sealedSecret with { Cipher = Convert.ToBase64String(bytes) }, ct)).ConfigureAwait(false);
            await Assert.ThrowsAsync<SecretDenied>(() => s.Secrets.Open(context, sealedSecret with { KeyId = $"{sealedSecret.KeyId}-other" }, ct)).ConfigureAwait(false);
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task SealedValueDoesNotContainPlaintext()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var plain = NewValue();
        var bytes = Encoding.UTF8.GetBytes(plain);
        var context = $"auth/totp/{NewName()}";
        using (s.Callers.As(Owner))
        {
            var first = await s.Secrets.Seal(context, bytes, ct).ConfigureAwait(false);
            var second = await s.Secrets.Seal(context, bytes, ct).ConfigureAwait(false);
            var json = JsonSerializer.Serialize(first);
            Assert.Contains("\"cipher\"", json, StringComparison.Ordinal);
            Assert.Contains("\"keyId\"", json, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(first.Cipher) || string.IsNullOrWhiteSpace(first.KeyId), "the sealed value has no cipher or key id");
            foreach (var form in new[] { plain, Convert.ToBase64String(bytes), Convert.ToHexString(bytes) })
            {
                Assert.False(Leaks(json, form) || Leaks(first.ToString(), form), $"{context}: the sealed value carries the plaintext");
            }

            Assert.NotEqual(first.Cipher, second.Cipher);
        }

        var leaking = s.CapturedLogs().Count(line => Leaks(line, plain));
        Assert.True(leaking == 0, $"{context}: {leaking} captured log lines contain the plaintext");
    }

    [Fact(Timeout = Timeout)]
    public async Task NamedDeclaredSecretResolves()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var named = RequireNamed(s);
        using (s.Callers.As(AsModule(Owner, named.ModuleId)))
        {
            var secret = await s.Secrets.Named(named.Name, ct).ConfigureAwait(false);
            Assert.True(secret.IsSet, $"{named.Name} is not reported set");
            Assert.True(secret.IsNamed, $"{named.Name}: {secret.Reference} is not a named reference");
            Assert.False(Leaks(secret.ToString(), named.Value) || Leaks(JsonSerializer.Serialize(secret), named.Value), $"{named.Name}: the reference carries the value");
            Assert.True(named.Value == await s.Secrets.Resolve(secret, ct).ConfigureAwait(false), $"{named.Name} did not resolve to its value");
            var unset = await s.Secrets.Named($"{Declared(named)}:KitUnconfigured", ct).ConfigureAwait(false);
            Assert.False(unset.IsSet, $"{Declared(named)}:KitUnconfigured is reported set");
            await Assert.ThrowsAsync<SecretNotFound>(() => s.Secrets.Resolve(unset, ct)).ConfigureAwait(false);
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task NamedUndeclaredSecretIsDenied()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var named = RequireNamed(s);
        SecretRef secret;
        using (s.Callers.As(AsModule(Owner, named.ModuleId)))
        {
            secret = await s.Secrets.Named(named.Name, ct).ConfigureAwait(false);
            var undeclared = await Assert.ThrowsAsync<SecretDenied>(() => s.Secrets.Named($"kit-undeclared-{Guid.NewGuid():N}", ct)).ConfigureAwait(false);
            Assert.Equal("denied", undeclared.Code);
        }

        foreach (var caller in new[] { AsModule(Owner, $"kit-other-{Guid.NewGuid():N}"), Owner })
        {
            using (s.Callers.As(caller))
            {
                await Assert.ThrowsAsync<SecretDenied>(() => s.Secrets.Named(named.Name, ct)).ConfigureAwait(false);
                var denied = await Assert.ThrowsAsync<SecretDenied>(() => s.Secrets.Resolve(secret, ct)).ConfigureAwait(false);
                Assert.False(Leaks(denied.ToString(), named.Value), $"{named.Name}: the denied error carries the value");
            }
        }
    }

    private static Caller AsModule(Caller owner, string module)
        => new(new Actor.Module(module), owner.Brain);

    private static KitNamedSecret RequireNamed(SecretsSubject s)
    {
        Assert.SkipWhen(s.Named is null, "the subject declares no named secret");
        return s.Named!;
    }

    private static string Declared(KitNamedSecret named)
    {
        var colon = named.Name.IndexOf(':', StringComparison.Ordinal);
        return colon < 0 ? named.Name : named.Name[..colon];
    }
}
