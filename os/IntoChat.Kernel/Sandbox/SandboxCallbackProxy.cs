using IntoChat.Sdk.Sandbox.Wire;
using Microsoft.Extensions.Options;

namespace IntoChat.Kernel.Sandbox;

internal interface ISandboxCallbackHost
{
    Task ForwardSignalAsync(string brainId, string signalName, string payloadJson, CancellationToken cancellationToken);
    string CreateDeploymentKey(string brainId, string appKey);
    HttpClient? CreateRemoteCallbackClient() => null;
}

internal sealed partial class SandboxCallbackProxy(
    IOptions<SandboxOptions> options,
    AppTokenService tokens,
    IServiceProvider services,
    ISandboxCallbackHost host,
    ILogger logger) : IDisposable
{
    private readonly Lock _remoteCallbackLock = new();
    private readonly Dictionary<string, List<RemoteCallbackRegistration>> _remoteCallbacks = new(StringComparer.Ordinal);
    private HttpClient? _remoteCallbackClient;

    private sealed record RemoteCallbackRegistration(Guid Id, string? CanonicalOrigin, string? RejectionReason);

    internal Guid? RegisterForRemoteJob(
        string deploymentKey,
        string jobId,
        string brainId,
        string appKey,
        string? kernelCallbackUrl)
    {
        if (string.IsNullOrWhiteSpace(kernelCallbackUrl)
            || kernelCallbackUrl.TrimStart().StartsWith("pipe://", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (SandboxCallbackUrlPolicy.TryValidateAndNormalize(
            kernelCallbackUrl,
            options.Value.AllowLoopbackKernelCallback,
            out var canonicalOrigin,
            out var rejectionReason))
        {
            return RegisterRemoteCallback(deploymentKey, canonicalOrigin, rejectionReason: null);
        }

        logger.LogWarning(
            "Rejected remote KernelCallbackUrl for connected sandbox job '{JobId}' ({BrainId}/{AppKey}): {Reason}",
            jobId, brainId, appKey, rejectionReason);
        return RegisterRemoteCallback(deploymentKey, canonicalOrigin: null, rejectionReason ?? "Rejected KernelCallbackUrl.");
    }

    internal Guid RegisterRemoteCallback(string deploymentKey, string? canonicalOrigin, string? rejectionReason)
    {
        var id = Guid.NewGuid();
        var registration = new RemoteCallbackRegistration(id, canonicalOrigin, rejectionReason);
        lock (_remoteCallbackLock)
        {
            if (!_remoteCallbacks.TryGetValue(deploymentKey, out var list))
            {
                list = [];
                _remoteCallbacks[deploymentKey] = list;
            }

            list.Add(registration);
        }

        return id;
    }

    internal void UnregisterRemoteCallback(string deploymentKey, Guid registrationId)
    {
        lock (_remoteCallbackLock)
        {
            if (!_remoteCallbacks.TryGetValue(deploymentKey, out var list))
            {
                return;
            }

            for (var i = list.Count - 1; i >= 0; i--)
            {
                if (list[i].Id == registrationId)
                {
                    list.RemoveAt(i);
                    break;
                }
            }

            if (list.Count == 0)
            {
                _remoteCallbacks.Remove(deploymentKey);
            }
        }
    }

    internal bool TryGetActiveRemoteCallback(string deploymentKey, out (string? CanonicalOrigin, string? RejectionReason) active)
    {
        lock (_remoteCallbackLock)
        {
            if (_remoteCallbacks.TryGetValue(deploymentKey, out var list) && list.Count > 0)
            {
                var latest = list[^1];
                active = (latest.CanonicalOrigin, latest.RejectionReason);
                return true;
            }
        }

        active = default;
        return false;
    }

    internal async Task<UnitHostFrameRequest> HandlePipeCallbackAsync(UnitHostFrameResponse frame, CancellationToken cancellationToken)
    {
        var kind = frame.CallbackKind ?? string.Empty;
        if (TryGetRegisteredRemote(frame, out var registration))
        {
            return await HandleRegisteredRemoteCallbackAsync(registration, kind, frame, cancellationToken).ConfigureAwait(false);
        }

        return kind.ToUpperInvariant() switch
        {
            "LOG" => HandleLocalLogCallback(frame),
            "SIGNAL" => await HandleLocalSignalCallbackAsync(frame, cancellationToken).ConfigureAwait(false),
            "INVOKE" => await HandleLocalInvokeCallbackAsync(frame, cancellationToken).ConfigureAwait(false),
            _ => new UnitHostFrameRequest(frame.Id, "callback-reply", Ok: false, StatusCode: StatusCodes.Status404NotFound, Error: $"Unsupported callback '{kind}'."),
        };
    }

    public void Dispose()
    {
        var callbackClient = Interlocked.Exchange(ref _remoteCallbackClient, null);
        callbackClient?.Dispose();
    }

    private bool TryGetRegisteredRemote(UnitHostFrameResponse frame, out (string? CanonicalOrigin, string? RejectionReason) registration)
    {
        if (!string.IsNullOrWhiteSpace(frame.BrainId) && !string.IsNullOrWhiteSpace(frame.AppKey))
        {
            return TryGetActiveRemoteCallback(host.CreateDeploymentKey(frame.BrainId, frame.AppKey), out registration);
        }

        registration = default;
        return false;
    }

    private Task<UnitHostFrameRequest> HandleRegisteredRemoteCallbackAsync(
        (string? CanonicalOrigin, string? RejectionReason) registration,
        string kind,
        UnitHostFrameResponse frame,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(registration.CanonicalOrigin))
        {
            var reason = registration.RejectionReason ?? "Remote KernelCallbackUrl was rejected by SSRF policy.";
            logger.LogWarning("Blocked sandbox callback '{CallbackKind}' for '{BrainId}/{AppKey}': {Reason}", kind, frame.BrainId, frame.AppKey, reason);
            return Task.FromResult(CreateBlockedReply(frame.Id, kind, StatusCodes.Status403Forbidden, reason));
        }

        return ForwardPipeCallbackToRemoteEdgeAsync(registration.CanonicalOrigin, kind, frame, cancellationToken);
    }

    private UnitHostFrameRequest HandleLocalLogCallback(UnitHostFrameResponse frame)
    {
        if (SandboxEdgeEndpoints.TryAuthenticateToken(frame.AppToken, frame.BrainId, frame.AppKey, tokens, out var logIdentity)
            && frame.Log is { } logEntry)
        {
            logger.LogInformation("[{BrainId}/{AppKey}] ({TimestampUtc}) {Message}", logIdentity.BrainId, logIdentity.AppKey, logEntry.TimestampUtc, logEntry.Message);
            return new UnitHostFrameRequest(frame.Id, "callback-reply", Ok: true, StatusCode: StatusCodes.Status200OK);
        }

        return new UnitHostFrameRequest(frame.Id, "callback-reply", Ok: false, StatusCode: StatusCodes.Status401Unauthorized, Error: "Unauthorized.");
    }

    private async Task<UnitHostFrameRequest> HandleLocalSignalCallbackAsync(UnitHostFrameResponse frame, CancellationToken cancellationToken)
    {
        if (!SandboxEdgeEndpoints.TryAuthenticateToken(frame.AppToken, frame.BrainId, frame.AppKey, tokens, out var signalIdentity)
            || frame.Signal is null)
        {
            return new UnitHostFrameRequest(frame.Id, "callback-reply", Ok: false, StatusCode: StatusCodes.Status401Unauthorized, Error: "Unauthorized.");
        }

        await host.ForwardSignalAsync(signalIdentity.BrainId, frame.Signal.SignalName, frame.Signal.PayloadJson, cancellationToken).ConfigureAwait(false);
        return new UnitHostFrameRequest(frame.Id, "callback-reply", Ok: true, StatusCode: StatusCodes.Status200OK);
    }

    private async Task<UnitHostFrameRequest> HandleLocalInvokeCallbackAsync(UnitHostFrameResponse frame, CancellationToken cancellationToken)
    {
        if (!SandboxEdgeEndpoints.TryAuthenticateToken(frame.AppToken, frame.BrainId, frame.AppKey, tokens, out var identity))
        {
            return CreateBlockedReply(frame.Id, "invoke", StatusCodes.Status401Unauthorized, "Unauthorized.");
        }

        if (frame.Invoke is null)
        {
            return CreateBlockedReply(frame.Id, "invoke", StatusCodes.Status422UnprocessableEntity, "Invoke payload is required.");
        }

        var outcome = await SandboxEdgeEndpoints.InvokeEdgeAsync(identity, frame.Invoke, services, cancellationToken).ConfigureAwait(false);
        return new UnitHostFrameRequest(
            frame.Id, "callback-reply", Ok: outcome.StatusCode == StatusCodes.Status200OK,
            StatusCode: outcome.StatusCode, InvokeResult: outcome.Response, Error: outcome.Response.Error);
    }

    private static UnitHostFrameRequest CreateBlockedReply(string frameId, string kind, int statusCode, string reason)
        => new(
            frameId,
            "callback-reply",
            Ok: false,
            StatusCode: statusCode,
            InvokeResult: string.Equals(kind, "invoke", StringComparison.OrdinalIgnoreCase) ? new SandboxInvokeResponse(null, reason) : null,
            Error: reason);
}
