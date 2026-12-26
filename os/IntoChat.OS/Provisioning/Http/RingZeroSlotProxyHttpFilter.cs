using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Host.Orleans;
using IntoChat.Host.Vault;
using IntoChat.Sdk.Secrets;
using IntoChat.Provisioning.Mcp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;

namespace IntoChat.Provisioning.Http;

internal sealed class RingZeroSlotProxyHttpFilter(IServiceProvider services) : IHttpMessageHandlerBuilderFilter
{
    public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next)
    {
        ArgumentNullException.ThrowIfNull(next);
        return builder =>
        {
            next(builder);
            builder.AdditionalHandlers.Add(new RingZeroSlotProxyHandler(services));
        };
    }

    private sealed class RingZeroSlotProxyHandler(IServiceProvider services) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (RequiresSecretResolution(request))
            {
                var bridge = new SlotProxyAuthBridge(
                    (key, ct) => ResolveRingZeroSecretAsync(services, key, ct),
                    allowedEgressSniHosts: null,
                    allowAnyHttpsWhenNoHostList: true,
                    allowLoopbackHttp: true);
                await bridge.ApplyAsync(request, cancellationToken).ConfigureAwait(false);
            }

            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }

        private static bool RequiresSecretResolution(HttpRequestMessage request)
        {
            if (request.Headers.Contains(SlotProxyAuthBridge.SecretSlotHeader))
            {
                return true;
            }

            foreach (var header in request.Headers)
            {
                foreach (var value in header.Value)
                {
                    if (value.Contains(SlotProxyAuthBridge.SecretSchemePrefix, StringComparison.OrdinalIgnoreCase)
                        || value.Contains(SlotProxyAuthBridge.VaultPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static ValueTask<string?> ResolveRingZeroSecretAsync(
            IServiceProvider services,
            string secretKey,
            CancellationToken ct)
        {
            var slash = secretKey.IndexOf('/', StringComparison.Ordinal);
            var brainId = slash > 0 ? secretKey[..slash] : "local";
            var name = slash > 0 ? secretKey[(slash + 1)..] : secretKey;
            return RingZeroSecretLookup.TryResolveAsync(services, brainId, name, ct);
        }
    }
}
