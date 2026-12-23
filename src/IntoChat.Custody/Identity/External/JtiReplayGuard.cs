using IntoChat.Capabilities.Identity;
using Microsoft.Extensions.Caching.Memory;

namespace IntoChat.Modules.Identity.External;

internal sealed class JtiReplayGuard(IMemoryCache cache, TimeProvider clock)
{
    public bool TryConsume(string scope, string jti, DateTimeOffset expiresAt)
    {
        var ttl = expiresAt - clock.GetUtcNow();
        if (string.IsNullOrWhiteSpace(jti) || jti.Length > 128
            || ttl <= TimeSpan.Zero || ttl > TimeSpan.FromSeconds(ExternalSignInTicket.LifetimeSeconds))
        {
            return false;
        }

        var key = $"jti:{scope}:{jti}";
        if (cache.TryGetValue(key, out _)) { return false; }
        cache.Set(key, (byte)1, ttl);
        return true;
    }
}
