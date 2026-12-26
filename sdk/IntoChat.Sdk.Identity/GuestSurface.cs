using IntoChat.Sdk.Identity.Access;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Sdk.Identity;

public static class GuestSurface
{
    public const string BrainPrefix = "try-";
    public const string AppId = "guest";

    public static IReadOnlyList<string> Tools { get; } = ["screen_list", "screen_read", "screen_act"];

    public static bool Is(Caller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return caller.Actor is Actor.App { Key: AppId } || IsGuestPrincipal(caller.For?.Principal);
    }

    public static bool IsGuestPrincipal(string? principal) => principal?.StartsWith(BrainPrefix, StringComparison.Ordinal) == true;

    public static string PrincipalOf(string issuer, string session)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(session);
        return BrainPrefix + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(issuer + "\n" + session)))[..32];
    }

    public static bool MayUseTool(string? tool) => tool is not null && Tools.Contains(tool, StringComparer.Ordinal);

    public static bool MayOpen(string? appId)
    {
        if (string.IsNullOrEmpty(appId) || appId.Length > 64) { return false; }
        for (var i = 0; i < appId.Length; i++)
        {
            var c = appId[i];
            var ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || (i > 0 && (c == '-' || c == '_'));
            if (!ok) { return false; }
        }
        return true;
    }

    public sealed class Door
    {
        public static readonly Door Instance = new();
    }
}
