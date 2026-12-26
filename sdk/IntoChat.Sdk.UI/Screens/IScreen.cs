using Orleans.Concurrency;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Kernel;
using Orleans;

namespace IntoChat.Sdk.UI.Screens;

[Shareable, NeuronAlias("screen")]
public interface IScreen : IGrainWithStringKey
{
    [ReadOnly]
    Task<PublishedView?> Open();

    [Shared, ReadOnly]
    Task<PublishedView?> Read(string? alias = null);

    [OneWay]
    Task Request(string signal, JsonElement? args = null);

    [Shared]
    Task Dispatch(IntoChat.Sdk.UI.UIWirePrimitives.Command command);

    [Shared, ReadOnly]
    Task<PublishedView?> ReadChild(string path);
}

public static class ScreenExtensions
{
    public static Task Request<TSignal>(this IScreen screen, TSignal signal) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(signal);
        return screen.Request(SignalAliases.Of(typeof(TSignal)), RuntimeProtocol.SerializeToElement(signal, typeof(TSignal)));
    }

    public static string ChildAddress(NeuronId parent, string key)
    {
        CheckChildKey(key);
        return $"{parent}/{key}";
    }

    internal static void CheckChildKey(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length == 0 || key is "." or ".." || key.Contains('/', StringComparison.Ordinal) || string.IsNullOrWhiteSpace(key))
        {
            throw new ArgumentException($"Child key '{key}' is empty, '.', '..' or contains '/'.", nameof(key));
        }
    }
}
