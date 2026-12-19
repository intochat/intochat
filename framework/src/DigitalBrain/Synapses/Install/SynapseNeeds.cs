using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Time;

namespace DigitalBrain.Units;

public sealed record SynapseNeeds(
    string Alias,
    IReadOnlyList<Schedule> Schedules,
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
        parts.AddRange(Schedules.Select(Describe));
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
        lines.AddRange(Sorted(Schedules.Select(s => $"schedule:{s.Text}")));
        lines.AddRange(Sorted(Reactions.Select(r => $"reaction:{r}")));
        lines.Add(HasView ? "view:true" : "view:false");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))));
    }

    public const string AliasPrefix = "alias:";

    private static string Describe(Schedule s) => s.Kind switch
    {
        ScheduleKind.Daily => $"run daily at {Clock(s)} UTC",
        ScheduleKind.Weekly => $"run weekly on {DayNames[(int)s.Day!.Value]} at {Clock(s)} UTC",
        _ => $"run {s.Text}",
    };

    private static readonly string[] DayNames = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

    private static string Clock(Schedule s) => s.At!.Value.ToString("HH:mm", CultureInfo.InvariantCulture);

    private static IEnumerable<string> Sorted(IEnumerable<string> items) => items.OrderBy(i => i, StringComparer.Ordinal);
}
