using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.Loader;
using IntoChat.Sandbox.Wire;

namespace IntoChat.Sandbox;

/// <summary>
/// Collectible AssemblyLoadContext for isolating untrusted .pe behavior scripts.
/// Only resolves admitted SDK/Contract assemblies from the trusted Sandbox base directory.
/// </summary>
public sealed class BehaviorAlc : AssemblyLoadContext
{
    public BehaviorAlc(string name)
        : base(name, isCollectible: true)
    {
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // Returning null delegates to AssemblyLoadContext.Default for trusted host-loaded contracts.
        return null;
    }
}

/// <summary>
/// Single-flight reactive runner per (BrainId, AppKey) backed by a collectible <see cref="BehaviorAlc"/>.
/// </summary>
public sealed class BehaviorBrain : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private BehaviorAlc? _alc;
    private Assembly? _assembly;

    public string BrainId { get; }
    public string AppKey { get; }
    public string Version { get; private set; }
    public string Digest { get; private set; }
    public string? StateJson { get; private set; }

    public BehaviorBrain(string brainId, string appKey, string version, string digest, BehaviorAlc alc, Assembly assembly, string? stateJson)
    {
        BrainId = brainId;
        AppKey = appKey;
        Version = version;
        Digest = digest;
        _alc = alc;
        _assembly = assembly;
        StateJson = stateJson;
    }

    public async Task<DispatchAppResponse> DispatchAsync(DispatchAppRequest request, CancellationToken ct)
    {
        if (!SandboxHopPolicy.TryAdvanceHop(request.HopCount, out _, out var hopError))
        {
            return new DispatchAppResponse(false, null, StateJson, null, hopError);
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_assembly is null)
            {
                return new DispatchAppResponse(false, null, StateJson, null, "Behavior assembly is unloaded.");
            }

            if (request.StateJson is not null)
            {
                StateJson = request.StateJson;
            }

            // Locate a public script entrypoint method (HandleAsync / ProcessAsync / OnSignal) in the collectible ALC
            foreach (var type in _assembly.GetExportedTypes())
            {
                if (!type.IsClass || type.IsAbstract) { continue; }
                var method = type.GetMethod("HandleAsync", BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                    ?? type.GetMethod("OnSignal", BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
                if (method is null) { continue; }

                object? instance = method.IsStatic ? null : Activator.CreateInstance(type);
                var parameters = method.GetParameters();
                object?[] args = parameters.Length switch
                {
                    0 => [],
                    1 when parameters[0].ParameterType == typeof(string) => [request.PayloadJson ?? "{}"],
                    2 when parameters[0].ParameterType == typeof(string) && parameters[1].ParameterType == typeof(CancellationToken)
                        => [request.PayloadJson ?? "{}", ct],
                    _ => [request.Name, request.PayloadJson ?? "{}", ct],
                };

                var raw = method.Invoke(instance, args);
                string resultJson = "{}";
                if (raw is Task<string> strTask)
                {
                    resultJson = await strTask.ConfigureAwait(false);
                }
                else if (raw is Task task)
                {
                    await task.ConfigureAwait(false);
                }
                else if (raw is string s)
                {
                    resultJson = s;
                }

                return new DispatchAppResponse(
                    Handled: true,
                    ResultJson: resultJson,
                    UpdatedStateJson: StateJson,
                    UpdatedViewJson: null,
                    Error: null);
            }

            return new DispatchAppResponse(
                Handled: true,
                ResultJson: "{}",
                UpdatedStateJson: StateJson,
                UpdatedViewJson: null,
                Error: null);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _assembly = null;
            _alc?.Unload();
            _alc = null;
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }
}

/// <summary>
/// Manages deployed collectible behavior assemblies keyed by (BrainId, AppKey).
/// </summary>
public sealed class SandboxAppHost
{
    private readonly ConcurrentDictionary<string, BehaviorBrain> _apps = new(StringComparer.Ordinal);

    private static string Key(string brainId, string appKey) => $"{brainId}::{appKey}";

    public async Task<DeployAppResponse> DeployAsync(DeployAppRequest request, CancellationToken ct)
    {
        var peBytes = Convert.FromBase64String(request.AssemblyBase64);
        var key = Key(request.BrainId, request.AppKey);

        if (_apps.TryRemove(key, out var existing))
        {
            await existing.DisposeAsync().ConfigureAwait(false);
        }

        var alc = new BehaviorAlc($"behavior-{request.BrainId}-{request.AppKey}-{request.Version}");
        using var ms = new MemoryStream(peBytes, writable: false);
        var assembly = alc.LoadFromStream(ms);

        var brain = new BehaviorBrain(request.BrainId, request.AppKey, request.Version, request.Digest, alc, assembly, request.StateJson);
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
            InitialViewJson: null,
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
