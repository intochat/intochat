using System.Text.Json;
using IntoChat.UI;
using IntoChat.Units;

namespace IntoChat.Testing;

public sealed class AppSession : IAsyncDisposable
{
    private readonly IScreen _screen;

    public AppSession(IScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        _screen = screen;
    }

    public PublishedView? LastView { get; private set; }

    public PublishedView CurrentView => LastView ?? throw new InvalidOperationException("No view has been opened yet.");

    public static Task<AppSession> OpenAsync<TScreen>(TestHost os, string key = "default", BrainId? brain = null, CancellationToken ct = default)
        where TScreen : class, IScreen
    {
        ArgumentNullException.ThrowIfNull(os);
        var targetBrain = brain is { } b ? os.ForBrain(b) : os.Brain;
        var neuronType = typeof(TScreen).GetCustomAttributes(typeof(IntoChat.Neurons.NeuronAttribute), inherit: false)
            .OfType<IntoChat.Neurons.NeuronAttribute>()
            .FirstOrDefault()?.Type
            ?? typeof(TScreen).GetCustomAttributes(typeof(IntoChat.UI.ScreenAttribute), inherit: false)
                .OfType<IntoChat.UI.ScreenAttribute>()
                .FirstOrDefault()?.Alias
            ?? throw new InvalidOperationException($"{typeof(TScreen).Name} does not declare [Neuron] or [Screen].");
        var session = new AppSession(targetBrain.Get<IScreen>(new NeuronId(targetBrain.Id, neuronType, key)));
        return OpenInternalAsync(session, ct);
    }

    private static async Task<AppSession> OpenInternalAsync(AppSession session, CancellationToken ct)
    {
        _ = await session.OpenAsync(ct);
        return session;
    }

    public async Task<PublishedView?> OpenAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        LastView = await _screen.Open();
        return LastView;
    }

    public async Task<PublishedView?> RefreshAsync(string? alias = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        LastView = await _screen.Read(alias);
        return LastView;
    }

    public async Task<PublishedView?> DispatchAsync(Command command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        ct.ThrowIfCancellationRequested();
        await _screen.Dispatch(command);
        LastView = await _screen.Read();
        return LastView;
    }

    public async Task<PublishedView?> RequestAsync(string signal, JsonElement? args = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signal);
        ct.ThrowIfCancellationRequested();
        await _screen.Request(signal, args);
        LastView = await _screen.Read();
        return LastView;
    }

    public async Task<PublishedView> Refresh(CancellationToken ct = default)
        => await RefreshAsync(ct: ct) ?? throw new InvalidOperationException("Screen returned no view.");

    public async Task<PublishedView?> Send<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(signal);
        ct.ThrowIfCancellationRequested();
        await _screen.Request(signal);
        LastView = await _screen.Read();
        return LastView;
    }

    public string ViewJson()
        => LastView is null ? "{}" : JsonSerializer.Serialize(LastView, JsonSerializerOptions.Web);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
