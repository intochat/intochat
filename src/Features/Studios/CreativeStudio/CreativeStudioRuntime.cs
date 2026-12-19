using DigitalBrain;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ArtCraft;
using Microsoft.Extensions.Logging;
using IBrain = DigitalBrain.IBrain;

namespace IntoChat.CreativeStudio;

internal static partial class CreativeStudioRuntime
{
    public static string BuildDocumentAwareWebUrl(ArtCraftAppDescriptor descriptor, string? candidateUrl, string? activeDocument)
    {
        var baseUrl = CreativeStudioModes.ResolveEmbeddedWebUrl(descriptor, candidateUrl);
        if (string.IsNullOrWhiteSpace(activeDocument)
            || string.Equals(activeDocument.Trim(), descriptor.DefaultDocument, StringComparison.OrdinalIgnoreCase)
            || baseUrl.Contains("?doc=", StringComparison.OrdinalIgnoreCase)
            || baseUrl.Contains("&doc=", StringComparison.OrdinalIgnoreCase))
        {
            return baseUrl;
        }

        var separator = baseUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        return $"{baseUrl}{separator}doc={Uri.EscapeDataString(activeDocument.Trim())}";
    }

    public static async Task<WasmBundleStatus> ResolveBundleStatusAsync(
        ArtCraftAppDescriptor descriptor,
        IArtCraftWebBundleStore? bundleStore,
        CancellationToken ct = default)
    {
        var local = ArtCraftWasmBundleManager.GetBundleStatus(descriptor);
        if (local == WasmBundleStatus.Cached || bundleStore is null)
        {
            return local;
        }

        return await bundleStore.ReadIndexHtmlAsync(descriptor, ct) is not null
            ? WasmBundleStatus.Cached
            : local;
    }

    public static T? OptionalNeuron<T>(INeuronContext context, IBrain brain, string key, ILogger logger)
        where T : class
    {
        try
        {
            var type = DefaultNeuronTypeAttribute.Of(typeof(T));
            return type is not null && context.ClassOf(type) is not null ? brain.Get<T>(key) : null;
        }
        catch (InvalidOperationException error)
        {
            LogOptionalNeuronUnavailable(logger, error, typeof(T).Name, key);
            return null;
        }
    }

    public static async Task<string> ResolvePreferredModeAsync(INeuronContext context, IBrain brain, ILogger logger)
    {
        try
        {
            if (OptionalNeuron<IUserSettings>(context, brain, "settings", logger) is { } settings)
            {
                var state = await settings.Read();
                if (!string.IsNullOrWhiteSpace(state.ArtCraftDefaultMode))
                {
                    return CreativeStudioModes.Normalize(state.ArtCraftDefaultMode);
                }
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnFallbackToWasmUi(logger, error);
        }

        return CreativeStudioModes.WasmUiMode;
    }

    public static async Task<(bool Connected, string? McpKey, string? WebUrl)> TryOpenStudioSessionAsync(
        INeuronContext context,
        IBrain brain,
        string studioId,
        string studioTitle,
        ILogger logger)
    {
        var type = DefaultNeuronTypeAttribute.Of(typeof(IArtCraftStudio));
        if (type is null || context.ClassOf(type) is null)
        {
            return (false, null, null);
        }

        try
        {
            var session = await brain.Get<IArtCraftStudio>(IArtCraftStudio.StudioKey).Open(studioId);
            return (true, session.McpKey, session.WebUrl);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnStudioMcpOptional(logger, error, studioTitle);
            return (false, null, null);
        }
    }

    public static async Task<string> ResolveWorkspaceDocumentAsync(
        INeuronContext context,
        IBrain brain,
        ArtCraftAppDescriptor descriptor,
        string doc,
        bool explicitly,
        ILogger logger)
    {
        if (OptionalNeuron<IWorkspaceFiles>(context, brain, WorkspaceFilesDefaults.Key, logger) is not { } files)
        {
            return doc;
        }

        try
        {
            if (await files.Find(doc) is { IsFolder: false } found) { return found.Path; }
            if (explicitly || !string.Equals(doc, descriptor.DefaultDocument, StringComparison.OrdinalIgnoreCase)) { return doc; }
            var match = (await files.List(string.Empty)).FirstOrDefault(file => !file.IsFolder
                && descriptor.SupportedExtensions.Any(ext => file.Name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)));
            return match?.Path ?? doc;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnWorkspaceOptional(logger, error, descriptor.Title);
            return doc;
        }
    }

