using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Software.UI.Internal.Shell.Screens;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Host.Kernel;
using IntoChat.Sdk.Orleans.Runtime;
using IntoChat.Invocation;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Software.UI.Contracts;
using IntoChat.Software.UI.Internal;
using IntoChat.Rules;
using IntoChat.Sdk.Sandbox.Rules;
using IntoChat.Sdk.Sandbox.Host;
using IntoChat.Sdk.Sandbox.Install;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Orleans;
using HostAppRef = IntoChat.Sdk.Sandbox.Primitives.AppRef;
using HostUnitAlias = IntoChat.Sdk.Sandbox.Primitives.UnitAlias;

namespace IntoChat.Software.UI.Internal.Shell.Shared;

internal static partial class AppUiEndpoints
{
    internal sealed record RequestBody(string? Operation, string? Input);
    internal sealed record UiRequestAcceptedResponse(string Id);

    private static void MapScreens(IEndpointRouteBuilder apps)
    {
        apps.MapGet("/{name}/view", (
            string name,
            INeuronProxies brain,
            [FromServices] IEnumerable<IHostedAppTypes> hosted,
            [FromServices] IEnumerable<IScreenTargetResolver> resolvers,
            [FromServices] IEnumerable<IHostedNeuronTypes> hostedNeurons,
            [FromServices] ILoggerFactory loggerFactory,
            CancellationToken ct) => RespondUiAsync(() => ReadViewAsync(
                name, brain, IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId(), ct,
                hosted.FirstOrDefault(), resolvers.FirstOrDefault(), hostedNeurons.FirstOrDefault(), loggerFactory.CreateLogger(typeof(AppUiEndpoints)))));

        apps.MapGet("/{name}/events", (
            HttpContext http,
            string name,
            INeuronProxies brain,
            IGrainFactory grains,
            [FromServices] IEnumerable<IHostedAppTypes> hosted,
            [FromServices] IEnumerable<IScreenTargetResolver> resolvers,
            [FromServices] IEnumerable<IHostedNeuronTypes> hostedNeurons,
            [FromServices] ILoggerFactory loggerFactory,
            CancellationToken ct) => TypedResults.ServerSentEvents(
                StreamScreenEventsAsync(
                    name, childPath: null, brain, grains,
                    IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId(),
                    http.Request.Headers["Last-Event-ID"].ToString(),
                    hosted.FirstOrDefault(), resolvers.FirstOrDefault(), hostedNeurons.FirstOrDefault(),
                    loggerFactory.CreateLogger(typeof(AppUiEndpoints)), ct)));

        apps.MapGet("/{name}/children/{**path}", (HttpContext http, string name, string path, INeuronProxies brain,
            [FromServices] IEnumerable<IHostedAppTypes> hosted, [FromServices] IEnumerable<IScreenTargetResolver> resolvers,
            [FromServices] IEnumerable<IHostedNeuronTypes> hostedNeurons, [FromServices] IEnumerable<IResourceGrantStore> grantStores,
            [FromServices] ILoggerFactory loggerFactory, CancellationToken ct) =>
        {
            if (path.EndsWith("/events", StringComparison.OrdinalIgnoreCase) && path.Length > "/events".Length)
            {
                var childOnly = path[..^"/events".Length];
                return Task.FromResult<IResult>(TypedResults.ServerSentEvents(
                    StreamScreenEventsAsync(
                        name, childPath: childOnly, brain, http.RequestServices.GetRequiredService<IGrainFactory>(),
                        IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId(),
                        http.Request.Headers["Last-Event-ID"].ToString(),
                        hosted.FirstOrDefault(), resolvers.FirstOrDefault(), hostedNeurons.FirstOrDefault(),
                        loggerFactory.CreateLogger(typeof(AppUiEndpoints)), ct)));
            }

            return ReadChild(name, path, brain, IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId(), ct, HttpCaller.Current(http), hosted.FirstOrDefault(),
                loggerFactory.CreateLogger(typeof(AppUiEndpoints)), resolvers.FirstOrDefault(), hostedNeurons.FirstOrDefault(), grantStores.FirstOrDefault());
        });

        apps.MapPost("/{name}/request", (
            string name,
            RequestBody? request,
            INeuronProxies brain,
            [FromServices] IEnumerable<IHostedAppTypes> hosted,
            [FromServices] IEnumerable<IScreenTargetResolver> resolvers,
            [FromServices] IEnumerable<IHostedNeuronTypes> hostedNeurons,
            [FromServices] ILoggerFactory loggerFactory,
            CancellationToken ct) => RespondUiAsync(() => DispatchRequestAsync(
                name, request, brain, hosted.FirstOrDefault(), resolvers.FirstOrDefault(), hostedNeurons.FirstOrDefault(), loggerFactory.CreateLogger(typeof(AppUiEndpoints)), ct)));
    }

