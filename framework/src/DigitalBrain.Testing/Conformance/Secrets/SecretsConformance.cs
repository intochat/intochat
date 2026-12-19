using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Secrets;
using Xunit;

namespace DigitalBrain.Testing.Conformance.Secrets;

public sealed record SecretsSubject(ISecrets Secrets, CallerScope Callers, Func<IReadOnlyList<string>> CapturedLogs)
{
    public KitNamedSecret? Named { get; init; }
}

public sealed record KitNamedSecret(string ModuleId, string Name, string Value);

public abstract partial class SecretsConformance<TSecrets> : ConformanceHarness<SecretsSubject> where TSecrets : ISecrets
{
    protected abstract Task<SecretsSubject> Connect(CancellationToken ct);

    protected sealed override Task<SecretsSubject> ConnectSubject(CancellationToken ct) => Connect(ct);

    protected virtual Caller Owner { get; } = new(new Actor.Person("kit-ada", "kit-ada-account"), new BrainId("kit-ada-brain"));

    protected virtual Caller Stranger { get; } = new(new Actor.Person("kit-bob", "kit-bob-account"), new BrainId("kit-bob-brain"));

    [Fact(Timeout = Timeout)]
    public async Task SetThenResolveReturnsValue()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var value = NewValue();
        using (s.Callers.As(Owner))
        {
            var secret = await s.Secrets.Set(NewName(), "Kit key", value, ct).ConfigureAwait(false);
            Assert.True(value == await s.Secrets.Resolve(secret, ct).ConfigureAwait(false), $"{secret.Reference} did not resolve to its value");
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task SetReturnsRefWithNameAndNoValue()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var value = NewValue();
        var name = NewName();
        using (s.Callers.As(Owner))
        {
            var secret = await s.Secrets.Set(name, "Kit label", value, ct).ConfigureAwait(false);
            Assert.True(secret.IsSet, $"{name} is not reported set");
            Assert.Equal("Kit label", secret.Label);
            Assert.False(string.IsNullOrWhiteSpace(secret.Reference), $"{name} has no reference");
            Assert.False(Leaks(secret.ToString(), value), $"{name}: ToString carries the value");
            Assert.False(Leaks(JsonSerializer.Serialize(secret), value), $"{name}: the JSON form carries the value");
            Assert.False(Leaks(secret.Reference, value) || Leaks(secret.Label, value), $"{name}: the reference carries the value");
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task RemoveThenResolveIsNotFound()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var name = NewName();
        using (s.Callers.As(Owner))
        {
            var secret = await s.Secrets.Set(name, "Kit key", NewValue(), ct).ConfigureAwait(false);
            await s.Secrets.Remove(name, ct).ConfigureAwait(false);
            var error = await Assert.ThrowsAsync<SecretNotFound>(() => s.Secrets.Resolve(secret, ct)).ConfigureAwait(false);
            Assert.Equal("not-found", error.Code);
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task OtherCallersSecretIsDenied()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        SecretRef secret;
        using (s.Callers.As(Owner))
        {
            secret = await s.Secrets.Set(NewName(), "Kit key", NewValue(), ct).ConfigureAwait(false);
        }

        using (s.Callers.As(Stranger))
        {
            var error = await Assert.ThrowsAsync<SecretDenied>(() => s.Secrets.Resolve(secret, ct)).ConfigureAwait(false);
            Assert.Equal("denied", error.Code);
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task OverwriteKeepsLatestValue()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var name = NewName();
        var latest = NewValue();
        using (s.Callers.As(Owner))
        {
            await s.Secrets.Set(name, "Kit key", NewValue(), ct).ConfigureAwait(false);
            var secret = await s.Secrets.Set(name, "Kit key", latest, ct).ConfigureAwait(false);
            Assert.True(latest == await s.Secrets.Resolve(secret, ct).ConfigureAwait(false), $"{name} did not keep the latest value");
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task ConcurrentSetsAreLastWriterWins()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var name = NewName();
        var values = Enumerable.Range(0, 8).Select(_ => NewValue()).ToList();
        using (s.Callers.As(Owner))
        {
            var refs = await Task.WhenAll(values.Select(value => s.Secrets.Set(name, "Kit key", value, ct))).ConfigureAwait(false);
            var stored = await s.Secrets.Resolve(refs[0], ct).ConfigureAwait(false);
            Assert.True(values.Contains(stored), $"{name} holds a value no writer wrote");
            var last = NewValue();
            var secret = await s.Secrets.Set(name, "Kit key", last, ct).ConfigureAwait(false);
            Assert.True(last == await s.Secrets.Resolve(secret, ct).ConfigureAwait(false), $"{name}: the later set did not win");
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task LargeValueRoundTrips()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var value = string.Concat(Enumerable.Repeat(NewValue(), 1 + (256 * 1024 / 40)));
        using (s.Callers.As(Owner))
        {
            var secret = await s.Secrets.Set(NewName(), "Kit large", value, ct).ConfigureAwait(false);
            var resolved = await s.Secrets.Resolve(secret, ct).ConfigureAwait(false);
            Assert.True(value == resolved, $"{secret.Reference}: the large value changed ({value.Length} chars in, {resolved.Length} out)");
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task ErrorsNeverCarryTheValue()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var value = NewValue();
        var name = NewName();
        SecretRef secret;
        using (s.Callers.As(Owner))
        {
            secret = await s.Secrets.Set(name, "Kit key", value, ct).ConfigureAwait(false);
        }

        using (s.Callers.As(Stranger))
        {
            var denied = await Assert.ThrowsAsync<SecretDenied>(() => s.Secrets.Resolve(secret, ct)).ConfigureAwait(false);
            Assert.False(Leaks(denied.ToString(), value), $"{name}: the denied error carries the value");
        }

        using (s.Callers.As(Owner))
        {
            await s.Secrets.Remove(name, ct).ConfigureAwait(false);
            var missing = await Assert.ThrowsAsync<SecretNotFound>(() => s.Secrets.Resolve(secret, ct)).ConfigureAwait(false);
            Assert.False(Leaks(missing.ToString(), value), $"{name}: the not-found error carries the value");
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task LogsNeverContainValue()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var value = NewValue();
        var name = NewName();
        SecretRef secret;
        using (s.Callers.As(Owner))
        {
            secret = await s.Secrets.Set(name, "Kit key", value, ct).ConfigureAwait(false);
            await s.Secrets.Resolve(secret, ct).ConfigureAwait(false);
        }

        using (s.Callers.As(Stranger))
        {
            await Assert.ThrowsAsync<SecretDenied>(() => s.Secrets.Resolve(secret, ct)).ConfigureAwait(false);
        }

        using (s.Callers.As(Owner))
        {
            await s.Secrets.Remove(name, ct).ConfigureAwait(false);
        }

        var lines = s.CapturedLogs();
        var leaking = lines.Count(line => Leaks(line, value));
        Assert.True(leaking == 0, $"{name}: {leaking} of {lines.Count} captured log lines contain the value");
    }

    private static string NewName() => Unique("secret");

    private static string NewValue() => $"v-{Guid.NewGuid():N}";

    private static bool Leaks(string? text, string value) => text is not null && text.Contains(value, StringComparison.Ordinal);
}
