using System.Text.Json;
using IntoChat.Access;
using IntoChat.Contracts;
using IntoChat.Invocation;
using IntoChat.Kernel;
using Orleans;
using Orleans.Concurrency;

namespace IntoChat.Sdk.UI.Screens;

public interface IScreenViewObserver : IGrainObserver
{
    [OneWay]
    Task OnViewChanged(PublishedView view);
}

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
    Task Dispatch(Command command);

    [Shared, ReadOnly]
    Task<PublishedView?> ReadChild(string path);

    [Shared, AlwaysInterleave]
    Task SubscribeView(IScreenViewObserver observer);

    [Shared, AlwaysInterleave]
    Task UnsubscribeView(IScreenViewObserver observer);

    [Shared, AlwaysInterleave]
    Task SubscribeChildView(string path, IScreenViewObserver observer);

    [Shared, AlwaysInterleave]
    Task UnsubscribeChildView(string path, IScreenViewObserver observer);
}

public static class ScreenExtensions
{
    public static Task Request<TSignal>(this IScreen screen, TSignal signal) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(signal);
        return screen.Request(SignalAliases.Of(typeof(TSignal)), RuntimeProtocol.SerializeToElement(signal, typeof(TSignal)));
    }

    internal static string ChildAddress(NeuronId parent, string key)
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
