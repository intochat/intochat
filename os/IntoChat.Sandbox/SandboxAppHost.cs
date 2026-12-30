using System.Collections.Concurrent;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Wire;

namespace IntoChat.Sandbox;

/// <summary>
/// Manages deployed collectible behavior assemblies keyed by (BrainId, AppKey).
/// </summary>
public sealed class SandboxAppHost(IHttpClientFactory httpClientFactory)
{
    private readonly ConcurrentDictionary<string, BehaviorBrain> _apps = new(StringComparer.Ordinal);

    private static string Key(string brainId, string appKey) => $"{brainId}::{appKey}";

    public async Task<DeployAppResponse> DeployAsync(DeployAppRequest request, CancellationToken ct)
    {
        var peBytes = Convert.FromBase64String(request.AssemblyBase64);
        var peErrors = PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(peBytes);
        if (peErrors.Length > 0)
        {
            throw new InvalidOperationException($"PE verification rejected assembly '{request.AppKey}': {string.Join("; ", peErrors)}");
        }

        var key = Key(request.BrainId, request.AppKey);

        if (_apps.TryRemove(key, out var existing))
        {
            await existing.DisposeAsync().ConfigureAwait(false);
        }

        var alc = new BehaviorAlc($"behavior-{request.BrainId}-{request.AppKey}-{request.Version}");
        using var ms = new MemoryStream(peBytes, writable: false);
        var assembly = alc.LoadFromStream(ms);

        var brain = new BehaviorBrain(request.BrainId, request.AppKey, request.Version, request.Digest, alc, assembly, request.StateJson, httpClientFactory);
        _apps[key] = brain;

        return new DeployAppResponse(
            BrainId: request.BrainId,
            AppKey: request.AppKey,
            Version: request.Version,
            Digest: request.Digest,
            Title: request.AppKey,
            Summary: $"Deployed {request.AppKey}@{request.Version}",
            Commands: [],
            Signals: [],
            Schedules: [],
            InitialViewJson: brain.TryRenderInitialViewJson(),
            StateJson: request.StateJson);
    }

    public async Task<DispatchAppResponse> DispatchAsync(DispatchAppRequest request, CancellationToken ct)
    {
        var key = Key(request.BrainId, request.AppKey);
        if (!_apps.TryGetValue(key, out var brain))
        {
            return new DispatchAppResponse(false, null, request.StateJson, null, $"App '{request.AppKey}' is not deployed for brain '{request.BrainId}'.");
        }

        return await brain.DispatchAsync(request, ct).ConfigureAwait(false);
    }

    public async Task<UnloadAppResponse> UnloadAsync(UnloadAppRequest request)
    {
        var key = Key(request.BrainId, request.AppKey);
        if (_apps.TryRemove(key, out var brain))
        {
            await brain.DisposeAsync().ConfigureAwait(false);
            return new UnloadAppResponse(true, request.BrainId, request.AppKey);
        }

        return new UnloadAppResponse(false, request.BrainId, request.AppKey);
    }
}
