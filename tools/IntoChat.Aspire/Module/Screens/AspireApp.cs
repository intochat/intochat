using IntoChat.Access;
using IntoChat.Neurons;
using IntoChat.CiRunners;
using IntoChat.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Modules.Apps;
using IntoChat.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Aspire.Screens;

[Neuron("app.aspire")]
[Screen("app.aspire", Title = ".NET Aspire", Icon = "activity", Category = "Developer", Launch = AppLaunch.Maximized)]
public sealed partial class AspireApp : Screen<AspireAppState>
{
    public const string AppName = "aspire";

    private ILogger Log { get; }
    private IConfiguration? Configuration { get; }
    private IPinVaultStatusReader? PinVaultReader { get; }
    private BrainResonanceCoordinator? Resonance { get; }
    private TimeProvider Clock { get; }

    public AspireApp() : this(null, null, null, null, null) { }

    [ActivatorUtilitiesConstructor]
    public AspireApp(
        IConfiguration? configuration = null, ILogger<AspireApp>? logger = null, IPinVaultStatusReader? pinVaultReader = null,
        BrainResonanceCoordinator? resonance = null, TimeProvider? time = null)
    {
        Configuration = configuration;
        Log = (ILogger?)logger ?? NullLogger<AspireApp>.Instance;
        PinVaultReader = pinVaultReader;
        Resonance = resonance;
        Clock = time ?? TimeProvider.System;
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<AspireApp>(
        AppName,
        "1.0.0",
        description: "Built-in .NET Aspire operator dashboard for resources, distributed traces, structured logs, console logs, metrics, and Sovereign OS telemetry.",
        operations:
        [
            new("open", "Open the .NET Aspire Dashboard on a section or trace deep-link."),
            new("select-section", "Switch between resources, traces, structuredlogs, consolelogs, and metrics."),
            new("focus-trace", "Deep-link directly to a distributed trace span tree."),
            new("connect", "Connect to a live http/https .NET Aspire Dashboard endpoint."),
            new("reload", "Reload the active .NET Aspire Dashboard frame."),
            new("open-external", "Open the active .NET Aspire Dashboard URL in the system browser."),
            new("roll-kernel", "Owner-gated blue/green kernel roll via IAspire.Execute(\"os-b\", \"roll-kernel\")."),
            new("refresh-observatory", "Refresh Sovereign OS Observatory telemetry (GI scorecard, pin-vault, operator_pool, replicas)."),
        ]);

    public new AspireAppState State => base.State;
    public View Render() => Preview(State);
    protected override View Render(AspireAppState state) => new(".NET Aspire", AspireAppView.RenderShell(state, state.LastRejection));

    private async Task<bool> ApplyDecisionAsync(Decision<AspireAppState> decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        if (decision.IsRefused)
        {
            await PublishEphemeral(decision.Rejection).ConfigureAwait(true);
            await Show(State with { LastRejection = decision.Rejection }).ConfigureAwait(true);
            return false;
        }

        var next = decision.Next with { LastRejection = null };
        await (decision.Events.Count > 0 ? Save(next, decision.Events) : Show(next)).ConfigureAwait(true);
        return true;
    }

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        Debug_ActivatedScreen(Log, SafeScreenLabel());
        var hydrated = await RefreshObservatoryStateAsync(HydrateEndpointFromConfiguration(State), cancellationToken);
        if (hydrated != State) { await Show(hydrated); }
    }

    [On]
    public async Task Open(AspireOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var basis = await RefreshObservatoryStateAsync(HydrateEndpointFromConfiguration(State), CancellationToken.None);
        var requestedSection = !string.IsNullOrWhiteSpace(request.Section) ? request.Section : request.View;
        if (string.IsNullOrWhiteSpace(requestedSection) && string.IsNullOrWhiteSpace(request.TraceId) && string.IsNullOrWhiteSpace(request.BaseUrl) && string.IsNullOrWhiteSpace(request.Input))
        {
            await Show(basis);
            return;
        }

        _ = await ApplyDecisionAsync(basis.ApplyOpen(requestedSection, request.TraceId, request.Input, request.BaseUrl));
    }

