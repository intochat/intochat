using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;
using Orleans.Configuration;
using Orleans.Serialization;

namespace Microsoft.Software.Orleans.Boot;

internal static class OrleansHostHostingExtensions
{
    public static ISiloBuilder AddIntoChatOrleansHost(this ISiloBuilder silo)
    {
        ArgumentNullException.ThrowIfNull(silo);
        _ = silo.Services.AddSerializer(static serializer => _ = serializer.AddAssembly(typeof(OrleansHostHostingExtensions).Assembly));
        return silo;
    }

    public static void ConfigureSingleSiloMembership(
        ClusterMembershipOptions membership,
        bool isDevelopment,
        bool isLocalhostSingleSilo = false)
    {
        ArgumentNullException.ThrowIfNull(membership);
        membership.IAmAliveTablePublishTimeout = TimeSpan.FromSeconds(10);
        membership.NumMissedTableIAmAliveLimit = 2;
        membership.TableRefreshTimeout = isLocalhostSingleSilo ? TimeSpan.FromSeconds(5) : TimeSpan.FromSeconds(15);
        membership.MaxJoinAttemptTime = isLocalhostSingleSilo ? TimeSpan.FromSeconds(5) : TimeSpan.FromMinutes(2);
        if (isLocalhostSingleSilo)
        {
            membership.ProbeTimeout = TimeSpan.FromMilliseconds(250);
            membership.NumVotesForDeathDeclaration = 1;
        }

        membership.DefunctSiloCleanupPeriod = isDevelopment ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(5);
        membership.DefunctSiloExpiration = isDevelopment ? TimeSpan.FromMinutes(5) : TimeSpan.FromHours(1);
    }
}
