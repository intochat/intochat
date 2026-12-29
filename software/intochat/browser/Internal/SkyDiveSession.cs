using IntoChat.Sdk.Storage.Cas;
using IntoChat.Software.Browser.Contracts;
using Orleans.Runtime;

namespace IntoChat.Software.Browser.Internal;

internal interface IBrowserAutomationDriver
{
    Task<byte[]> NavigateAndCaptureAsync(string sessionId, string url, CancellationToken ct = default);
}

internal sealed class NoOpBrowserAutomationDriver : IBrowserAutomationDriver
{
    private static readonly byte[] MinimalPng =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
        0x89, 0x00, 0x00, 0x00, 0x0A, 0x49, 0x44, 0x41,
        0x54, 0x78, 0x9C, 0x63, 0x00, 0x01, 0x00, 0x00,
        0x05, 0x00, 0x01, 0x0D, 0x0A, 0x2D, 0xB4, 0x00,
        0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE,
        0x42, 0x60, 0x82,
    ];

    public Task<byte[]> NavigateAndCaptureAsync(string sessionId, string url, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<byte[]>([.. MinimalPng]);
    }
}

[GrainType(ISkyDiveSession.TypeName)]
internal sealed class SkyDiveSession(
    [PersistentState("skydive-session", "brain-state")] IPersistentState<SkyDiveState> state,
    IBrowserAutomationDriver driver,
    IFastCdcInformationStore casStore,
    TimeProvider clock)
    : Neuron<SkyDiveState>(state), ISkyDiveSession
{
    private CancellationTokenSource? _activeTurnCts;

    public async Task<SkyDiveState> NavigateAsync(string url, CancellationToken ct = default)
    {
        var uri = PublicInternetGuard.EnsureAllowed(url);
        _activeTurnCts?.Dispose();
        _activeTurnCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var png = await driver.NavigateAndCaptureAsync(Id.Key, uri.AbsoluteUri, _activeTurnCts.Token);
        var put = await casStore.PutAsync(png, "image/png", ct);
        var next = State with
        {
            CurrentUrl = uri.AbsoluteUri,
            LastScreenshotCid = put.Manifest.RootCid.Value,
            BargeInActive = false,
            UpdatedAtUtc = clock.GetUtcNow(),
        };
        await Store(next);
        return next;
    }

    public async Task<SkyDiveState> ProposeActionAsync(string actionKind, string target, string reason, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actionKind);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        var now = clock.GetUtcNow();
        var proposal = new SkyDiveActionProposal($"prop-{now.ToUnixTimeMilliseconds()}", actionKind, target, reason, now);
        var next = State with
        {
            IsPaused = true,
            PendingProposal = proposal,
            UpdatedAtUtc = now,
        };
        await Store(next);
        return next;
    }

    public async Task<SkyDiveState> ApproveProposalAsync(string proposalId, CancellationToken ct = default)
    {
        if (State.PendingProposal is not { } pending || !string.Equals(pending.Id, proposalId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"No pending proposal '{proposalId}'.");
        }

        var next = State with
        {
            IsPaused = false,
            PendingProposal = pending with { Approved = true },
            UpdatedAtUtc = clock.GetUtcNow(),
        };
        await Store(next);
        return next;
    }

    public async Task<SkyDiveState> BargeInAsync(CancellationToken ct = default)
    {
        _activeTurnCts?.Cancel();
        var pending = State.PendingProposal is { Approved: false } p ? p with { Rejected = true } : State.PendingProposal;
        var next = State with
        {
            IsPaused = true,
            BargeInActive = true,
            PendingProposal = pending,
            UpdatedAtUtc = clock.GetUtcNow(),
        };
        await Store(next);
        return next;
    }

    public async Task<SkyDiveState> MoveCursorAsync(double x, double y, CancellationToken ct = default)
    {
        if (State.BargeInActive)
        {
            return State;
        }

        var next = State with { CursorX = x, CursorY = y, UpdatedAtUtc = clock.GetUtcNow() };
        await Store(next);
        return next;
    }

    public Task<SkyDiveState> ReadStateAsync(CancellationToken ct = default)
        => Task.FromResult(State);
}
