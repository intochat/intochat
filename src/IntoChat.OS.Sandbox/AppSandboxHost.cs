using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Sandbox.Wire;
using IntoChat.Sdk;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Sandbox;

/// <summary>DI singleton hosting isolated <see cref="AppLoadContext"/> instances for deployed brain apps.</summary>
public sealed partial class AppSandboxHost
{
    private static readonly Uri FallbackKernelUri = new("http://localhost:8080", UriKind.Absolute);

    private readonly ConcurrentDictionary<string, LoadedApp> _apps = new(StringComparer.Ordinal);
    private readonly HttpClient _httpClient;
    private readonly Uri _defaultKernelUri;
    private readonly ILogger<AppSandboxHost> _logger;
    private readonly string? _contractsDirectory;

    [ActivatorUtilitiesConstructor]
    public AppSandboxHost(
        HttpClient httpClient,
        IConfiguration configuration,
        ILogger<AppSandboxHost> logger)
        : this(
            httpClient,
            ResolveConfiguredKernelUri(configuration),
            logger,
            contractsDirectory: null)
    {
    }

    public AppSandboxHost(
        HttpClient httpClient,
        Uri? defaultKernelUri = null,
        ILogger<AppSandboxHost>? logger = null,
        string? contractsDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
        _defaultKernelUri = defaultKernelUri ?? FallbackKernelUri;
        _logger = logger ?? SandboxConsoleLog.For<AppSandboxHost>();
        _contractsDirectory = string.IsNullOrWhiteSpace(contractsDirectory) ? null : contractsDirectory;
        AppLoadContext.ConfigureContractsDirectory(_contractsDirectory);
    }

    public int LoadedAppCount => _apps.Count;

    public async Task<DeployAppResponse> DeployAsync(DeployAppRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.BrainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.AppKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.AssemblyBase64);
        cancellationToken.ThrowIfCancellationRequested();

        var key = DeploymentKey(request.BrainId, request.AppKey);
        var assemblyBytes = Convert.FromBase64String(request.AssemblyBase64);
        var loadContext = new AppLoadContext($"{key}@{request.Version}", _contractsDirectory);

        LoadedApp loaded;
        try
        {
            using var stream = new MemoryStream(assemblyBytes, writable: false);
            var assembly = loadContext.LoadFromStream(stream);
            loaded = CreateLoadedApp(request, assembly, loadContext);
        }
        catch
        {
            RuntimeProtocol.Forget(loadContext);
            loadContext.Unload();
            throw;
        }

        if (_apps.TryRemove(key, out var previous))
        {
            await UnloadInstanceAsync(previous, cancellationToken).ConfigureAwait(false);
        }

        _apps[key] = loaded;

        await loaded.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var initialViewJson = RenderViewJson(loaded);
            var initialStateJson = SerializeState(loaded);

            _logger.LogInformation(
                "Deployed sandbox app {BrainId}/{AppKey} version {Version} ({CommandCount} commands, {SignalCount} signals, {ScheduleCount} schedules).",
                request.BrainId,
                request.AppKey,
                request.Version,
                loaded.Commands.Count,
                loaded.SignalHandlers.Count,
                loaded.ScheduleHandlers.Count);

