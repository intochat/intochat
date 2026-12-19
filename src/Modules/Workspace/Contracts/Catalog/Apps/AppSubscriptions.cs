using System.Runtime.CompilerServices;
using DigitalBrain.Signals.Watch;
using IntoChat.OS.Modules.Apps.Signals;

namespace IntoChat.OS.Modules.Apps;

public static class AppSubscriptions
{
    public static IAsyncEnumerable<AppRequested> On(this ISignalWatch brain, IApp app, string operation, CancellationToken cancellationToken = default)
        => On(brain, app, operation, static () => Task.CompletedTask, cancellationToken);

    public static async IAsyncEnumerable<AppRequested> On(this ISignalWatch brain, IApp app, string operation, Func<Task> onSubscribed,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(app);
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        var requests = brain is ISelectiveWatch selective
            ? selective.On<AppRequested>(app, operation, onSubscribed, cancellationToken)
            : brain.On<AppRequested>(app, onSubscribed, cancellationToken);
        await foreach (var request in requests.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            if (string.Equals(request.Operation, operation, StringComparison.Ordinal)) { yield return request; }
            else { SignalDeliveries.Skip(request); }
        }
    }
}
