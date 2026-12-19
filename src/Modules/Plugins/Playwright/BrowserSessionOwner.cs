namespace IntoChat.OS.Modules.Microsoft.Playwright;

internal sealed class BrowserSessionOwner(IBrowserSessionProvider provider) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _sync = new();
    private Lease? _lease;
    private bool _disposed;

    internal static void Validate(BrowserAttachment attachment)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        if (attachment.Port is < 1 or > 65535 || attachment.SessionId?.Length != 32 || !attachment.SessionId.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException("A loopback port and 32 hex character session marker are required.", nameof(attachment));
        }
    }

    public Task Attach(BrowserAttachment attachment, CancellationToken ct = default)
    {
        Validate(attachment);
        return Connect(attachment.SessionId, token => provider.AttachAsync(attachment, token), ct);
    }

    public Task Start(string accountId, string sessionId, CancellationToken ct = default)
        => Connect(sessionId, token => provider.StartAsync(accountId, sessionId, token), ct);

    public async Task Detach(string sessionId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Lease? lease;
        lock (_sync)
        {
            lease = _lease;
            if (lease?.Id != sessionId) { return; }
            _lease = null;
        }
        lease.Lifetime.Cancel();
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try { if (lease.Page is { } page) { await page.DisposeAsync().ConfigureAwait(false); } }
        finally { _gate.Release(); }
    }

    public BrowserSession Read()
    {
        lock (_sync)
        {
            var lease = _lease;
            return lease?.Page is { Connected: true } page && !lease.Lifetime.IsCancellationRequested
                ? new(true, lease.Id, page.Url, page.Title, true)
                : new(false, lease?.Id, null, null);
        }
    }

    public Task<BrowserObservation> Navigate(string url, CancellationToken ct = default)
    {
        if (!provider.IsAppPage(url)) { PublicBrowserNetwork.PublicUri(url); }
        return Run((page, token) => page.NavigateAsync(url, token), ct);
    }

    public Task<BrowserObservation> Snapshot(CancellationToken ct = default) => Run((page, token) => page.SnapshotAsync(token), ct);
    public Task<BrowserObservation> Click(string selector, CancellationToken ct = default) => Run((page, token) => page.ClickAsync(selector, token), ct);
    public Task<BrowserObservation> Fill(string selector, string value, CancellationToken ct = default) => Run((page, token) => page.FillAsync(selector, value, token), ct);
    public Task<string> Evaluate(string expression, CancellationToken ct = default) => Run((page, token) => page.EvaluateAsync(expression, token), ct);

    public async ValueTask DisposeAsync()
    {
        Lease? lease;
        lock (_sync) { if (_disposed) { return; } _disposed = true; lease = _lease; _lease = null; }
        lease?.Lifetime.Cancel();
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try { if (lease?.Page is { } page) { await page.DisposeAsync().ConfigureAwait(false); } }
        finally { _gate.Release(); _gate.Dispose(); }
    }

    private async Task Connect(string sessionId, Func<CancellationToken, Task<IBrowserPageSession>> connect, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var (next, previous) = RotateLease(sessionId);
        previous?.Lifetime.Cancel();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, next.Lifetime.Token);
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (previous?.Page is { } old) { await old.DisposeAsync().ConfigureAwait(false); }
            linked.Token.ThrowIfCancellationRequested();
            next.Page = await connect(linked.Token).ConfigureAwait(false);
            linked.Token.ThrowIfCancellationRequested();
        }
        catch { await RollbackLeaseAsync(next).ConfigureAwait(false); throw; }
        finally { _gate.Release(); }
    }

    private (Lease Next, Lease? Previous) RotateLease(string sessionId)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var previous = _lease;
            var next = new Lease(sessionId);
            _lease = next;
            return (next, previous);
        }
    }

    private async Task RollbackLeaseAsync(Lease next)
    {
        next.Lifetime.Cancel();
        if (next.Page is { } page) { await page.DisposeAsync().ConfigureAwait(false); }
        lock (_sync) { if (ReferenceEquals(_lease, next)) { _lease = null; } }
    }

    private async Task<T> Run<T>(Func<IBrowserPageSession, CancellationToken, Task<T>> action, CancellationToken ct)
    {
        Lease? lease;
        lock (_sync) { ObjectDisposedException.ThrowIf(_disposed, this); lease = _lease; }
        if (lease?.Page is not { Connected: true } page) { throw new InvalidOperationException("No visible browser is attached."); }
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, lease.Lifetime.Token);
        return await action(page, linked.Token).ConfigureAwait(false);
    }

    private sealed class Lease(string id)
    {
        public string Id { get; } = id;
        public CancellationTokenSource Lifetime { get; } = new();
        public IBrowserPageSession? Page { get; set; }
    }
}