    private static async Task<IResult> DispatchRequestAsync(
        string name,
        RequestBody? request,
        INeuronProxies brain,
        IHostedAppTypes? hostedApps,
        IScreenTargetResolver? resolver,
        IHostedNeuronTypes? neurons,
        ILogger log,
        CancellationToken ct)
    {
        var operation = request?.Operation ?? "ask";
        var input = string.IsNullOrWhiteSpace(request?.Input) ? "{}" : request.Input;
        var scope = IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId();
        var location = $"/brains/{scope}/apps/{name}";
        try
        {
            var id = await brain.Get<IApp>(HostAppRef.Of(new BrainId(scope), name).Neuron).Request(operation, input).WaitAsync(ct);
            _ = await ForwardScreenRequest(brain, scope, name, operation, input, hostedApps, resolver, neurons, ct, log);
            return TypedResults.Accepted(location, new UiRequestAcceptedResponse(id.ToString()));
        }
        catch (KeyNotFoundException)
        {
            if (await ForwardScreenRequest(brain, scope, name, operation, input, hostedApps, resolver, neurons, ct, log))
            {
                return TypedResults.Accepted(location, new UiRequestAcceptedResponse(Guid.NewGuid().ToString("N")));
            }
            throw;
        }
        catch (RuleViolationException error) when (error.Rejected.Rules.Contains("apps.exists", StringComparer.Ordinal))
        {
            if (await ForwardScreenRequest(brain, scope, name, operation, input, hostedApps, resolver, neurons, ct, log))
            {
                return TypedResults.Accepted(location, new UiRequestAcceptedResponse(Guid.NewGuid().ToString("N")));
            }
            throw;
        }
    }

    internal static JsonElement? BuildScreenRequestArgs(string name, string operation, string? input, ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(input)) { return null; }
        var scalar = TryParseInputElement(input, logger, out var objectElement);
        if (objectElement is { } obj) { return obj; }
        if (scalar is null) { return null; }

