using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Invocation;
using IntoChat.Sdk.Cloud.Devices;
using IntoChat.Sdk.Cloud.Link;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.Runtime.Relay;

public sealed class BrainRelayClientProvider(
    IHttpClientFactory httpFactory,
    IOptionsMonitor<BrainRelayOptions> options,
    TimeProvider? timeProvider = null,
    IServiceAssertionSigner? assertionSigner = null,
    ICallerAmbient? callers = null,
    IDeviceLinkCredentialsProvider? deviceCredentials = null,
    ILogger<BrainRelayClientProvider>? logger = null) : IBrainRelayClientProvider
{
    internal const string RelayPurpose = "circle-brain-relay";

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<BrainRelayClientProvider>.Instance;

    public bool IsConfigured => RelayBaseUri is not null;

    public Uri? RelayBaseUri =>
        options.CurrentValue.RelayBaseUri
        ?? (assertionSigner is { IsConfigured: true, ServiceUri: { } uri } ? uri : null)
        ?? (CanUseDeviceCredentials ? deviceCredentials!.TryGetServerUri() : null);

    internal bool CanWatchDynamicEnrollment => CanUseDeviceCredentials && assertionSigner is not { IsConfigured: true };

    private bool CanUseDeviceCredentials => options.CurrentValue.AutoBindDeviceCredentials && deviceCredentials is not null;

    IBrainRelayClient? IBrainRelayClientProvider.TryGetClient() => TryGetClient();

    public HttpBrainRelayClient? TryGetClient()
    {
        if (RelayBaseUri is not { } baseUri) { return null; }

        var http = httpFactory.CreateClient(BrainRelayTransportHosting.HttpClientName);
        var clientOptions = new BrainRelayClientOptions
        {
            RecipientsHeaderName = BrainRelayTransportHosting.CircleBlobRecipientsHeader,
            ContentSha256HeaderName = BrainRelayTransportHosting.CircleBlobContentSha256Header,
            CreateAuthRefreshFrameAsync = CreateAuthRefreshFrameAsync,
            RefreshAuthOnHandshakeFailureAsync = RefreshAuthOnHandshakeFailureAsync,
            OnStreamDiagnostic = message => _logger.LogDebug("Brain relay stream: {Diagnostic}", message),
        };
        return new HttpBrainRelayClient(http, baseUri, AuthorizeAsync, _timeProvider, clientOptions);
    }

    private async ValueTask AuthorizeAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var brainId = callers?.Current?.Brain.Value ?? options.CurrentValue.LocalBrainId;
        if (await CloudRelayRequestSigner.TrySignWithServiceAssertionAsync(request, assertionSigner, brainId, RelayPurpose, ct).ConfigureAwait(false))
        {
            return;
        }

        if (CanAutoBindOrigin(request.RequestUri))
        {
            _ = await deviceCredentials!.TryAuthorizeRequestAsync(request, ct).ConfigureAwait(false);
        }
    }

    private async ValueTask RefreshAuthOnHandshakeFailureAsync(Uri httpStreamUri, CancellationToken ct)
    {
        if (CanAutoBindOrigin(httpStreamUri))
        {
            _ = await deviceCredentials!.TryCreateStreamCredentialsAsync(httpStreamUri, forceRefresh: true, ct).ConfigureAwait(false);
        }
    }

    private async ValueTask<BrainStreamFrame?> CreateAuthRefreshFrameAsync(Uri httpStreamUri, CancellationToken ct)
    {
        var brainId = callers?.Current?.Brain.Value ?? options.CurrentValue.LocalBrainId;
        if (assertionSigner is { IsConfigured: true } && !string.IsNullOrWhiteSpace(brainId))
        {
            var token = assertionSigner.Sign(brainId, RelayPurpose, HttpMethod.Get.Method, httpStreamUri.PathAndQuery, []);
            return new BrainStreamFrame(BrainStreamFrameTypes.AuthRefresh, ServiceAssertion: token);
        }

        if (CanAutoBindOrigin(httpStreamUri)
            && await deviceCredentials!.TryCreateStreamCredentialsAsync(httpStreamUri, forceRefresh: true, ct).ConfigureAwait(false) is { } creds)
        {
            return new BrainStreamFrame(BrainStreamFrameTypes.AuthRefresh, AccessToken: creds.AccessToken, MachineProof: creds.MachineProof);
        }

        return null;
    }

    private bool CanAutoBindOrigin(Uri? targetUri)
        => CanUseDeviceCredentials && HasMatchingOrigin(targetUri, deviceCredentials!.TryGetServerUri());

    private static bool HasMatchingOrigin(Uri? targetUri, Uri? serverUri)
        => targetUri is { IsAbsoluteUri: true, Port: > 0 }
            && serverUri is { IsAbsoluteUri: true }
            && targetUri.Port == serverUri.Port
            && string.Equals(targetUri.Scheme, serverUri.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(targetUri.IdnHost, serverUri.IdnHost, StringComparison.OrdinalIgnoreCase);
}
