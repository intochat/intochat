using System.Reflection;
using System.Text.Json;
using IntoChat.Sandbox.Wire;

namespace IntoChat.Sandbox;

internal sealed class LoadedScript(
    AppLoadContext loadContext,
    IntoChatClient client,
    CancellationTokenSource cts,
    string[] signals)
{
    public SemaphoreSlim Gate { get; } = new(1, 1);
    public AppLoadContext LoadContext { get; } = loadContext;
    public IntoChatClient Client { get; } = client;
    public CancellationTokenSource Cts { get; } = cts;
    public string[] Signals { get; } = signals;
    public Task RunTask { get; set; } = Task.CompletedTask;
    public object? Result { get; set; }
    public Exception? Fault { get; set; }
}

internal static class ScriptEntryPointInvoker
{
    public static LoadedScript CreateAndStart(
        DeployAppRequest request,
        Assembly assembly,
        AppLoadContext loadContext,
        Uri kernelUri,
        HttpClient httpClient,
        ILogger logger)
    {
        var (runMethod, usesScriptGlobals) = ResolveEntryPoint(assembly);
        var client = new IntoChatClient(request.BrainId, request.AppKey, kernelUri, request.AppToken ?? string.Empty, httpClient, logger)
        {
            ScriptAssembly = assembly,
        };
        var cts = new CancellationTokenSource();
        var loaded = new LoadedScript(loadContext, client, cts, ParseBehaviorSignals(request.SettingsJson));
        loaded.RunTask = Task.Run(() => ExecuteEntryPointAsync(request, loaded, runMethod, usesScriptGlobals, logger));
        return loaded;
    }

    internal static string DeploymentKey(string brainId, string appKey)
        => new NeuronId(brainId is ['@', .. var sys] ? BrainId.System(sys) : new BrainId(brainId), "app", appKey).FullKey();

    internal static Uri ResolveKernelUri(string? candidate, Uri fallback)
    {
        if (AppSandboxHost.TryExtractUnixSocketPath(candidate, out _))
        {
            return new Uri("http://localhost", UriKind.Absolute);
        }

        var resolved = !string.IsNullOrWhiteSpace(candidate) && Uri.TryCreate(candidate, UriKind.Absolute, out var parsed) ? parsed : fallback;
        if (resolved.IsLoopback && string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase))
        {
            return new UriBuilder(resolved) { Host = "host.docker.internal" }.Uri;
        }

        return resolved;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Sandboxed user script entry point captures any script fault into LoadedScript.Fault.")]
    private static async Task ExecuteEntryPointAsync(
        DeployAppRequest request,
        LoadedScript loaded,
        MethodInfo runMethod,
        bool usesScriptGlobals,
        ILogger logger)
    {
        var cts = loaded.Cts;
        try
        {
            var raw = usesScriptGlobals ? runMethod.Invoke(null, [loaded.Client, cts.Token]) : InvokeAssemblyEntryPoint(runMethod);
            loaded.Result = await UnwrapInvocationOutcomeAsync(raw, runMethod.ReturnType, cts.Token).ConfigureAwait(false);
            loaded.Client.MarkCompleted();
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            loaded.Client.MarkCanceled(cts.Token);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is OperationCanceledException && cts.IsCancellationRequested)
        {
            loaded.Client.MarkCanceled(cts.Token);
        }
        catch (Exception ex)
        {
            var unwrapped = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
            loaded.Fault = unwrapped;
            loaded.Client.MarkFaulted(unwrapped);
            logger.LogWarning(unwrapped, "Sandboxed behavior script {BrainId}/{AppKey} faulted.", request.BrainId, request.AppKey);
        }
    }

    private static (MethodInfo Method, bool UsesScriptGlobals) ResolveEntryPoint(Assembly assembly)
    {
        var globalsType = assembly.GetType("DigitalBrainScriptBootstrap", throwOnError: false);
        var runMethod = globalsType?.GetMethod("RunEntryPointAsync", BindingFlags.Public | BindingFlags.Static, null, [typeof(IBrain), typeof(CancellationToken)], null);
        if (runMethod is not null)
        {
            return (runMethod, true);
        }

        return assembly.EntryPoint is { } entryPoint
            ? (entryPoint, false)
            : throw new InvalidOperationException($"Assembly '{assembly.GetName().Name}' contains no DigitalBrainScriptBootstrap.RunEntryPointAsync or EntryPoint.");
    }

    private static object? InvokeAssemblyEntryPoint(MethodInfo entryPoint)
    {
        var parameters = entryPoint.GetParameters();
        return parameters.Length switch
        {
            0 => entryPoint.Invoke(null, null),
            1 when parameters[0].ParameterType == typeof(string[]) => entryPoint.Invoke(null, [Array.Empty<string>()]),
            _ => throw new InvalidOperationException($"Unsupported EntryPoint signature on '{entryPoint.DeclaringType?.FullName}.{entryPoint.Name}'."),
        };
    }

    private static async Task<object?> UnwrapInvocationOutcomeAsync(object? raw, Type returnType, CancellationToken ct)
    {
        if (raw is Task task)
        {
            await task.WaitAsync(ct).ConfigureAwait(false);
            return returnType.IsGenericType ? task.GetType().GetProperty("Result", BindingFlags.Instance | BindingFlags.Public)?.GetValue(task) : null;
        }

        if (raw is ValueTask valueTask)
        {
            await valueTask.ConfigureAwait(false);
            return null;
        }

        if (raw is not null && raw.GetType() is { IsGenericType: true } vtType && vtType.GetGenericTypeDefinition() == typeof(ValueTask<>))
        {
            var asTask = (Task)vtType.GetMethod("AsTask", BindingFlags.Instance | BindingFlags.Public)!.Invoke(raw, null)!;
            await asTask.WaitAsync(ct).ConfigureAwait(false);
            return asTask.GetType().GetProperty("Result", BindingFlags.Instance | BindingFlags.Public)?.GetValue(asTask);
        }

        return raw;
    }

    private static string[] ParseBehaviorSignals(string? settingsJson)
    {
        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            return [];
        }

        try
        {
            using var doc = JsonDocument.Parse(settingsJson);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? ExtractSignalNames(doc.RootElement) : [];
        }
        catch (JsonException ex)
        {
            SandboxConsoleLog.For(typeof(AppSandboxHost)).LogDebug(ex, "Malformed sandbox settings JSON while parsing behavior signals.");
            return [];
        }
    }

    private static string[] ExtractSignalNames(JsonElement root)
    {
        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, "signals", StringComparison.OrdinalIgnoreCase) && prop.Value.ValueKind == JsonValueKind.Array)
            {
                return
                [
                    .. prop.Value.EnumerateArray()
                        .Where(static e => e.ValueKind == JsonValueKind.String)
                        .Select(static e => e.GetString()!)
                        .Where(static s => !string.IsNullOrWhiteSpace(s))
                        .Distinct(StringComparer.OrdinalIgnoreCase),
                ];
            }
        }

        return [];
    }
}
