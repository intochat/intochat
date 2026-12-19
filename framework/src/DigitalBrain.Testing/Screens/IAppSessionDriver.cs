using DigitalBrain.Units;

namespace DigitalBrain.Testing;

public interface IAppSessionDriver : IAsyncDisposable
{
    Task<PublishedView> ReadViewAsync(CancellationToken ct = default);

    Task<PublishedView> ClickAsync(string key, CancellationToken ct = default);

    Task<PublishedView> TypeAsync(string key, string text, CancellationToken ct = default);

    Task<PublishedView> SendAsync<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal;

    Task WaitForIdleAsync(CancellationToken ct = default);
}
