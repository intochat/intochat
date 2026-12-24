using IntoChat.Access;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.AI.Calls
{
    internal static class IntoChatOSNames
    {
        public const string DefaultOwnerBrainId = "owner";
        public const string TopologyKey = "IntoChatOS:Topology";
        public const string TopologyCloud = "cloud";

        public static bool IsSovereignTopology(string? topology)
            => !string.Equals(topology, TopologyCloud, StringComparison.OrdinalIgnoreCase);
    }
}

namespace IntoChat.Modules.AI.Calls.Infrastructure
{
    internal static class CallsCallerHttpExtensions
    {
        public static Caller? GetStampedCaller(this HttpContext http)
        {
            ArgumentNullException.ThrowIfNull(http);
            return http.RequestServices.GetService<ICallerAmbient>()?.Current;
        }
    }

    internal static class GuestSurface
    {
        private const string BrainPrefix = "try-";
        private const string AppId = "guest";

        public static bool Is(Caller caller)
        {
            ArgumentNullException.ThrowIfNull(caller);
            return caller.Actor is Actor.App { Key: AppId }
                || caller.For?.Principal?.StartsWith(BrainPrefix, StringComparison.Ordinal) == true;
        }
    }
}
