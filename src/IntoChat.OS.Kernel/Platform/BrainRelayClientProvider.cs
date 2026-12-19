using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Modules.Devices.Link;
using IntoChat.OS.Modules.Identity;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Kernel.Platform;

public sealed class KernelBrainRelayClientProvider : IBrainRelayClientProvider
{
    internal const string RelayPurpose = "circle-brain-relay";

    private readonly IHttpClientFactory _httpFactory;
    private readonly IOptions<BrainRelayOptions> _options;
    private readonly IServiceAssertionSigner? _assertionSigner;
    private readonly IDeviceLinkCredentialsProvider? _deviceCredentials;
    private readonly TimeProvider _timeProvider;
    private readonly ICallerAmbient? _callers;
    private readonly ILogger _logger;

    public KernelBrainRelayClientProvider(
        IHttpClientFactory httpFactory,
        IOptions<BrainRelayOptions> options,
        TimeProvider? timeProvider = null,
        IServiceAssertionSigner? assertionSigner = null,
        ICallerAmbient? callers = null,
        IDeviceLinkCredentialsProvider? deviceCredentials = null,
        ILogger<KernelBrainRelayClientProvider>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(httpFactory);
        ArgumentNullException.ThrowIfNull(options);
        _httpFactory = httpFactory;
        _options = options;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _assertionSigner = assertionSigner;
        _callers = callers;
        _deviceCredentials = deviceCredentials;
        _logger = (ILogger?)logger ?? NullLogger<KernelBrainRelayClientProvider>.Instance;
    }

    public bool IsConfigured => ResolveBaseUri() is not null;

    public Uri? RelayBaseUri => ResolveBaseUri();

    internal bool CanWatchDynamicEnrollment =>
        _options.Value.AutoBindDeviceCredentials
        && _deviceCredentials is not null
        && _assertionSigner is not { IsConfigured: true };

    IBrainRelayClient? IBrainRelayClientProvider.TryGetClient() => TryGetClient();

    public HttpBrainRelayClient? TryGetClient()
    {
        var baseUri = ResolveBaseUri();
        if (baseUri is null) { return null; }
        var http = _httpFactory.CreateClient(BrainRelayTransportHosting.HttpClientName);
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

    private Uri? ResolveBaseUri()
    {
        var opts = _options.Value;
        if (opts.RelayBaseUri is not null) { return opts.RelayBaseUri; }
        if (_assertionSigner is { IsConfigured: true, ServiceUri: { } uri }) { return uri; }
        return opts.AutoBindDeviceCredentials && _deviceCredentials is not null ? _deviceCredentials.TryGetServerUri() : null;
    }

    private async ValueTask AuthorizeAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var opts = _options.Value;
        var brainId = _callers?.Current?.Brain.Value ?? opts.LocalBrainId;
        if (await CloudRelayRequestSigner.TrySignWithServiceAssertionAsync(request, _assertionSigner, brainId, RelayPurpose, ct).ConfigureAwait(false)) { return; }
        if (await CloudRelayRequestSigner.TrySignWithBearerAsync(request, opts.BearerToken, opts.MachineProofFactory, ct).ConfigureAwait(false)) { return; }
        if (CanAutoBindOrigin(request.RequestUri))
        {
            _ = await _deviceCredentials!.TryAuthorizeRequestAsync(request, ct).ConfigureAwait(false);
        }
    }

    internal async ValueTask RefreshAuthOnHandshakeFailureAsync(Uri httpStreamUri, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.Value.BearerToken) && CanAutoBindOrigin(httpStreamUri))
        {
            _ = await _deviceCredentials!.TryCreateStreamCredentialsAsync(httpStreamUri, forceRefresh: true, ct).ConfigureAwait(false);
        }
    }

    internal async ValueTask<BrainStreamFrame?> CreateAuthRefreshFrameAsync(Uri httpStreamUri, CancellationToken ct)
    {
        var opts = _options.Value;
        var brainId = _callers?.Current?.Brain.Value ?? opts.LocalBrainId;
        if (_assertionSigner is { IsConfigured: true } && !string.IsNullOrWhiteSpace(brainId))
        {
            var token = _assertionSigner.Sign(brainId, RelayPurpose, HttpMethod.Get.Method, httpStreamUri.PathAndQuery, []);
            return new BrainStreamFrame(BrainStreamFrameTypes.AuthRefresh, ServiceAssertion: token);
        }

        if (string.IsNullOrWhiteSpace(opts.BearerToken) && CanAutoBindOrigin(httpStreamUri))
        {
            var creds = await _deviceCredentials!.TryCreateStreamCredentialsAsync(httpStreamUri, forceRefresh: true, ct).ConfigureAwait(false);
            if (creds is not null)
            {
                return new BrainStreamFrame(BrainStreamFrameTypes.AuthRefresh, AccessToken: creds.AccessToken, MachineProof: creds.MachineProof);
            }
        }

        return null;
    }

    private bool CanAutoBindOrigin(Uri? targetUri)
        => _options.Value.AutoBindDeviceCredentials
            && _deviceCredentials is not null
            && HasMatchingOrigin(targetUri, _deviceCredentials.TryGetServerUri());

    private static bool HasMatchingOrigin(Uri? targetUri, Uri? serverUri)
        => targetUri is { IsAbsoluteUri: true, Port: > 0 }
            && serverUri is { IsAbsoluteUri: true }
            && string.Equals(targetUri.Scheme, serverUri.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(targetUri.IdnHost, serverUri.IdnHost, StringComparison.OrdinalIgnoreCase)
            && targetUri.Port == serverUri.Port;
}
