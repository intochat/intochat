namespace IntoChat.Testing.Conformance;

public abstract class ConformanceHarness<TSubject> : IAsyncDisposable
{
    protected const int Timeout = 30_000;
    private TSubject? _subject;
    private bool _opened;

    protected abstract Task<TSubject> ConnectSubject(CancellationToken ct);

    protected async Task<(TSubject Subject, CancellationToken Ct)> Open(CancellationToken ct = default)
    {
        if (!_opened)
        {
            _subject = await ConnectSubject(ct);
            _opened = true;
        }

        return (_subject!, ct);
    }

    public virtual async ValueTask DisposeAsync()
    {
        if (_subject is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync();
        }
        else if (_subject is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }
}