        var op = operation.Contains('.', StringComparison.Ordinal) ? operation[(operation.IndexOf('.', StringComparison.Ordinal) + 1)..] : operation;
        var field = (name.ToLowerInvariant(), op.ToLowerInvariant()) switch
        {
            ("settings", "open" or "navigate") => "section",
            _ => "input",
        };
        var map = field == "input"
            ? new Dictionary<string, string> { ["input"] = scalar }
            : new Dictionary<string, string> { ["input"] = scalar, [field] = scalar };
        return JsonSerializer.SerializeToElement(map, UiShellJsonContext.Default.DictionaryStringString);
    }

    private static string? TryParseInputElement(string input, ILogger? logger, out JsonElement? objectElement)
    {
        objectElement = null;
        try
        {
            using var doc = JsonDocument.Parse(input);
            if (doc.RootElement.ValueKind == JsonValueKind.Object) { objectElement = doc.RootElement.Clone(); return null; }
            if (doc.RootElement.ValueKind == JsonValueKind.Null) { return null; }
            if (doc.RootElement.ValueKind == JsonValueKind.String) { return doc.RootElement.GetString() ?? string.Empty; }
        }
        catch (JsonException error)
        {
            if (logger is not null) { WarnScreenInputNotJson(logger, error); }
        }
        return input;
    }

    internal static async Task<IResult> ReadViewAsync(
        string name,
        INeuronProxies brain,
        string scope,
        CancellationToken ct,
        IHostedAppTypes? hosted = null,
        IScreenTargetResolver? resolver = null,
        IHostedNeuronTypes? hostedNeurons = null,
        ILogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var trimmed = name.Trim();
        var brainId = new BrainId(scope);
        var resolved = await ScreenViewResolver.ResolveAsync(brainId, trimmed, resolver, hosted, ct, hostedNeurons).ConfigureAwait(false);
        if (resolved is { Kind: ScreenResolutionKind.NotLoaded }) { throw new KeyNotFoundException($"No live view is published for '{name}' in brain '{scope}'."); }
        if (await TryReadResolvedViewAsync(brain, brainId, trimmed, resolved, hostedNeurons, logger, ct).ConfigureAwait(false) is { } view) { return view; }
        if (await TryReadFallbackViewAsync(brain, brainId, trimmed, resolved, resolver, logger, ct).ConfigureAwait(false) is { } fallback) { return fallback; }
        throw new KeyNotFoundException($"No live view is published for '{name}' in brain '{scope}'.");
    }

    private static async Task<IResult?> TryReadResolvedViewAsync(INeuronProxies brain, BrainId brainId, string trimmed, ResolvedScreen? resolved, IHostedNeuronTypes? hostedNeurons, ILogger? logger, CancellationToken ct)
    {
        if (resolved is { Kind: ScreenResolutionKind.Unit })
        {
            var unitView = await ScreenViewResolver.ReadUnitViewAsync(brain, brainId, trimmed, logger, ct).ConfigureAwait(false);
            return unitView is null ? null : OkJson(ChildKeys.Hide(unitView), UiShellJsonContext.Default.PublishedView);
        }
        if (resolved is { Kind: ScreenResolutionKind.Screen, ScreenId: { } screenId })
        {
            var (pub, failure) = await ScreenViewResolver.TryReadScreenOutcomeAsync(brain, screenId, logger, "Screen view could not be read.", ct, hostedNeurons).ConfigureAwait(false);
            if (pub is not null) { return OkJson(ChildKeys.Screen(pub), UiShellJsonContext.Default.PublishedView); }
            return failure is not null
                ? ErrorJson(StatusCodes.Status500InternalServerError, failure.Message, "ScreenRenderFailed")
                : null;
        }
        if (resolved is { Kind: ScreenResolutionKind.View, ScreenId: { } viewId })
        {
            var direct = await TryReadDirectViewAsync(brain, viewId, logger, ct).ConfigureAwait(false);
            return direct is null ? null : OkJson(ChildKeys.Hide(direct), UiShellJsonContext.Default.PublishedView);
        }
        return null;
    }

    private static async Task<IResult?> TryReadFallbackViewAsync(INeuronProxies brain, BrainId brainId, string trimmed, ResolvedScreen? resolved, IScreenTargetResolver? resolver, ILogger? logger, CancellationToken ct)
    {
        if ((resolver is null || resolved is not { Kind: ScreenResolutionKind.Screen, IsAgentApp: false }) && HostUnitAlias.TryParse(trimmed, out _))
        {
            var unitFallback = await ScreenViewResolver.TryReadUnitReaderAsync(brain, brainId, trimmed, logger, "Unit view fallback could not be read.", ct).ConfigureAwait(false);
            if (unitFallback is not null) { return OkJson(ChildKeys.Hide(unitFallback), UiShellJsonContext.Default.PublishedView); }
        }
        if (HostAppRef.TryOf(brainId, trimmed, out var appRef))
        {
            var fallbackView = await TryReadDirectViewAsync(brain, appRef.ViewKey, logger, ct).ConfigureAwait(false);
            if (fallbackView is not null) { return OkJson(ChildKeys.Hide(fallbackView), UiShellJsonContext.Default.PublishedView); }
        }
        return null;
    }

    private static async Task<PublishedView?> TryReadDirectViewAsync(INeuronProxies brain, NeuronId viewId, ILogger? logger, CancellationToken ct)
    {
        try { return await brain.Get<IView>(viewId).Read().WaitAsync(ct).ConfigureAwait(false); }
        catch (Exception error) when (error is InvalidOperationException or BindingException or ArgumentException)
        {
            if (logger is not null) { WarnIViewLookup(logger, error); }
            return null;
        }
    }

    private static async Task<PublishedView?> TryReadDirectViewAsync(INeuronProxies brain, string viewKey, ILogger? logger, CancellationToken ct)
    {
        try { return await brain.Get<IView>(PlainNeuronContracts.IdOf(typeof(IView), viewKey)).Read().WaitAsync(ct).ConfigureAwait(false); }
        catch (Exception error) when (error is InvalidOperationException or BindingException or ArgumentException)
        {
            if (logger is not null) { WarnIViewLookup(logger, error); }
            return null;
        }
    }

    internal static async Task<bool> ForwardScreenRequest(
        INeuronProxies brain, string scope, string name, string operation, string input,
        IHostedAppTypes? hosted, IScreenTargetResolver? resolver, IHostedNeuronTypes? hostedNeurons,
        CancellationToken ct, ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Contains('/')) { return false; }
        var args = BuildScreenRequestArgs(name, operation, input, logger);
        try
        {
            var resolved = await ScreenViewResolver.ResolveAsync(new BrainId(scope), name.Trim(), resolver, hosted, ct, hostedNeurons).ConfigureAwait(false);
            if (resolved is not { Kind: ScreenResolutionKind.Screen, ScreenId: { } screenId }) { return false; }
            var screen = brain.Get<IScreen>(screenId);
            _ = await screen.Read().WaitAsync(ct).ConfigureAwait(false);
            var signal = operation.Contains('.', StringComparison.Ordinal) ? operation : $"{name}.{operation}";
            await SendScreenSignalAsync(screen, signal, operation, input, args, logger, ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception error) when (error is InvalidOperationException or BindingException or ArgumentException or JsonException)
        {
            if (logger is not null) { WarnScreenRequestForwarding(logger, error); }
            return false;
        }
    }

    private static bool IsParameterlessOpen(string operation, string? input)
        => string.Equals(operation, "open", StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrWhiteSpace(input) || string.Equals(input.Trim(), "{}", StringComparison.Ordinal));

    private static async Task SendScreenSignalAsync(IScreen screen, string signal, string operation, string input, JsonElement? args, ILogger? logger, CancellationToken ct)
    {
        if (!IsParameterlessOpen(operation, input))
        {
            await screen.Request(signal, args).WaitAsync(ct).ConfigureAwait(false);
            return;
        }
        try { await screen.Request(signal, args).WaitAsync(ct).ConfigureAwait(false); }
        catch (Exception error) when (error is InvalidOperationException or BindingException or ArgumentException or JsonException)
        {
            if (logger is not null) { WarnScreenWithoutOpen(logger, error); }
        }
    }

    internal static async IAsyncEnumerable<SseItem<string>> StreamScreenEventsAsync(
        string name,
        string? childPath,
        INeuronProxies brain,
        IGrainFactory grains,
        string scope,
        string? lastEventId,
        IHostedAppTypes? hosted,
        IScreenTargetResolver? resolver,
        IHostedNeuronTypes? hostedNeurons,
        ILogger logger,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var brainId = new BrainId(scope);
        var resolved = await ScreenViewResolver.ResolveAsync(brainId, name.Trim(), resolver, hosted, ct, hostedNeurons);
        if (resolved is not { Kind: ScreenResolutionKind.Screen, ScreenId: { } screenId })
        {
            yield break;
        }

        var screen = brain.Get<IScreen>(screenId);
        PublishedView? initial = string.IsNullOrWhiteSpace(childPath)
            ? await ScreenViewResolver.TryReadScreenAsync(brain, screenId, logger, "Initial screen SSE read failed.", ct, hostedNeurons)
            : await screen.ReadChild(childPath).WaitAsync(ct);

        _ = long.TryParse(lastEventId, out var lastGen);
        if (initial is not null && initial.Generation != lastGen)
        {
            yield return new SseItem<string>(
                JsonSerializer.Serialize(ChildKeys.Screen(initial), UiShellJsonContext.Default.PublishedView),
                eventType: "view")
            {
                EventId = initial.Generation.ToString(),
            };
        }

        var channel = Channel.CreateBounded<PublishedView>(new BoundedChannelOptions(8)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });

        var observer = new ScreenViewChannelObserver(channel.Writer);
        var observerRef = grains.CreateObjectReference<IScreenViewObserver>(observer);
        if (string.IsNullOrWhiteSpace(childPath))
        {
            await screen.SubscribeView(observerRef).WaitAsync(ct);
        }
        else
        {
            await screen.SubscribeChildView(childPath, observerRef).WaitAsync(ct);
        }

        using var renewCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var renewTask = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(3));
            try
            {
                while (await timer.WaitForNextTickAsync(renewCts.Token))
                {
                    if (string.IsNullOrWhiteSpace(childPath))
                    {
                        await screen.SubscribeView(observerRef).WaitAsync(renewCts.Token);
                    }
                    else
                    {
                        await screen.SubscribeChildView(childPath, observerRef).WaitAsync(renewCts.Token);
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is not OutOfMemoryException) { WarnScreenRequestForwarding(logger, ex); }
        }, CancellationToken.None);

        try
        {
            await foreach (var pub in channel.Reader.ReadAllAsync(ct))
            {
                yield return new SseItem<string>(
                    JsonSerializer.Serialize(ChildKeys.Screen(pub), UiShellJsonContext.Default.PublishedView),
                    eventType: "view")
                {
                    EventId = pub.Generation.ToString(),
                };
            }
        }
        finally
        {
            await renewCts.CancelAsync();
            channel.Writer.TryComplete();
            try { await renewTask; }
            catch (OperationCanceledException) { }
            try
            {
                if (string.IsNullOrWhiteSpace(childPath))
                {
                    await screen.UnsubscribeView(observerRef);
                }
                else
                {
                    await screen.UnsubscribeChildView(childPath, observerRef);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                WarnScreenRequestForwarding(logger, ex);
            }

            grains.DeleteObjectReference<IScreenViewObserver>(observerRef);
        }
    }

    private sealed class ScreenViewChannelObserver(ChannelWriter<PublishedView> writer) : IScreenViewObserver
    {
        public Task OnViewChanged(PublishedView view)
        {
            _ = writer.TryWrite(view);
            return Task.CompletedTask;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Screen request input is not JSON; forwarding raw scalar.")]
    private static partial void WarnScreenInputNotJson(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "IView lookup was not available for live view lookup.")]
    private static partial void WarnIViewLookup(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "A screen without an open operation was opened by reading it.")]
    private static partial void WarnScreenWithoutOpen(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Screen request forwarding failed.")]
    private static partial void WarnScreenRequestForwarding(ILogger logger, Exception exception);
}
