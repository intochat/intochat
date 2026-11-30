using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;

namespace DigitalBrain.Access;

/// <summary>
/// Shadow mode for the stamped-authority predicates (<see cref="Caller.IsOwnerPresent"/>, <see cref="Caller.IsOwnerAct"/>): an
/// existing owner check reports its own decision and what the predicate says, and every disagreement is logged at debug and
/// counted. The existing decision is always the one returned; nothing here changes behaviour.
/// </summary>
public static partial class AuthorityShadow
{
    /// <summary>The meter the disagreement counter is published on.</summary>
    public const string MeterName = "DigitalBrain.Access.Authority";

    /// <summary>The counter of disagreements, tagged <c>site</c> and <c>decided</c>.</summary>
    public const string DisagreementsName = "digitalbrain.authority.shadow.disagreements";

    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> Disagreements = Meter.CreateCounter<long>(DisagreementsName, description: "Owner checks whose stamped-authority predicate disagreed with the decision made.");

    /// <summary>Compares <paramref name="decided"/> with <paramref name="shadow"/> at <paramref name="site"/> and returns <paramref name="decided"/>.</summary>
    public static bool Compare(string site, bool decided, bool shadow, Caller? caller, ILogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(site);
        if (decided == shadow) { return decided; }
        Disagreements.Add(1, new KeyValuePair<string, object?>("site", site), new KeyValuePair<string, object?>("decided", decided));
        if (logger is not null)
        {
            Disagreed(logger, site, decided, shadow, caller?.Actor.GetType().Name, caller?.Standing, caller?.Agency, caller?.Via?.Type, caller?.Inside);
        }

        return decided;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Authority shadow disagreed at {Site}: decided {Decided}, predicate {Shadow} for actor {Actor} standing {Standing} agency {Agency} via {Via} inside {Inside}")]
    private static partial void Disagreed(ILogger logger, string site, bool decided, bool shadow, string? actor, Standing? standing, Agency? agency, string? via, bool? inside);
}
