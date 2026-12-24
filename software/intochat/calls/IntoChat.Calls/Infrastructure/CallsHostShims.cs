using IntoChat.Access;
using IntoChat.Modules.AI.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Chat
{
    internal static class ChatDefaults
    {
        public const string DefaultAgentId = "ino";
        public const string DefaultThreadKey = "main";
        public static readonly BrainId DefaultOwnerBrain = new("owner");

        public static bool TryNormalizeConversationId(string? raw, out string normalized)
        {
            normalized = string.IsNullOrWhiteSpace(raw) ? DefaultThreadKey : raw.Trim();
            return normalized.Length > 0;
        }
    }
}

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

    internal static class InoSoftware
    {
        public const string ModuleName = "ino";
    }

    internal interface IUserSettings
    {
        const string DefaultKey = "settings";
        Task<UserSettingsSnapshot> Read();
    }

    internal sealed record UserSettingsVariable(string Key, string? Value);

    internal sealed record UserSettingsSnapshot(
        string? Locale = null,
        string? Language = null,
        UserSettingsVariable[]? Variables = null)
    {
        public ModelId? RoleOf(ModelRole role)
        {
            _ = role;
            return null;
        }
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