            return new DeployAppResponse(
                request.BrainId,
                request.AppKey,
                request.Version,
                request.Digest,
                loaded.Title,
                loaded.Summary,
                [.. loaded.Commands.Values.Select(c => new SandboxCommandDescriptor(c.Name, c.Description))],
                [.. loaded.SignalHandlers.Keys.Concat(loaded.SynapseSignals.Keys).Concat(loaded.BehaviorSignals).Distinct(StringComparer.OrdinalIgnoreCase)],
                [.. loaded.ScheduleHandlers.Keys.Concat(loaded.SynapseSchedules.Keys).Distinct(StringComparer.OrdinalIgnoreCase)],
                initialViewJson,
                initialStateJson);
        }
        finally
        {
            loaded.Gate.Release();
        }
    }

    public async Task<DispatchAppResponse> DispatchAsync(DispatchAppRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.BrainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.AppKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Kind);

        var key = DeploymentKey(request.BrainId, request.AppKey);
        if (!_apps.TryGetValue(key, out var loaded))
        {
            throw new KeyNotFoundException($"Sandbox app '{key}' is not deployed.");
        }

        await loaded.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RefreshDeploymentBindings(loaded, request);

            object? invocationResult = null;
            bool handled;

            try
            {
                switch (request.Kind.ToLowerInvariant())
                {
                    case "render":
                        handled = true;
                        break;

                    case "signal":
                        if (loaded.IsBehaviorScript)
                        {
                            if (string.IsNullOrWhiteSpace(request.Name))
                            {
                                handled = false;
                                break;
                            }

                            handled = true;
                            loaded.BehaviorClient?.EnqueueSignalEvent(request.Name, request.PayloadJson);
                            break;
                        }

                        if (loaded.IsSynapseUnit)
                        {
                            if (string.IsNullOrWhiteSpace(request.Name)
                                || !loaded.SynapseSignals.TryGetValue(request.Name, out var synapseSignalHandlers))
                            {
                                handled = false;
                                break;
                            }

                            handled = true;
                            foreach (var descriptor in synapseSignalHandlers)
                            {
                                await InvokeSynapseAsync(loaded, descriptor, request.Name, request.PayloadJson, cancellationToken)
                                    .ConfigureAwait(false);
                            }
                            break;
                        }

                        if (string.IsNullOrWhiteSpace(request.Name)
                            || !loaded.SignalHandlers.TryGetValue(request.Name, out var signalMethods))
                        {
                            handled = false;
                            break;
                        }

                        handled = true;
                        foreach (var method in signalMethods)
                        {
                            invocationResult = ApplyStateOutcome(
                                loaded,
                                await InvokeHandlerAsync(loaded.Instance!, method, request.PayloadJson, cancellationToken).ConfigureAwait(false));
                        }
                        break;

                    case "schedule":
                        if (loaded.IsSynapseUnit)
                        {
                            if (string.IsNullOrWhiteSpace(request.Name)
                                || !loaded.SynapseSchedules.TryGetValue(request.Name, out var synapseScheduleHandlers))
                            {
                                handled = false;
                                break;
                            }

                            handled = true;
                            foreach (var descriptor in synapseScheduleHandlers)
                            {
                                await InvokeSynapseAsync(loaded, descriptor, request.Name, request.PayloadJson, cancellationToken)
                                    .ConfigureAwait(false);
                            }
                            break;
                        }

                        if (string.IsNullOrWhiteSpace(request.Name)
                            || !loaded.ScheduleHandlers.TryGetValue(request.Name, out var scheduleMethods))
                        {
                            handled = false;
                            break;
                        }

                        handled = true;
                        foreach (var method in scheduleMethods)
                        {
                            invocationResult = await InvokeHandlerAsync(loaded.Instance!, method, request.PayloadJson, cancellationToken)
                                .ConfigureAwait(false);
                        }
                        break;

                    case "command":
                        if (string.IsNullOrWhiteSpace(request.Name)
                            || !loaded.Commands.TryGetValue(request.Name, out var command)
                            || loaded.Instance is null)
                        {
                            handled = false;
                            break;
                        }

                        handled = true;
                        invocationResult = await InvokeHandlerAsync(loaded.Instance, command.Method, request.PayloadJson, cancellationToken)
                            .ConfigureAwait(false);
                        break;

                    default:
                        return new DispatchAppResponse(
                            Handled: false,
                            ResultJson: null,
                            UpdatedStateJson: SerializeState(loaded),
                            UpdatedViewJson: null,
                            Error: $"Unsupported dispatch kind '{request.Kind}'.");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var unwrapped = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
                _logger.LogError(unwrapped, "Error dispatching {Kind} '{Name}' to {BrainId}/{AppKey}.", request.Kind, request.Name, request.BrainId, request.AppKey);

                return new DispatchAppResponse(
                    Handled: true,
                    ResultJson: null,
                    UpdatedStateJson: SerializeState(loaded),
                    UpdatedViewJson: null,
                    Error: unwrapped.Message);
            }

            var resultJson = invocationResult is null
                ? null
                : JsonSerializer.Serialize(invocationResult, invocationResult.GetType(), IntoChatClient.JsonOptions);
            var updatedStateJson = SerializeState(loaded);
            var updatedViewJson = RenderViewJson(loaded);

            return new DispatchAppResponse(handled, resultJson, updatedStateJson, updatedViewJson);
        }
        finally
        {
            loaded.Gate.Release();
        }
    }

    public async Task<UnloadAppResponse> UnloadAsync(string brainId, string appKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(appKey);

        var key = DeploymentKey(brainId, appKey);
        if (!_apps.TryRemove(key, out var loaded))
        {
            return new UnloadAppResponse(Unloaded: false, brainId, appKey);
        }

        await UnloadInstanceAsync(loaded, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Unloaded sandbox app {BrainId}/{AppKey}.", brainId, appKey);
        return new UnloadAppResponse(Unloaded: true, brainId, appKey);
    }

    private LoadedApp CreateLoadedApp(DeployAppRequest request, Assembly assembly, AppLoadContext loadContext)
    {
        if (!TryDiscoverAppType(assembly, request.AppKey, out var discovered))
        {
            var catalog = SynapseCatalog.Scan(assembly);
            if (catalog.Synapses.Count > 0)
            {
                return CreateLoadedSynapseUnit(request, loadContext, catalog);
            }

            if (TryDiscoverBehaviorScriptType(assembly, out var behaviorType, out var runMethod))
            {
                return CreateLoadedBehaviorScript(request, loadContext, behaviorType, runMethod);
            }

            throw new InvalidOperationException(
                $"Assembly '{assembly.GetName().Name}' contains no [App] type inheriting BrainApp<TState, TSettings>, no [Synapse] methods, and no IBehaviorScript entry point.");
        }

        var (appType, appAttribute, brainAppBaseType) = discovered;
        var typeArgs = brainAppBaseType.GetGenericArguments();
        var stateType = typeArgs[0];
        var settingsType = typeArgs[1];

        var instance = Activator.CreateInstance(appType)
            ?? throw new InvalidOperationException($"Could not instantiate app type '{appType.FullName}'.");

        var state = DeserializeOrCreate(request.StateJson, stateType);
        var settings = DeserializeOrCreate(request.SettingsJson, settingsType);
        var kernelUri = ResolveKernelUri(request.KernelUrl, _defaultKernelUri);
        var appToken = request.AppToken ?? string.Empty;

        var bindMethod = brainAppBaseType.GetMethod(nameof(BrainApp<object, object>.Bind), BindingFlags.Instance | BindingFlags.Public)
            ?? throw new MissingMethodException(brainAppBaseType.FullName, nameof(BrainApp<object, object>.Bind));
        var renderMethod = appType.GetMethod(nameof(BrainApp<object, object>.Render), BindingFlags.Instance | BindingFlags.Public)
            ?? throw new MissingMethodException(appType.FullName, nameof(BrainApp<object, object>.Render));
        var stateProperty = brainAppBaseType.GetProperty(nameof(BrainApp<object, object>.State), BindingFlags.Instance | BindingFlags.Public)
            ?? throw new MissingMemberException(brainAppBaseType.FullName, nameof(BrainApp<object, object>.State));
        var settingsProperty = brainAppBaseType.GetProperty(nameof(BrainApp<object, object>.Settings), BindingFlags.Instance | BindingFlags.Public)
            ?? throw new MissingMemberException(brainAppBaseType.FullName, nameof(BrainApp<object, object>.Settings));

        var client = new IntoChatClient(request.BrainId, request.AppKey, kernelUri, appToken, _httpClient, _logger);
        bindMethod.Invoke(instance, [client, state, settings]);

        var signalHandlers = new Dictionary<string, List<MethodInfo>>(StringComparer.OrdinalIgnoreCase);
        var scheduleHandlers = new Dictionary<string, List<MethodInfo>>(StringComparer.OrdinalIgnoreCase);
        var commands = new Dictionary<string, CommandEntry>(StringComparer.OrdinalIgnoreCase);

        var methods = appType.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        foreach (var method in methods)
        {
            if (method.DeclaringType == typeof(object) || method.DeclaringType == brainAppBaseType)
            {
                continue;
            }

            foreach (var onSignal in method.GetCustomAttributes<OnSignalAttribute>(inherit: false))
            {
                if (!signalHandlers.TryGetValue(onSignal.Signal, out var list))
                {
                    list = [];
                    signalHandlers[onSignal.Signal] = list;
                }
                list.Add(method);
            }

            foreach (var every in method.GetCustomAttributes<EveryAttribute>(inherit: false))
            {
                if (!scheduleHandlers.TryGetValue(every.Cron, out var list))
                {
                    list = [];
                    scheduleHandlers[every.Cron] = list;
                }
                list.Add(method);
            }

            if (method.GetCustomAttribute<OnCommandAttribute>(inherit: false) is { } onCommand)
            {
                commands[onCommand.Name] = new CommandEntry(onCommand.Name, onCommand.Description, method);
            }
        }

        var title = string.IsNullOrWhiteSpace(appAttribute.Title) ? appAttribute.Key : appAttribute.Title;
        return new LoadedApp(
            loadContext,
            instance,
            stateType,
            settingsType,
            bindMethod,
            renderMethod,
            stateProperty,
            settingsProperty,
            request.BrainId,
            request.AppKey,
            title,
            appAttribute.Summary,
            kernelUri,
            appToken,
            signalHandlers,
            scheduleHandlers,
            commands,
            isSynapseUnit: false,
            synapseState: null,
            slotBindings: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            synapseSignals: new Dictionary<string, List<SynapseDescriptor>>(StringComparer.OrdinalIgnoreCase),
            synapseSchedules: new Dictionary<string, List<SynapseDescriptor>>(StringComparer.OrdinalIgnoreCase));
    }

    private LoadedApp CreateLoadedSynapseUnit(
        DeployAppRequest request,
        AppLoadContext loadContext,
        SynapseCatalog catalog)
    {

        var stateType = catalog.States.Values.FirstOrDefault()
            ?? catalog.Synapses[0].State;
        var initialState = DeserializeOrCreate(request.StateJson, stateType);
        var kernelUri = ResolveKernelUri(request.KernelUrl, _defaultKernelUri);
        var appToken = request.AppToken ?? string.Empty;
        var slotBindings = ParseSlotBindings(request.SettingsJson);

        MethodInfo? renderMethod = null;
        var synapseSignals = new Dictionary<string, List<SynapseDescriptor>>(StringComparer.OrdinalIgnoreCase);
        var synapseSchedules = new Dictionary<string, List<SynapseDescriptor>>(StringComparer.OrdinalIgnoreCase);

        foreach (var descriptor in catalog.Synapses)
        {
            if (descriptor.Kind == SynapseKind.View)
            {
                renderMethod ??= descriptor.Function;
                continue;
            }

            if (descriptor.Every is { Text.Length: > 0 } every)
            {
                if (!synapseSchedules.TryGetValue(every.Text, out var schedList))
                {
                    schedList = [];
                    synapseSchedules[every.Text] = schedList;
                }
                schedList.Add(descriptor);
            }

            var signalAlias = descriptor.SignalAlias
                ?? descriptor.Signal?.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias
                ?? descriptor.Signal?.Name;
            if (!string.IsNullOrWhiteSpace(signalAlias))
            {
                if (!synapseSignals.TryGetValue(signalAlias, out var sigList))
                {
                    sigList = [];
                    synapseSignals[signalAlias] = sigList;
                }
                sigList.Add(descriptor);
            }
        }

        return new LoadedApp(
            loadContext,
            instance: null,
            stateType,
            settingsType: typeof(Dictionary<string, string>),
            bindMethod: null,
            renderMethod,
            stateProperty: null,
            settingsProperty: null,
            request.BrainId,
            request.AppKey,
            title: request.AppKey,
            summary: string.Empty,
            kernelUri,
            appToken,
            signalHandlers: new Dictionary<string, List<MethodInfo>>(StringComparer.OrdinalIgnoreCase),
            scheduleHandlers: new Dictionary<string, List<MethodInfo>>(StringComparer.OrdinalIgnoreCase),
            commands: new Dictionary<string, CommandEntry>(StringComparer.OrdinalIgnoreCase),
            isSynapseUnit: true,
            synapseState: initialState,
            slotBindings,
            synapseSignals,
            synapseSchedules);
    }

    private bool TryDiscoverAppType(
        Assembly assembly,
        string requestedAppKey,
        out (Type AppType, AppAttribute Attribute, Type BrainAppBaseType) discovered)
    {
        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = [.. ex.Types.Where(static t => t is not null).Cast<Type>()];
        }

        var candidates = new List<(Type AppType, AppAttribute Attribute, Type BrainAppBaseType)>();
        foreach (var type in types)
        {
            try
            {
                if (type is not { IsClass: true, IsAbstract: false })
                {
                    continue;
                }

                var brainAppBase = FindBrainAppBaseType(type);
                if (brainAppBase is null)
                {
                    continue;
                }

                var appAttr = type.GetCustomAttribute<AppAttribute>(inherit: false);
                if (appAttr is null)
                {
                    continue;
                }

                candidates.Add((type, appAttr, brainAppBase));
            }
            catch (Exception ex) when (ex is TypeLoadException or FileLoadException or FileNotFoundException or BadImageFormatException)
            {
                _logger.LogDebug(ex, "Skipping non-app type {TypeName} during sandbox discovery.", type.FullName);
            }
        }

        if (candidates.Count == 0)
        {
            discovered = default;
            return false;
        }

        var exact = candidates.FirstOrDefault(c => string.Equals(c.Attribute.Key, requestedAppKey, StringComparison.OrdinalIgnoreCase));
        if (exact.AppType is not null)
        {
            discovered = exact;
            return true;
        }

        if (candidates.Count == 1)
        {
            discovered = candidates[0];
            return true;
        }

        throw new InvalidOperationException(
            $"Assembly '{assembly.GetName().Name}' contains multiple [App] types and none match key '{requestedAppKey}'.");
    }

    private static Type? FindBrainAppBaseType(Type type)
    {
        var current = type.BaseType;
        while (current is not null)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(BrainApp<,>))
            {
                return current;
            }

            current = current.BaseType;
        }

        return null;
    }

    private void RefreshDeploymentBindings(LoadedApp loaded, DispatchAppRequest request)
    {
        var needsRebind = false;

        if (!string.IsNullOrWhiteSpace(request.KernelUrl))
        {
            loaded.KernelUri = ResolveKernelUri(request.KernelUrl, loaded.KernelUri);
            needsRebind = true;
        }

        if (request.AppToken is not null)
        {
            loaded.AppToken = request.AppToken;
            needsRebind = true;
        }

        if (loaded.IsBehaviorScript || loaded.IsSynapseUnit)
        {
            if (loaded.IsSynapseUnit)
            {
                if (!string.IsNullOrWhiteSpace(request.StateJson))
                {
                    loaded.SynapseState = DeserializeOrCreate(request.StateJson, loaded.StateType);
                }

                if (!string.IsNullOrWhiteSpace(request.SettingsJson))
                {
                    loaded.SlotBindings = ParseSlotBindings(request.SettingsJson);
                }
            }

            return;
        }

        var state = !string.IsNullOrWhiteSpace(request.StateJson)
            ? DeserializeOrCreate(request.StateJson, loaded.StateType)
            : loaded.StateProperty!.GetValue(loaded.Instance) ?? Activator.CreateInstance(loaded.StateType)!;

        var settings = !string.IsNullOrWhiteSpace(request.SettingsJson)
            ? DeserializeOrCreate(request.SettingsJson, loaded.SettingsType)
            : loaded.SettingsProperty!.GetValue(loaded.Instance) ?? Activator.CreateInstance(loaded.SettingsType)!;

        if (needsRebind || !string.IsNullOrWhiteSpace(request.StateJson) || !string.IsNullOrWhiteSpace(request.SettingsJson))
        {
            var client = new IntoChatClient(loaded.BrainId, loaded.AppKey, loaded.KernelUri, loaded.AppToken, _httpClient, _logger);
            loaded.BindMethod!.Invoke(loaded.Instance, [client, state, settings]);
        }
    }

    private LoadedApp CreateLoadedBehaviorScript(
        DeployAppRequest request,
        AppLoadContext loadContext,
        Type behaviorType,
        MethodInfo runMethod)
    {
        var instance = Activator.CreateInstance(behaviorType)
            ?? throw new InvalidOperationException($"Could not instantiate behavior script type '{behaviorType.FullName}'.");
        var kernelUri = ResolveKernelUri(request.KernelUrl, _defaultKernelUri);
        var appToken = request.AppToken ?? string.Empty;
        var client = new IntoChatClient(request.BrainId, request.AppKey, kernelUri, appToken, _httpClient, _logger);
        var subscribedSignals = ParseBehaviorSignals(request.SettingsJson);
        var cts = new CancellationTokenSource();

        var loopTask = Task.Run(async () =>
        {
            try
            {
                var raw = runMethod.Invoke(instance, [client, cts.Token]);
                if (raw is Task task)
                {
                    await task.WaitAsync(cts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
            }
            catch (TargetInvocationException ex) when (ex.InnerException is OperationCanceledException && cts.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                var unwrapped = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
                _logger.LogWarning(unwrapped, "Sandboxed behavior script {BrainId}/{AppKey} faulted.", request.BrainId, request.AppKey);
            }
        });

        return new LoadedApp(
            loadContext,
            instance,
            typeof(object),
            typeof(Dictionary<string, string>),
            bindMethod: null,
            renderMethod: null,
            stateProperty: null,
            settingsProperty: null,
            request.BrainId,
            request.AppKey,
            title: request.AppKey,
            summary: string.Empty,
            kernelUri,
            appToken,
            signalHandlers: new Dictionary<string, List<MethodInfo>>(StringComparer.OrdinalIgnoreCase),
            scheduleHandlers: new Dictionary<string, List<MethodInfo>>(StringComparer.OrdinalIgnoreCase),
            commands: new Dictionary<string, CommandEntry>(StringComparer.OrdinalIgnoreCase),
            isSynapseUnit: false,
            synapseState: null,
            slotBindings: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            synapseSignals: new Dictionary<string, List<SynapseDescriptor>>(StringComparer.OrdinalIgnoreCase),
            synapseSchedules: new Dictionary<string, List<SynapseDescriptor>>(StringComparer.OrdinalIgnoreCase),
            isBehaviorScript: true,
            behaviorClient: client,
            behaviorCts: cts,
            behaviorTask: loopTask,
            behaviorSignals: subscribedSignals);
    }

    private bool TryDiscoverBehaviorScriptType(Assembly assembly, out Type behaviorType, out MethodInfo runMethod)
    {
        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = [.. ex.Types.Where(static t => t is not null).Cast<Type>()];
        }

        foreach (var type in types)
        {
            if (type is not { IsClass: true, IsAbstract: false })
            {
                continue;
            }

            var implementsMarker = type.GetInterfaces().Any(static i =>
                string.Equals(i.FullName, "IntoChat.OS.Modules.Apps.Scripts.IBehaviorScript", StringComparison.Ordinal));
            var candidateMethod = type.GetMethod(
                "RunAsync",
                BindingFlags.Instance | BindingFlags.Public,
                binder: null,
                [typeof(IBrain), typeof(CancellationToken)],
                modifiers: null);
            if (candidateMethod is not null
                && typeof(Task).IsAssignableFrom(candidateMethod.ReturnType)
                && (implementsMarker || candidateMethod.DeclaringType == type))
            {
                behaviorType = type;
                runMethod = candidateMethod;
                return true;
            }
        }

        behaviorType = null!;
        runMethod = null!;
        return false;
    }

    private static string[] ParseBehaviorSignals(string? settingsJson)
    {
        using var doc = TryParseJson(settingsJson);
        if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        if (TryGetPropertyCaseInsensitive(doc.RootElement, "signals", out var signalsElement)
            && signalsElement.ValueKind == JsonValueKind.Array)
        {
            return
            [
                .. signalsElement.EnumerateArray()
                    .Where(static e => e.ValueKind == JsonValueKind.String)
                    .Select(static e => e.GetString()!)
                    .Where(static s => !string.IsNullOrWhiteSpace(s))
                    .Distinct(StringComparer.OrdinalIgnoreCase),
            ];
        }

        return [];
    }
}
