using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Access;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;

namespace IntoChat.Sdk.Identity;

public static partial class AuthorityShadow
{
    public const string MeterName = "IntoChat.Access.Authority";

    public const string DisagreementsName = "digitalbrain.authority.shadow.disagreements";

    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> Disagreements = Meter.CreateCounter<long>(DisagreementsName, description: "Owner checks whose stamped-authority predicate disagreed with the decision made.");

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
