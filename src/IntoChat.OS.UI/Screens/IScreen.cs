using System.Text.Json;
using IntoChat.OS.Access;
using IntoChat.OS.Components;
using IntoChat.OS.Contracts;
using IntoChat.OS.Invocation;
using IntoChat.OS.Kernel;
using IntoChat.OS.Units;

namespace IntoChat.OS.UI;

[Shareable, Offered, NeuronAlias("screen")]
public interface IScreen
{
    [ReadOnlyCall]
    Task<PublishedView?> Open();

    [Shared, ReadOnlyCall]
    Task<PublishedView?> Read(string? alias = null);

    [OneWayCall]
    Task Request(string signal, JsonElement? args = null);

    [Shared]
    Task Dispatch(IntoChat.OS.UI.Command command);

    [Shared, ReadOnlyCall]
    Task<PublishedView?> ReadChild(string path);
}

public static class ScreenExtensions
{
    public static Task Request<TSignal>(this IScreen screen, TSignal signal) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(signal);
        return screen.Request(SignalAliases.Of(typeof(TSignal)), PooledJson.Encode(signal, typeof(TSignal)));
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
