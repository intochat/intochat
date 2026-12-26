using IntoChat.Software.Marketplace.Runtime.Workspace.Apps;
using IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Screens;
using IntoChat.Sdk.UI.Protocol;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Sandbox.Host;
using IntoChat.Sdk.Sandbox.Install;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Host.Kernel;
using IntoChat.Sdk.Orleans.Runtime;
using IntoChat.Sdk.UI.Host.Protocol.Screens;
using IntoChat.Sdk.UI.Host.Views;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Polly;
using HostAppRef = IntoChat.Sdk.Sandbox.Primitives.AppRef;
using HostSafeRelativePath = IntoChat.Sdk.Storage.SafeRelativePath;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Shared;

internal static partial class AppUiEndpoints
{
    private static readonly ResiliencePipeline ChildReadTransientPipeline = new ResiliencePipelineBuilder
    {
        TimeProvider = TimeProvider.System,
    }
    .AddRetry(new Polly.Retry.RetryStrategyOptions
    {
        MaxRetryAttempts = 1,
        Delay = TimeSpan.FromMilliseconds(50),
        BackoffType = DelayBackoffType.Constant,
        ShouldHandle = new PredicateBuilder().Handle<TimeoutException>(),
    })
    .Build();

    internal sealed record ActRequest(string? Neuron, string? Target, string? Signal, JsonElement? Args = null, string? Value = null);

    internal static async Task<IResult> Act(
        ActRequest input, INeuronProxies brain, string scope, CancellationToken ct, Caller? caller,
        IHostedAppTypes? hosted = null, ILogger? logger = null, IScreenTargetResolver? resolver = null,
        IHostedNeuronTypes? hostedNeurons = null, IResourceGrantStore? grants = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (caller?.For?.Principal is not { Length: > 0 }) { throw new UnauthorizedAccessException("Only a signed-in person acts on a screen."); }
        if (string.IsNullOrWhiteSpace(input.Neuron) || string.IsNullOrWhiteSpace(input.Target) || string.IsNullOrWhiteSpace(input.Signal))
        {
            return ErrorJson(StatusCodes.Status400BadRequest, "An act names its neuron, target and signal.");
        }

        if (!TryPrepareActArgs(input, out var args, out var argsError)) { return argsError!; }
        var (screenId, isAgentApp, resolutionError) = await ResolveActTargetAsync(
            input, scope, caller, hosted, resolver, hostedNeurons, grants, ct);
        if (resolutionError is not null) { return resolutionError; }

        return await DispatchActCommandAsync(brain, screenId, isAgentApp, scope, input, args, logger, ct);
    }

    internal static async Task<IResult> ReadChild(
        string name, string path, INeuronProxies brain, string scope, CancellationToken ct, Caller? caller,
        IHostedAppTypes? hosted = null, ILogger? logger = null, IScreenTargetResolver? resolver = null,
        IHostedNeuronTypes? hostedNeurons = null, IResourceGrantStore? grants = null)
    {
        if (caller?.For?.Principal is not { Length: > 0 }) { throw new UnauthorizedAccessException("Only a signed-in person reads a screen."); }
        if (!BrainId.IsValid(scope)) { throw new UnauthorizedAccessException("The screen belongs to another brain."); }
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\\', StringComparison.Ordinal) || path.StartsWith("./", StringComparison.Ordinal)
            || !HostSafeRelativePath.TryParse(path, out _))
        {
            return ErrorJson(StatusCodes.Status400BadRequest, "A child path is one or more keys separated by '/'.");
        }

        var (screenId, neuron, resolutionError) = await ResolveReadChildTargetAsync(
            name, new BrainId(scope), scope, caller, hosted, resolver, hostedNeurons, grants, ct);
        if (resolutionError is not null) { return resolutionError; }