    [On] public Task SelectSection(AspireSelectSection request) => ApplyDecisionAsync(State.SelectSection((request ?? throw new ArgumentNullException(nameof(request))).Section));
    [On] public Task FocusTrace(AspireFocusTrace request) => ApplyDecisionAsync(State.FocusTrace((request ?? throw new ArgumentNullException(nameof(request))).TraceId));
    [On] public Task Connect(AspireConnect request) => ApplyDecisionAsync(State.ConnectEndpoint((request ?? throw new ArgumentNullException(nameof(request))).BaseUrl ?? request.Value));
    [On] public Task ToggleConnect(AspireToggleConnect request) { ArgumentNullException.ThrowIfNull(request); return Store(State.ToggleConnectBar()); }

    [On]
    public async Task Reload(AspireReload request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Store(await RefreshObservatoryStateAsync(State.Reload(), CancellationToken.None));
    }

    [On]
    public async Task RefreshObservatory(AspireRefreshObservatory request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Store(await RefreshObservatoryStateAsync(State, CancellationToken.None));
    }

    [On]
    public async Task PauseCiRunners(AspirePauseCiRunners request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (OptionalCiRunners() is { } pool)
        {
            try { _ = await pool.Pause(request.Reason); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Debug_ObservatoryReadOptional(Log, "ci-runners.pause", ex); }
        }

        await Store(await RefreshObservatoryStateAsync(State, CancellationToken.None));
    }

    [On]
    public async Task ResumeCiRunners(AspireResumeCiRunners request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (OptionalCiRunners() is { } pool)
        {
            try { _ = await pool.Resume(); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Debug_ObservatoryReadOptional(Log, "ci-runners.resume", ex); }
        }

        await Store(await RefreshObservatoryStateAsync(State, CancellationToken.None));
    }

    [On]
    public async Task UnlockCiRunners(AspireUnlockCiRunners request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (OptionalCiRunners() is { } pool)
        {
            try { _ = await pool.TriggerGuiUnlock(); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Debug_ObservatoryReadOptional(Log, "ci-runners.unlock", ex); }
        }

        await Store(await RefreshObservatoryStateAsync(State, CancellationToken.None));
    }

    [On]
    public async Task RollKernel(AspireRollKernel request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!IsOwnerAuthorized()) { await Store(State with { LastRollKernelStatus = "Denied: roll-kernel requires Owner standing." }); return; }
        var target = string.IsNullOrWhiteSpace(request.Resource) ? ResolveDefaultRollKernelTarget(State.Observatory) : request.Resource.Trim();
        if (OptionalAspire() is not { } aspire) { await Store(State with { LastRollKernelStatus = $"Unavailable: IAspire control plane is not registered for {target}." }); return; }

