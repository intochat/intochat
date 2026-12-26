using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.UI.Rules;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.AI.Ino;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host;
using IntoChat.Neurons;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Aspire.Screens;

internal interface IAspireAppGrain : IScreen, IGrainWithStringKey;

[GrainType("app.aspire")]
[Screen("app.aspire", Title = ".NET Aspire", Icon = "activity", Category = "Developer", Launch = AppLaunch.Maximized)]
public sealed partial class AspireApp : Screen<AspireAppState>, IAspireAppGrain
{
    public const string AppName = "aspire";

    private ILogger Log { get; }
    private IConfiguration? Configuration { get; }
    private new TimeProvider Clock { get; }

    internal AspireApp() : this(new InMemoryPersistentState<AspireAppState>(), null, null, null) { }

    internal AspireApp(IConfiguration? configuration, ILogger<AspireApp>? logger = null, TimeProvider? time = null)
        : this(new InMemoryPersistentState<AspireAppState>(), configuration, logger, time)
    {
    }

    [ActivatorUtilitiesConstructor]
    public AspireApp(
        [PersistentState("app-aspire", "brain-state")] IPersistentState<AspireAppState> state,
        IConfiguration? configuration = null, ILogger<AspireApp>? logger = null,
        TimeProvider? time = null)
        : base(state)
    {
        Configuration = configuration;
        Log = (ILogger?)logger ?? NullLogger<AspireApp>.Instance;
        Clock = time ?? TimeProvider.System;
    }

    public new AspireAppState State => base.State;
    public View Render() => Preview(State);
    protected override View Render(AspireAppState state) => new(".NET Aspire", AspireAppView.RenderShell(state, state.LastRejection));

    private async Task<bool> ApplyDecisionAsync(Decision<AspireAppState> decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        if (decision.IsRefused)
        {
            await EmitEphemeral(decision.Rejection).ConfigureAwait(true);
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
        await Store(await RefreshObservatoryStateAsync(State, CancellationToken.None));
    }

    [On]
    public async Task ResumeCiRunners(AspireResumeCiRunners request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Store(await RefreshObservatoryStateAsync(State, CancellationToken.None));
    }

    [On]
    public async Task UnlockCiRunners(AspireUnlockCiRunners request)
    {
        ArgumentNullException.ThrowIfNull(request);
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
        => current.WithObservatory(await AspireAppObservatoryReader.ReadAsync(this, current.Observatory, Configuration, Clock, Log, ct));

    internal object? TryGetContextClass(string id) => this.HasContract(id) ? id : null;
    internal T GetBrainGrain<T>(NeuronId id) where T : class => Services.GetRequiredService<IGrainBrainResolver>().ResolveBrain(Id.Brain).Get<T>(id);
    internal ValueTask<Impulse<TReply>> AskBrainAsync<TReply>(Signal request, CancellationToken ct = default) where TReply : Signal => Services.GetRequiredService<IGrainBrainResolver>().ResolveBrain(Id.Brain).AskAsync<TReply>(request, ct);
    internal BrainId TryBrainIdOrDefault() { try { return Id.Brain; } catch (InvalidOperationException) { return new BrainId("owner"); } }
    internal IAspire? OptionalAspire() { try { return !this.HasContract("aspire") ? null : Services.GetRequiredService<IGrainBrainResolver>().ResolveBrain(Id.Brain).Get<IAspire>(IAspire.KeyPattern); } catch (Exception ex) when (ex is not OperationCanceledException) { Debug_ObservatoryReadOptional(Log, "IAspire", ex); return null; } }
    internal void LogOptionalSourceFailure(ILogger logger, string source, Exception ex) => Debug_ObservatoryReadOptional(logger, source, ex);
    private string SafeScreenLabel() { try { return Id.ToString(); } catch (InvalidOperationException ex) { Debug_NeuronIdUnavailable(Log, ex); return "app.aspire"; } }
    private bool IsOwnerAuthorized() { try { return this.Caller is { Standing: Standing.Owner }; } catch (InvalidOperationException ex) { Debug_ObservatoryReadOptional(Log, "Caller", ex); return false; } }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Activated AspireApp screen ({Alias}).")] private static partial void Debug_ActivatedScreen(ILogger logger, string alias);
    [LoggerMessage(Level = LogLevel.Debug, Message = "AspireApp neuron ID unavailable during standalone activation.")] private static partial void Debug_NeuronIdUnavailable(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional Sovereign Observatory source '{Source}' unavailable.")] private static partial void Debug_ObservatoryReadOptional(ILogger logger, string source, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed executing roll-kernel against resource '{Resource}'.")] private static partial void Warn_RollKernelFailed(ILogger logger, string resource, Exception exception);
}