        return await ExecuteReadChildAsync(brain, screenId, path, neuron, logger, ct);
    }

    private static bool TryPrepareActArgs(ActRequest input, out JsonElement? args, out IResult? errorResult)
    {
        try
        {
            ViewArgs.RequireUnreserved(input.Args, input.Value);
            args = input.Value is null ? input.Args : ViewArgs.WithValue(input.Args, input.Value);
            errorResult = null;
            return true;
        }
        catch (ArgumentException error)
        {
            args = null;
            errorResult = ErrorJson(StatusCodes.Status400BadRequest, error.Message);
            return false;
        }
    }

    private static async Task<(NeuronId ScreenId, bool IsAgentApp, IResult? Error)> ResolveActTargetAsync(
        ActRequest input, string scope, Caller caller, IHostedAppTypes? hosted,
        IScreenTargetResolver? resolver, IHostedNeuronTypes? hostedNeurons, IResourceGrantStore? grants, CancellationToken ct)
    {
        var isOwnScreen = ScreenViewResolver.UnitAlias(scope, input.Neuron!) is not null
            || ScreenViewResolver.ScreenAlias(scope, input.Neuron!) is not null;
        if (!isOwnScreen)
        {
            var guestTarget = TryParseForeignScreenAddress(scope, input.Neuron!, out var targetBrain, out var screenType, out var screenKey)
                ? await ResolveGuestShareableScreenAsync(caller, targetBrain, screenType, screenKey, requireEditor: true, hostedNeurons, ct, grants)
                : throw new UnauthorizedAccessException($"{input.Neuron} is not a screen of this brain.");
            return (guestTarget, false, null);
        }

        var resolved = await ScreenViewResolver.ResolveAsync(new BrainId(scope), input.Neuron!, resolver, hosted, ct, hostedNeurons);
        if (resolved is { Kind: ScreenResolutionKind.Confirmation }) { throw new UnauthorizedAccessException("A confirmation is answered on its own route, not by a command."); }
        if (resolved is { Kind: ScreenResolutionKind.NotLoaded }) { return (default, false, ErrorJson(StatusCodes.Status409Conflict, $"{input.Neuron} is not loaded.", "NotLoaded")); }
        if (resolved?.ScreenId is not { } ownScreenId) { throw new UnauthorizedAccessException($"{input.Neuron} is not a screen of this brain."); }
        return (ownScreenId, resolved.IsAgentApp, null);
    }

    private static async Task<IResult> DispatchActCommandAsync(
        INeuronProxies brain, NeuronId screenId, bool isAgentApp, string scope,
        ActRequest input, JsonElement? args, ILogger? logger, CancellationToken ct)
    {
        var screen = brain.Get<IScreen>(screenId);
        try
        {
            if (isAgentApp)
            {
                var openArgs = JsonSerializer.SerializeToElement(
                    new SpecialistOpenPayload(ScreenViewResolver.NormalizeAppId(scope, input.Neuron!)),
                    WorkspaceJsonContext.Default.SpecialistOpenPayload);
                await screen.Dispatch(new Command(".", "ino.open-specialist", openArgs)).WaitAsync(ct);
            }
            await screen.Dispatch(new Command(input.Target!, input.Signal!, args)).WaitAsync(ct);
            if (string.Equals(screenId.Type, UIVocabulary.ViewType, StringComparison.Ordinal)
                && (string.IsNullOrWhiteSpace(input.Target) || string.Equals(input.Target, ".", StringComparison.Ordinal))
                && screenId.Key.Split('/') is ["apps", var appSlug, ..]
                && HostAppRef.TryOf(new BrainId(scope), appSlug, out var appRef))
            {
                await AppSignalDispatchBarrier.WaitPendingAsync(appRef.Key).WaitAsync(ct);
            }
            return OkJson(new ActDeliveredResponse(true), WorkspaceJsonContext.Default.ActDeliveredResponse);
        }
        catch (ActivationRefusedException refused) { return ErrorJson(StatusCodes.Status409Conflict, $"{input.Target} of {input.Neuron} refused the command.", refused.Reason); }
        catch (Exception error) when (error is not OperationCanceledException and not UnauthorizedAccessException)
        {
            if (logger is not null) { LogActFailed(logger, error, SanitizeLogValue(input.Signal), SanitizeLogValue(input.Target), SanitizeLogValue(input.Neuron)); }
            return ErrorJson(StatusCodes.Status422UnprocessableEntity, error.Message, "HandlerFailed");
        }
    }

    private static async Task<(NeuronId ScreenId, string Neuron, IResult? Error)> ResolveReadChildTargetAsync(
        string name, BrainId brainId, string scope, Caller caller, IHostedAppTypes? hosted,
        IScreenTargetResolver? resolver, IHostedNeuronTypes? hostedNeurons, IResourceGrantStore? grants, CancellationToken ct)
    {
        if (caller.Brain != brainId)
        {
            var guestId = await ResolveGuestShareableScreenAsync(caller, brainId, name, "default", requireEditor: false, hostedNeurons, ct, grants);
            return (guestId, guestId.ToString(), null);
        }
        if (!HostAppRef.TryOf(brainId, name, out var appRef) || !ScreenViewResolver.OwnsUi(scope, appRef.ViewKey))
        {
            throw new UnauthorizedAccessException($"{name} is not a screen of this brain.");
        }

        var neuron = appRef.Key;
        var alias = ScreenViewResolver.ScreenAlias(scope, neuron) ?? throw new UnauthorizedAccessException($"{neuron} is not a screen of this brain.");
        var resolved = await ScreenViewResolver.ResolveAsync(brainId, neuron, resolver, hosted, ct, hostedNeurons);
        if (resolved is { Kind: ScreenResolutionKind.Screen, ScreenId: { } resolvedId }) { return (resolvedId, neuron, null); }
        if (resolved is { Kind: ScreenResolutionKind.NotLoaded } || (ScreenViewResolver.AppOf(scope, neuron) is { } appKey && !(hosted?.IsHostLoaded(appKey) ?? true)))
        {
            return (default, neuron, ErrorJson(StatusCodes.Status409Conflict, $"{neuron} is not loaded.", "NotLoaded"));
        }
        return (new NeuronId(brainId, alias, "default"), neuron, null);
    }

    private static async Task<IResult> ExecuteReadChildAsync(
        INeuronProxies brain, NeuronId screenId, string path, string neuron, ILogger? logger, CancellationToken ct)
    {
        try
        {
            var view = await ChildReadTransientPipeline.ExecuteAsync(
                async token => await brain.Get<IScreen>(screenId).ReadChild(path).WaitAsync(token), ct);
            return OkJson(ChildKeys.Screen(view), WorkspaceJsonContext.Default.PublishedView);
        }
        catch (ActivationRefusedException refused) when (refused.Reason == ActivationRefusedException.UnknownChild)
        {
            return ErrorJson(StatusCodes.Status404NotFound, $"{neuron} shows no child '{path}'.", refused.Reason);
        }
        catch (ActivationRefusedException refused) { return ErrorJson(StatusCodes.Status409Conflict, $"{path} of {neuron} refused the read.", refused.Reason); }
        catch (Exception error) when (error is TimeoutException)
        {
            if (logger is not null) { LogChildTransientFailure(logger, error, path, neuron); }
            return ErrorJson(StatusCodes.Status503ServiceUnavailable, "The component is temporarily unavailable. Refresh before retrying.", "TransientUnavailable");
        }
        catch (Exception error) when (error is not OperationCanceledException and not UnauthorizedAccessException)
        {
            if (logger is not null) { LogChildReadFailed(logger, error, path, neuron); }
            return ErrorJson(StatusCodes.Status422UnprocessableEntity, error.Message, "HandlerFailed");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Act {Signal} on {Target} of {Neuron} failed.")]
    private static partial void LogActFailed(ILogger logger, Exception error, string signal, string target, string neuron);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Transient failure reading child {Path} of {Neuron}.")]
    private static partial void LogChildTransientFailure(ILogger logger, Exception error, string path, string neuron);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading child {Path} of {Neuron} failed.")]
    private static partial void LogChildReadFailed(ILogger logger, Exception error, string path, string neuron);
}