        try
        {
            var result = await aspire.Execute(target, "roll-kernel");
            var rollStatus = result.Accepted ? $"Rolled {result.Resource}: {result.Message ?? "accepted"}" : $"Refused {result.Resource}: {result.Reason ?? result.Message ?? "rejected"}";
            await Store(await RefreshObservatoryStateAsync(State with { LastRollKernelStatus = rollStatus }, CancellationToken.None));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn_RollKernelFailed(Log, target, ex);
            await Store(State with { LastRollKernelStatus = $"Failed rolling {target}: {ex.Message}" });
        }
    }

    [On]
    public Task OpenExternal(AspireOpenExternal request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Uri.TryCreate(State.CurrentUrl, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            Log.LogInformation("Aspire dashboard external URL requested: {DashboardUrl}", uri.AbsoluteUri);
        }

        return Task.CompletedTask;
    }

    public static (string BaseUrl, bool IsConfigured) ResolveEndpoint(IConfiguration? configuration)
    {
        Func<string, string?> read = configuration is not null ? key => configuration[key] : static key => Environment.GetEnvironmentVariable(key.Replace(":", "__", StringComparison.Ordinal));
        foreach (var key in AspireAppState.EndpointKeys) { if (AspireAppState.TryNormalizeBaseUrl(read(key), out var url)) { return (url!, true); } }
        return (AspireAppState.DefaultBaseUrl, false);
    }

    internal static string ResolveDefaultRollKernelTarget(AspireObservatorySnapshot obs)
    {
        var active = string.IsNullOrWhiteSpace(obs.ActiveReplica) ? "os-a" : obs.ActiveReplica.Trim();
        if (string.IsNullOrWhiteSpace(obs.ReplicaStatus)) { return active; }
        var replicas = obs.ReplicaStatus.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(static e => (e.IndexOf(':') is > 0 and var colon ? e[..colon] : e).Trim())
            .Where(static n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return replicas.FirstOrDefault(r => !string.Equals(r, active, StringComparison.OrdinalIgnoreCase)) ?? (replicas.Length > 0 ? replicas[0] : active);
    }

    private AspireAppState HydrateEndpointFromConfiguration(AspireAppState current)
    {
        if (current.IsConfiguredEndpoint) { return current; }
        var (resolvedUrl, isConfigured) = ResolveEndpoint(Configuration);
        return isConfigured ? current with { BaseUrl = resolvedUrl, IsConfiguredEndpoint = true, Status = $"Aspire Dashboard · {AspireAppState.FormatSectionLabel(current.Section)}" } : current;
    }

    private async Task<AspireAppState> RefreshObservatoryStateAsync(AspireAppState current, CancellationToken ct)
        => current.WithObservatory(await AspireAppObservatoryReader.ReadAsync(this, current.Observatory, Configuration, PinVaultReader, Resonance, Clock, Log, ct));

    internal object? TryGetContextClass(string id) => Context.ClassOf(id);
    internal T GetBrainGrain<T>(NeuronId id) where T : class => Brain.Get<T>(id);
    internal ValueTask<Impulse<TReply>> AskBrainAsync<TReply>(Signal request, CancellationToken ct = default) where TReply : Signal => Brain.AskAsync<TReply>(request, ct);
    internal BrainId TryBrainIdOrDefault() { try { return Id.Brain; } catch (InvalidOperationException) { return new BrainId("owner"); } }
    internal IAspire? OptionalAspire() { try { return Context.ClassOf("aspire") is null ? null : Brain.Get<IAspire>(IAspire.KeyPattern); } catch (Exception ex) when (ex is not OperationCanceledException) { Debug_ObservatoryReadOptional(Log, "IAspire", ex); return null; } }
    internal ICiRunnerPool? OptionalCiRunners() { try { return Context.ClassOf(ICiRunnerPool.ModuleId) is null ? null : Brain.Get<ICiRunnerPool>(ICiRunnerPool.DefaultKey); } catch (Exception ex) when (ex is not OperationCanceledException) { Debug_ObservatoryReadOptional(Log, "ICiRunnerPool", ex); return null; } }
    internal void LogOptionalSourceFailure(ILogger logger, string source, Exception ex) => Debug_ObservatoryReadOptional(logger, source, ex);
    private string SafeScreenLabel() { try { return Id.ToString(); } catch (InvalidOperationException ex) { Debug_NeuronIdUnavailable(Log, ex); return "app.aspire"; } }
    private bool IsOwnerAuthorized() { try { return Context.Caller is { Standing: Standing.Owner }; } catch (InvalidOperationException ex) { Debug_ObservatoryReadOptional(Log, "Caller", ex); return false; } }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Activated AspireApp screen ({Alias}).")] private static partial void Debug_ActivatedScreen(ILogger logger, string alias);
    [LoggerMessage(Level = LogLevel.Debug, Message = "AspireApp neuron ID unavailable during standalone activation.")] private static partial void Debug_NeuronIdUnavailable(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional Sovereign Observatory source '{Source}' unavailable.")] private static partial void Debug_ObservatoryReadOptional(ILogger logger, string source, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed executing roll-kernel against resource '{Resource}'.")] private static partial void Warn_RollKernelFailed(ILogger logger, string resource, Exception exception);
}
