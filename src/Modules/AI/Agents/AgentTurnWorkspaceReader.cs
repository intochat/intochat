using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.Flutter.Workspace;
using IntoChat.OS.Modules.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans;

namespace IntoChat.OS.Modules.AI.Agents;

internal static partial class AgentTurnWorkspaceReader
{
    public static async Task<bool> IsNativeWebSearchEnabledAsync(
        NeuronSurface restricted, EdgeAuthority? edge, string conversation, ILogger logger, CancellationToken ct)
    {
        var brain = edge?.Current?.Brain.Value ?? BrainKey.BrainOf(conversation);
        var key = string.IsNullOrWhiteSpace(brain) ? "{brain}/" + IWebSearch.DefaultKey : brain + "/" + IWebSearch.DefaultKey;
        try
        {
            var raw = await restricted.Call(typeof(IWebSearch).FullName!, key, nameof(IWebSearch.Provider), "{}", ct).ConfigureAwait(false);
            return raw is { } v && v.ValueKind switch
            {
                JsonValueKind.Number when v.TryGetInt32(out var code) => code == (int)SearchProvider.Native,
                JsonValueKind.String => Enum.TryParse<SearchProvider>(v.GetString(), ignoreCase: true, out var parsed) && parsed == SearchProvider.Native,
                _ => false,
            };
        }
        catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            LogWebSearchProviderReadFailed(logger, error);
            return false;
        }
    }

    public static async Task<List<ContextEntry>> ReadContextsAsync(
        IServiceProvider services,
        string[] keys,
        string brain,
        Func<string, CancellationToken, Task<ContextSnapshot>>? readContext,
        ILogger logger,
        CancellationToken ct)
    {
        if (keys.Length == 0) { return []; }
        var hasGrainFactory = services.GetService<IGrainFactory>() is not null;
        var proxies = services.GetService<INeuronProxies>();
        var results = await Task.WhenAll(keys.Select(k => ReadOneContextAsync(services, proxies, hasGrainFactory, AbsoluteKey(brain, k), brain, readContext, logger, ct))).ConfigureAwait(false);
        return [.. results.SelectMany(static e => e)];
    }

    public static async Task<IReadOnlyList<string>> ReadOpenAppsAsync(
        INeuronProxies proxies,
        string brainId,
        Func<string, CancellationToken, Task<IReadOnlyList<string>>>? readOpenApps,
        ILogger logger,
        CancellationToken ct)
    {
        try
        {
            if (readOpenApps is not null) { return await readOpenApps(brainId, ct).ConfigureAwait(false); }
            if (string.IsNullOrWhiteSpace(brainId)) { return []; }
            var workspace = await proxies.Get<IWorkspace>(new NeuronId(new BrainId(brainId), IWorkspace.Type, "main")).Read().WaitAsync(ct).ConfigureAwait(false);
            return ToolPolicy.OpenAppsFromWorkspace(workspace);
        }
        catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            LogOpenWorkspaceAppsReadFailed(logger, error);
            return [];
        }
    }

    private static async Task<IEnumerable<ContextEntry>> ReadOneContextAsync(
        IServiceProvider services,
        INeuronProxies? proxies,
        bool hasGrainFactory,
        string key,
        string brain,
        Func<string, CancellationToken, Task<ContextSnapshot>>? readContext,
        ILogger logger,
        CancellationToken ct)
    {
        try
        {
            ContextSnapshot snapshot = readContext is not null
                ? await readContext(key, ct).ConfigureAwait(false)
                : hasGrainFactory || proxies is null
                    ? await SiloNeurons.Get<IAgentContext>(services, key).Read().WaitAsync(ct).ConfigureAwait(false)
                    : await proxies.Get<IAgentContext>(ParseContextId(key, brain)).Read().WaitAsync(ct).ConfigureAwait(false);
            return snapshot.Entries;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogContextReadFailed(logger, error, key);
            return [];
        }
    }

    private static NeuronId ParseContextId(string key, string brain)
    {
        var keyBrain = BrainKey.BrainOf(key);
        var effectiveBrain = !string.IsNullOrWhiteSpace(keyBrain) ? keyBrain : brain;
        var relative = key.StartsWith(effectiveBrain + "/", StringComparison.Ordinal) ? key[(effectiveBrain.Length + 1)..] : key;
        return new NeuronId(new BrainId(effectiveBrain), "agent-context", relative);
    }

    private static string AbsoluteKey(string brain, string key)
        => string.IsNullOrWhiteSpace(brain) || key.StartsWith(brain + "/", StringComparison.Ordinal) ? key : brain + "/" + key.TrimStart('/');

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: reading IWebSearch.Provider for native search decision")]
    private static partial void LogWebSearchProviderReadFailed(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Context {Context} could not be read; the turn continues without it.")]
    private static partial void LogContextReadFailed(ILogger logger, Exception error, string context);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: reading open workspace apps for scoped component operations")]
    private static partial void LogOpenWorkspaceAppsReadFailed(ILogger logger, Exception error);
}
