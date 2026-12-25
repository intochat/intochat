using IntoChat.Browser.Contracts;
using Orleans;

namespace IntoChat.Browser.Runtime.Web;

[GrainType("browser.skydive")]
public sealed class SkyDiveSessionNeuron(TimeProvider? timeProvider = null) : Grain, ISkyDiveSession
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private SkyDiveState _state = new("about:blank", 0, 0, false, false, null, (timeProvider ?? TimeProvider.System).GetUtcNow());

    public Task<SkyDiveState> GetState(CancellationToken ct = default)
        => Task.FromResult(_state);

    public Task<SkyDiveState> Navigate(string url, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        _state = _state with { CurrentUrl = url.Trim(), UpdatedAtUtc = _time.GetUtcNow() };
        return Task.FromResult(_state);
    }

    public Task<SkyDiveState> MoveCursor(double x, double y, CancellationToken ct = default)
    {
        if (_state.BargeInActive || _state.IsPaused)
        {
            return Task.FromResult(_state);
        }

        _state = _state with { CursorX = x, CursorY = y, UpdatedAtUtc = _time.GetUtcNow() };
        return Task.FromResult(_state);
    }

    public Task<SkyDiveState> ProposeAction(string actionKind, string target, string reason, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actionKind);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        var now = _time.GetUtcNow();
        var proposal = new SkyDiveActionProposal(
            $"prop-{now.ToUnixTimeMilliseconds()}",
            actionKind.Trim(),
            target.Trim(),
            reason ?? string.Empty,
            now,
            Approved: false,
            Rejected: false);
        _state = _state with { IsPaused = true, PendingProposal = proposal, UpdatedAtUtc = now };
        return Task.FromResult(_state);
    }

    public Task<SkyDiveState> ApproveProposal(string proposalId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(proposalId);
        if (_state.BargeInActive || _state.PendingProposal is null || !string.Equals(_state.PendingProposal.ProposalId, proposalId, StringComparison.Ordinal))
        {
            return Task.FromResult(_state);
        }

        var approved = _state.PendingProposal with { Approved = true, Rejected = false };
        _state = _state with { IsPaused = false, PendingProposal = approved, UpdatedAtUtc = _time.GetUtcNow() };
        return Task.FromResult(_state);
    }

    public Task<SkyDiveState> RejectProposal(string proposalId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(proposalId);
        if (_state.PendingProposal is null || !string.Equals(_state.PendingProposal.ProposalId, proposalId, StringComparison.Ordinal))
        {
            return Task.FromResult(_state);
        }

        var rejected = _state.PendingProposal with { Approved = false, Rejected = true };
        _state = _state with { IsPaused = true, PendingProposal = rejected, UpdatedAtUtc = _time.GetUtcNow() };
        return Task.FromResult(_state);
    }

    public Task<SkyDiveState> BargeIn(CancellationToken ct = default)
    {
        var pending = _state.PendingProposal is { Approved: false } p
            ? p with { Rejected = true }
            : _state.PendingProposal;
        _state = _state with
        {
            IsPaused = true,
            BargeInActive = true,
            PendingProposal = pending,
            UpdatedAtUtc = _time.GetUtcNow(),
        };
        return Task.FromResult(_state);
    }

    public Task<SkyDiveState> Resume(CancellationToken ct = default)
    {
        var hasUnapproved = _state.PendingProposal is { Approved: false, Rejected: false };
        _state = _state with
        {
            BargeInActive = false,
            IsPaused = hasUnapproved,
            UpdatedAtUtc = _time.GetUtcNow(),
        };
        return Task.FromResult(_state);
    }
}