    public static async Task<CreativeStudioCommandOutcome> ExecuteEngineAsync(
        INeuronContext context, IBrain brain, string studioId, string instructionOrCommand,
        string? explicitParamsJson, string targetDocument, string mode, ILogger logger)
    {
        var descriptor = ArtCraftCatalog.Get(studioId);
        var normalizedMode = CreativeStudioModes.Normalize(mode);
        if (OptionalNeuron<IArtCraftEngine>(context, brain, "apps/artcraft-engine", logger) is not { } engine)
        {
            return BuildErrorOutcome(descriptor, normalizedMode, instructionOrCommand, targetDocument, $"The ArtCraft engine is not available to {descriptor.Title}.");
        }
        try
        {
            var result = await engine.Execute(descriptor.Id, instructionOrCommand, explicitParamsJson, targetDocument, normalizedMode);
            return new CreativeStudioCommandOutcome(descriptor.Id, result.ExecutionMode, result.CommandId, result.CommandTitle,
                result.InputDocument, result.OutputDocument, result.Summary, result.PreviewDataUrl, result.LayersOrTracks, result.IsValidCommand);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnEngineCommandFailed(logger, error, descriptor.Title, instructionOrCommand);
            return BuildErrorOutcome(descriptor, normalizedMode, instructionOrCommand, targetDocument, $"The ArtCraft engine did not run '{instructionOrCommand}': {error.Message}");
        }
    }

    private static CreativeStudioCommandOutcome BuildErrorOutcome(
        ArtCraftAppDescriptor descriptor, string mode, string cmd, string targetDocument, string summary)
        => new(descriptor.Id, mode, cmd, descriptor.Title, targetDocument, string.Empty, summary, string.Empty, [], IsValidCommand: false);

    public static async Task<CreativeStudioAppState> EnsureBundleStateAsync(
        CreativeStudioAppState state,
        string? requestedStudioId,
        IArtCraftWebBundleStore? bundleStore,
        IEgress? egress)
    {
        var targetId = string.IsNullOrWhiteSpace(requestedStudioId) ? state.ActiveStudioId : ArtCraftCatalog.NormalizeAppId(requestedStudioId);
        var descriptor = ArtCraftCatalog.Get(targetId);
        if (bundleStore is not null && await bundleStore.ReadIndexHtmlAsync(descriptor) is not null)
        {
            return state with { BundleStatus = WasmBundleStatus.Cached, IsLoadingBundle = false, LastError = null, Status = $"{descriptor.Title} WASM bundle ready (Cached)." };
        }

        var result = await ArtCraftWasmBundleManager.EnsureInstalledAsync(targetId, egress: egress);
        return state with
        {
            BundleStatus = result.Status,
            IsLoadingBundle = false,
            LastError = result.Installed ? null : (result.Error ?? $"{descriptor.Title} WASM bundle unavailable."),
            Status = result.Installed ? $"{descriptor.Title} WASM bundle ready ({result.Status})." : result.Error ?? $"{descriptor.Title} WASM bundle unavailable.",
        };
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional neuron {Contract} ({Key}) is not registered in this host.")]
    private static partial void LogOptionalNeuronUnavailable(ILogger logger, Exception error, string contract, string key);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Falling back to WASM UI execution mode for ArtCraft studio.")]
    private static partial void WarnFallbackToWasmUi(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "ArtCraft studio MCP endpoint is optional when opening {Studio} in local mode.")]
    private static partial void WarnStudioMcpOptional(ILogger logger, Exception error, string studio);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Workspace storage is optional when previewing {Studio}.")]
    private static partial void WarnWorkspaceOptional(ILogger logger, Exception error, string studio);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The ArtCraft engine did not run {Studio} command {Command}.")]
    private static partial void WarnEngineCommandFailed(ILogger logger, Exception error, string studio, string command);
}
