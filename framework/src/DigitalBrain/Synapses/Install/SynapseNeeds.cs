using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace DigitalBrain.Units;

public sealed record SynapseNeeds(
    string Alias,
    IReadOnlyList<string> Schedules,
    IReadOnlyList<string> Reactions,
    bool HasView)
{
    public static SynapseNeeds From(DigitalBrain.Components.ComponentManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var rawId = manifest.Id.Value ?? string.Empty;
        var alias = rawId.StartsWith("unit.", StringComparison.Ordinal) ? rawId["unit.".Length..] : rawId;
        var reactions = manifest.Reacts
            .Select(static type => type.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias is { Length: > 0 } signalAlias
                ? signalAlias
                : type.Name)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return new SynapseNeeds(alias, [], reactions, manifest.Face is not null);
    }

    public string Sentence()
    {
        var parts = new List<string>();
        parts.AddRange(Schedules.Select(static s => $"run {s}"));
        var typed = Reactions.Count(r => !r.StartsWith(AliasPrefix, StringComparison.Ordinal));
        if (typed > 0)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"react to {typed} signal{(typed == 1 ? "" : "s")}"));
        }

        parts.AddRange(Reactions.Where(r => r.StartsWith(AliasPrefix, StringComparison.Ordinal)).Select(r => $"react to {r[AliasPrefix.Length..]}"));

        if (HasView)
        {
            parts.Add("show a view");
        }

        return $"{Alias} wants to: {string.Join("; ", parts)}.";
    }

    public string Hash()
    {
        var lines = new List<string> { $"alias:{Alias}" };
        lines.AddRange(Sorted(Schedules.Select(static s => $"schedule:{s}")));
        lines.AddRange(Sorted(Reactions.Select(r => $"reaction:{r}")));
        lines.Add(HasView ? "view:true" : "view:false");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))));
    }

    public const string AliasPrefix = "alias:";

    private static IEnumerable<string> Sorted(IEnumerable<string> items) => items.OrderBy(i => i, StringComparer.Ordinal);
}
