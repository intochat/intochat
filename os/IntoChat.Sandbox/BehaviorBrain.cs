using IntoChat.Sdk.Sandbox;
using IntoChat.Sandbox;
using System.Reflection;
using System.Text.Json;
using DigitalBrain;
using IntoChat.Sdk.Sandbox.Wire;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;

namespace IntoChat.Sandbox;

/// <summary>
/// Single-flight reactive runner per (BrainId, AppKey) backed by a collectible <see cref="BehaviorAlc"/>.
/// </summary>
public sealed class BehaviorBrain : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IHttpClientFactory _httpClientFactory;
    private BehaviorAlc? _alc;
    private Assembly? _assembly;

    public string BrainId { get; }
    public string AppKey { get; }
    public string Version { get; private set; }
    public string Digest { get; private set; }
    public string? StateJson { get; private set; }

    public BehaviorBrain(
        string brainId,
        string appKey,
        string version,
        string digest,
        BehaviorAlc alc,
        Assembly assembly,
        string? stateJson,
        IHttpClientFactory httpClientFactory)
    {
        BrainId = brainId;
        AppKey = appKey;
        Version = version;
        Digest = digest;
        _alc = alc;
        _assembly = assembly;
        StateJson = stateJson;
        _httpClientFactory = httpClientFactory;
    }

    public string? TryRenderInitialViewJson()
    {
        if (_assembly is null) { return null; }
        foreach (var type in _assembly.GetExportedTypes())
        {
            if (!type.IsClass || type.IsAbstract) { continue; }
            var render = type.GetMethod("Render", BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
            if (render is null) { continue; }
            var instance = render.IsStatic ? null : Activator.CreateInstance(type);
            var view = InvokeRender(render, instance, StateJson);
            if (view is not null) { return JsonSerializer.Serialize(view); }
        }

        return null;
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

            await using var remoteBrain = new SandboxRemoteBrain(
                request.BrainId,
                request.KernelUrl,
                request.AppToken,
                request.HopCount,
                _httpClientFactory);

            foreach (var type in _assembly.GetExportedTypes())
            {
                if (!type.IsClass || type.IsAbstract) { continue; }
                var method = FindEntryMethod(type, request.Name);
                if (method is null) { continue; }

                var instance = method.IsStatic ? null : Activator.CreateInstance(type);
                RestoreStateProperty(type, instance, StateJson);
                var args = BindParameters(method.GetParameters(), remoteBrain, request, ct);
                var raw = method.Invoke(instance, args);
                var resultJson = await UnwrapResultAsync(raw).ConfigureAwait(false);

                StateJson = CaptureStateProperty(type, instance) ?? StateJson;
                var render = type.GetMethod("Render", BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
                var viewJson = render is not null && InvokeRender(render, instance, StateJson) is { } view
                    ? JsonSerializer.Serialize(view)
                    : null;

                return new DispatchAppResponse(true, resultJson, StateJson, viewJson, null);
            }

            return new DispatchAppResponse(true, "{}", StateJson, TryRenderInitialViewJson(), null);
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

    private static MethodInfo? FindEntryMethod(Type type, string? name)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
        if (!string.IsNullOrWhiteSpace(name) && type.GetMethod(name, flags) is { } named) { return named; }
        return type.GetMethod("ExecuteAsync", flags)
            ?? type.GetMethod("HandleAsync", flags)
            ?? type.GetMethod("OnSignal", flags);
    }

    private static object?[] BindParameters(ParameterInfo[] parameters, IBrain brain, DispatchAppRequest request, CancellationToken ct)
    {
        var values = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            var pType = parameters[i].ParameterType;
            values[i] = pType == typeof(IBrain) ? brain
                : pType == typeof(CancellationToken) ? ct
                : pType == typeof(string) && parameters[i].Name?.Contains("state", StringComparison.OrdinalIgnoreCase) == true ? request.StateJson ?? "{}"
                : pType == typeof(string) && parameters[i].Name?.Contains("name", StringComparison.OrdinalIgnoreCase) == true ? request.Name ?? string.Empty
                : pType == typeof(string) ? request.PayloadJson ?? "{}"
                : null;
        }

        return values;
    }

    private static void RestoreStateProperty(Type type, object? instance, string? stateJson)
    {
        if (instance is null || string.IsNullOrWhiteSpace(stateJson)) { return; }
        var prop = type.GetProperty("State", BindingFlags.Public | BindingFlags.Instance);
        if (prop is not { CanWrite: true }) { return; }
        if (prop.PropertyType == typeof(string)) { prop.SetValue(instance, stateJson); }
        else { prop.SetValue(instance, JsonSerializer.Deserialize(stateJson, prop.PropertyType)); }
    }

    private static string? CaptureStateProperty(Type type, object? instance)
    {
        if (instance is null) { return null; }
        var prop = type.GetProperty("State", BindingFlags.Public | BindingFlags.Instance);
        if (prop is not { CanRead: true }) { return null; }
        var value = prop.GetValue(instance);
        return value switch
        {
            null => null,
            string s => s,
            _ => JsonSerializer.Serialize(value, prop.PropertyType),
        };
    }

    private static View? InvokeRender(MethodInfo render, object? instance, string? stateJson)
    {
        var parms = render.GetParameters();
        object?[] args = parms.Length == 1 && parms[0].ParameterType == typeof(string) ? [stateJson ?? "{}"] : [];
        return render.Invoke(instance, args) as View;
    }

    private static async Task<string> UnwrapResultAsync(object? raw)
    {
        if (raw is Task<string> strTask) { return await strTask.ConfigureAwait(false); }
        if (raw is Task task) { await task.ConfigureAwait(false); return "{}"; }
        if (raw is string s) { return s; }
        return raw is null ? "{}" : JsonSerializer.Serialize(raw);
    }
}
