using System.Net.Http.Json;
using System.Text.Json;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Kernel.Sandbox;

internal sealed partial class SandboxCallbackProxy
{
    private HttpClient GetOrCreateRemoteCallbackClient()
    {
        var existing = Volatile.Read(ref _remoteCallbackClient);
        if (existing is not null)
        {
            return existing;
        }

        var created = remoteCallbackClientFactory is not null
            ? remoteCallbackClientFactory()
            : Egress.OwnedClient(
                SandboxCallbackUrlPolicy.Reach(options.Value.AllowLoopbackKernelCallback),
                services.GetService<EgressHost>() ?? EgressHost.Hosted);
        var prior = Interlocked.CompareExchange(ref _remoteCallbackClient, created, null);
        if (prior is not null)
        {
            created.Dispose();
            return prior;
        }

        return created;
    }

    private async Task<UnitHostFrameRequest> ForwardPipeCallbackToRemoteEdgeAsync(
        string remoteCanonicalOrigin,
        string kind,
        UnitHostFrameResponse frame,
        CancellationToken cancellationToken)
    {
        if (!TryBuildForwardTarget(kind, frame, out var path, out var content, out var errorReply))
        {
            return errorReply!;
        }

        if (!SandboxCallbackUrlPolicy.TryValidateAndNormalize(
            remoteCanonicalOrigin, options.Value.AllowLoopbackKernelCallback, out var verifiedOrigin, out var rejectionReason))
        {
            content.Dispose();
            var reason = rejectionReason ?? "Remote KernelCallbackUrl rejected by SSRF policy.";
            logger.LogWarning("Blocked sandbox callback '{CallbackKind}' for '{BrainId}/{AppKey}': {Reason}", kind, frame.BrainId, frame.AppKey, reason);
            return CreateBlockedReply(frame.Id, kind, StatusCodes.Status403Forbidden, reason);
        }

        return await SendToVerifiedRemoteAsync(verifiedOrigin!, path, content, kind, frame, cancellationToken).ConfigureAwait(false);
    }

    private static bool TryBuildForwardTarget(
        string kind, UnitHostFrameResponse frame, out string path, out HttpContent content, out UnitHostFrameRequest? errorReply)
    {
        errorReply = null;
        content = null!;
        if (string.Equals(kind, "invoke", StringComparison.OrdinalIgnoreCase)) { path = "/edge/sandbox/invoke"; content = frame.Invoke is not null ? JsonContent.Create(frame.Invoke, SandboxWireJsonContext.Default.SandboxInvokeRequest) : null!; }
        else if (string.Equals(kind, "signal", StringComparison.OrdinalIgnoreCase)) { path = "/edge/sandbox/signals"; content = frame.Signal is not null ? JsonContent.Create(frame.Signal, SandboxWireJsonContext.Default.SandboxSignalRequest) : null!; }
        else if (string.Equals(kind, "log", StringComparison.OrdinalIgnoreCase)) { path = "/edge/sandbox/logs"; content = frame.Log is not null ? JsonContent.Create(frame.Log, SandboxWireJsonContext.Default.SandboxLogRequest) : null!; }
        else { path = string.Empty; errorReply = new UnitHostFrameRequest(frame.Id, "callback-reply", Ok: false, StatusCode: StatusCodes.Status404NotFound, Error: $"Unsupported callback '{kind}'."); return false; }

        if (content is not null) { return true; }
        errorReply = new UnitHostFrameRequest(frame.Id, "callback-reply", Ok: false, StatusCode: StatusCodes.Status422UnprocessableEntity, Error: $"Callback '{kind}' payload is required.");
        return false;
    }

    private async Task<UnitHostFrameRequest> SendToVerifiedRemoteAsync(
        string verifiedOrigin,
        string path,
        HttpContent content,
        string kind,
        UnitHostFrameResponse frame,
        CancellationToken cancellationToken)
    {
        var client = GetOrCreateRemoteCallbackClient();
        using var message = BuildRemoteRequestMessage(verifiedOrigin + path, content, frame);
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(message, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HostNotAllowedException or HttpRequestException { InnerException: HostNotAllowedException })
        {
            var blocked = ex as HostNotAllowedException ?? (HostNotAllowedException)ex.InnerException!;
            logger.LogWarning(blocked, "Blocked sandbox callback '{CallbackKind}' for '{BrainId}/{AppKey}' at DNS/connect vetting.", kind, frame.BrainId, frame.AppKey);
            return CreateBlockedReply(frame.Id, kind, StatusCodes.Status403Forbidden, blocked.Message);
        }

        using (response)
        {
            return await ParseRemoteResponseAsync(response, kind, frame.Id, cancellationToken).ConfigureAwait(false);
        }
    }

    private static HttpRequestMessage BuildRemoteRequestMessage(string endpointUrl, HttpContent content, UnitHostFrameResponse frame)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, new Uri(endpointUrl, UriKind.Absolute)) { Content = content };
        if (!string.IsNullOrWhiteSpace(frame.AppToken))
        {
            message.Headers.TryAddWithoutValidation("X-App-Token", frame.AppToken);
        }

        if (!string.IsNullOrWhiteSpace(frame.BrainId))
        {
            message.Headers.TryAddWithoutValidation("X-Brain-Id", frame.BrainId);
        }

        if (!string.IsNullOrWhiteSpace(frame.AppKey))
        {
            message.Headers.TryAddWithoutValidation("X-App-Key", frame.AppKey);
        }

        return message;
    }

    private static async Task<UnitHostFrameRequest> ParseRemoteResponseAsync(
        HttpResponseMessage response,
        string kind,
        string frameId,
        CancellationToken cancellationToken)
    {
        var statusCode = (int)response.StatusCode;
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!string.Equals(kind, "invoke", StringComparison.OrdinalIgnoreCase))
        {
            var error = response.IsSuccessStatusCode ? null : (string.IsNullOrWhiteSpace(body) ? $"Remote edge returned HTTP {statusCode}." : body);
            return new UnitHostFrameRequest(frameId, "callback-reply", Ok: response.IsSuccessStatusCode, StatusCode: statusCode, Error: error);
        }

        var invokeResult = DeserializeInvokeResponse(body, response.IsSuccessStatusCode, statusCode);
        return new UnitHostFrameRequest(
            frameId, "callback-reply", Ok: response.IsSuccessStatusCode, StatusCode: statusCode,
            InvokeResult: invokeResult, Error: response.IsSuccessStatusCode ? null : invokeResult.Error);
    }

    private static SandboxInvokeResponse DeserializeInvokeResponse(string body, bool isSuccess, int statusCode)
    {
        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                return JsonSerializer.Deserialize(body, SandboxWireJsonContext.Default.SandboxInvokeResponse)
                    ?? new SandboxInvokeResponse(null, isSuccess ? null : $"Remote edge returned HTTP {statusCode}.");
            }
            catch (JsonException)
            {
                return new SandboxInvokeResponse(null, body);
            }
        }

        return new SandboxInvokeResponse(null, isSuccess ? null : $"Remote edge returned HTTP {statusCode}.");
    }
}
