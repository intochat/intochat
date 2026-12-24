using System.Text.Json;
using IntoChat.Access;
using IntoChat.Contracts;
using IntoChat.Invocation;
using IntoChat.Kernel;
using IntoChat.Units;
using Orleans;

namespace IntoChat.UI;

[Shareable, NeuronAlias("screen")]
public interface IScreen : IGrainWithStringKey
{
    [Orleans.Concurrency.ReadOnly]
    Task<PublishedView?> Open();

    [Shared, Orleans.Concurrency.ReadOnly]
    Task<PublishedView?> Read(string? alias = null);

    [Orleans.Concurrency.OneWay]
    Task Request(string signal, JsonElement? args = null);

    [Shared]
    Task Dispatch(IntoChat.UI.Command command);

    [Shared, Orleans.Concurrency.ReadOnly]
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
