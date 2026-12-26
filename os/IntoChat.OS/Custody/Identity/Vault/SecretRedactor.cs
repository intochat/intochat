using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Capabilities.Secrets;

public sealed class SecretRedactor(IServiceProvider services) : ISecretRedactor
{
    public const int MinimumLength = 8;
    public const string Mask = "****";

    public async ValueTask<string?> Redact(string? text, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(text)) { return text; }
        var values = await Values(cancellationToken);
        return Apply(text, values);
    }

    public async ValueTask<int> TailLength(CancellationToken cancellationToken)
    {
        var values = await Values(cancellationToken);
        return values.Count == 0 ? 0 : values[0].Length - 1;
    }

    private async ValueTask<List<string>> Values(CancellationToken cancellationToken)
    {
        using var _ = EnterOwnerScopeIfAppCaller();
        var all = new List<string>();
        foreach (var source in services.GetServices<ISecretValueSource>())
        {
            foreach (var value in await source.CurrentValues(cancellationToken))
            {
                if (value is { Length: >= MinimumLength }) { all.Add(value); }
            }
        }
        all.Sort((left, right) => right.Length.CompareTo(left.Length));
        return all;
    }

    private IDisposable? EnterOwnerScopeIfAppCaller()
    {
        if (services.GetService<ICallerAmbient>()?.Current is not { Actor: Actor.App app } caller) { return null; }
        var edge = services.GetService<CallerAuthority>();
        return edge?.Enter(edge.RelayedPerson(app.For.Principal, app.For.Account, caller.Brain));
    }

    internal static string Apply(string text, IReadOnlyList<string> longestFirst)
    {
        foreach (var value in longestFirst) { text = text.Replace(value, Mask, StringComparison.Ordinal); }
        return text;
    }
}
