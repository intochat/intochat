using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Cli;

internal sealed partial class AntigravityStreamPool(
    TimeProvider? clock = null,
    ILogger<AntigravityStreamPool>? logger = null,
    bool enableBackgroundStandby = true) : IAntigravityStreamPool
{
    private const int MaxActiveSessions = 16;
    private const string DefaultStandbyModel = "gemini-4-neon-low";
    private const string DefaultStandbyEffort = "low";
    private static readonly TimeSpan IdleTtl = TimeSpan.FromMinutes(10);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<AntigravityStreamPool>.Instance;
    private readonly ConcurrentDictionary<string, WarmAgyProcess> _sessions = new(StringComparer.Ordinal);
    private readonly Lock _standbyLock = new();
    private WarmAgyProcess? _standbySession;
    private int _standbyReplenishing;
    private bool _disposed;

    public int ActiveSessionCount => _sessions.Count;

    public void PreWarmStandby()
    {
        if (!enableBackgroundStandby || _disposed) { return; }
        QueueStandbyReplenishment(DefaultStandbyModel, DefaultStandbyEffort, workingDirectory: null);
    }

    public async Task<AgentReply> RunTurnAsync(AgentTurn turn, string? conversationId, Action<string>? onDelta = null, CancellationToken ct = default)
    {
        AgentReply? final = null;
        await foreach (var chunk in StreamTurnAsync(turn, conversationId, ct).ConfigureAwait(false))
        {
            if (!string.IsNullOrEmpty(chunk.TextDelta)) { onDelta?.Invoke(chunk.TextDelta); }
            if (chunk.FinalReply is { } reply) { final = reply; }
        }

        return final ?? new AgentReply(string.Empty, conversationId, 1, "Antigravity stream terminated without a result event.", 0);
    }

    public async IAsyncEnumerable<AntigravityStreamChunk> StreamTurnAsync(
        AgentTurn turn,
        string? conversationId,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(turn);
        ObjectDisposedException.ThrowIf(_disposed, this);
        EvictExpiredSessions();

        var normalizedModel = AntigravityAgent.NormalizeModel(turn.Model, turn.Effort) ?? DefaultStandbyModel;
        var normalizedEffort = AntigravityAgent.NormalizeEffortValue(turn.Effort);
        var (key, session, leasedFromPool) = AcquireOrCreateSession(normalizedModel, normalizedEffort, turn.WorkingDirectory, conversationId);

        await session.Gate.WaitAsync(ct).ConfigureAwait(false);
        var keepWarm = false;
        try
        {
            if (!session.EnsureStarted())
            {
                _sessions.TryRemove(key, out _);
                session.Dispose();
                session = new WarmAgyProcess(normalizedModel, normalizedEffort, turn.WorkingDirectory, conversationId, _clock, _logger);
                if (!session.EnsureStarted())
                {
                    yield return new AntigravityStreamChunk(null, new AgentReply(string.Empty, conversationId, 1, "Failed to start persistent agy stream process.", 0));
                    yield break;
                }
            }

            await foreach (var chunk in session.ExecuteTurnStreamAsync(turn.Prompt, turn.TimeoutSeconds, ct).ConfigureAwait(false))
            {
                if (chunk.FinalReply is { Succeeded: true } okReply)
                {
                    keepWarm = true;
                    RegisterSessionUnderConversationKey(key, session, leasedFromPool, okReply.ConversationId);
                }

                yield return chunk;
            }
        }
        finally
        {
            if (!keepWarm)
            {
                _sessions.TryRemove(key, out _);
                session.Dispose();
            }

            session.Gate.Release();
        }
    }

    public Task EvictSessionAsync(string? conversationId)
    {
        if (string.IsNullOrWhiteSpace(conversationId)) { return Task.CompletedTask; }
        foreach (var kv in _sessions.ToArray())
        {
            if (string.Equals(kv.Value.ConversationId, conversationId.Trim(), StringComparison.Ordinal) && _sessions.TryRemove(kv.Key, out var proc))
            {
                proc.Dispose();
            }
        }

        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        _disposed = true;
        lock (_standbyLock)
        {
            _standbySession?.Dispose();
            _standbySession = null;
        }

        foreach (var kv in _sessions.ToArray())
        {
            if (_sessions.TryRemove(kv.Key, out var proc)) { proc.Dispose(); }
        }

        return ValueTask.CompletedTask;
    }

    private (string Key, WarmAgyProcess Session, bool LeasedFromPool) AcquireOrCreateSession(
        string model, string effort, string? workingDirectory, string? conversationId)
    {
        if (!string.IsNullOrWhiteSpace(conversationId))
        {
            var convKey = BuildPoolKey(model, effort, workingDirectory, conversationId.Trim());
            var pooled = _sessions.GetOrAdd(convKey, _ => new WarmAgyProcess(model, effort, workingDirectory, conversationId.Trim(), _clock, _logger));
            return (convKey, pooled, true);
        }

        var claimed = TryClaimStandby(model, effort, workingDirectory);
        if (enableBackgroundStandby)
        {
            QueueStandbyReplenishment(model, effort, workingDirectory);
        }

        var session = claimed ?? new WarmAgyProcess(model, effort, workingDirectory, null, _clock, _logger);
        return ($"ephemeral:{Guid.NewGuid():N}", session, false);
    }

    private WarmAgyProcess? TryClaimStandby(string model, string effort, string? workingDirectory)
    {
        lock (_standbyLock)
        {
            if (_standbySession is null) { return null; }
            var candidate = _standbySession;
            var matches = string.Equals(candidate.Model, model, StringComparison.Ordinal)
                && string.Equals(candidate.Effort, effort, StringComparison.Ordinal)
                && string.Equals(candidate.WorkingDirectory ?? string.Empty, workingDirectory?.Trim() ?? string.Empty, StringComparison.Ordinal);
            if (!matches) { return null; }
            _standbySession = null;
            return candidate;
        }
    }

    private void QueueStandbyReplenishment(string model, string effort, string? workingDirectory)
    {
        if (_disposed || Interlocked.CompareExchange(ref _standbyReplenishing, 1, 0) != 0) { return; }
        _ = Task.Run(() =>
        {
            try
            {
                if (_disposed) { return; }
                lock (_standbyLock)
                {
                    if (_standbySession is not null) { return; }
                }

                var candidate = new WarmAgyProcess(model, effort, workingDirectory, null, _clock, _logger);
                if (!candidate.EnsureStarted() || _disposed)
                {
                    candidate.Dispose();
                    return;
                }

                lock (_standbyLock)
                {
                    if (_standbySession is null && !_disposed)
                    {
                        _standbySession = candidate;
                        return;
                    }
                }

                candidate.Dispose();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogStandbySkipped(_logger, ex);
            }
            finally
            {
                Interlocked.Exchange(ref _standbyReplenishing, 0);
            }
        });
    }

    private void RegisterSessionUnderConversationKey(string currentKey, WarmAgyProcess session, bool leasedFromPool, string? resolvedConversationId)
    {
        if (leasedFromPool || string.IsNullOrWhiteSpace(resolvedConversationId)) { return; }
        TrimOverflowIfNeeded();
        var promotedKey = BuildPoolKey(session.Model, session.Effort, session.WorkingDirectory, resolvedConversationId);
        if (_sessions.TryGetValue(promotedKey, out var existing) && ReferenceEquals(existing, session)) { return; }
        if (!_sessions.TryAdd(promotedKey, session)) { session.Dispose(); }
        _sessions.TryRemove(currentKey, out _);
    }

    private void EvictExpiredSessions()
    {
        var cutoff = _clock.GetUtcNow() - IdleTtl;
        foreach (var kv in _sessions.ToArray())
        {
            if (kv.Value.LastTouchedUtc < cutoff && kv.Value.Gate.CurrentCount > 0 && _sessions.TryRemove(kv.Key, out var stale))
            {
                stale.Dispose();
            }
        }
    }

    private void TrimOverflowIfNeeded()
    {
        if (_sessions.Count < MaxActiveSessions) { return; }
        var victim = _sessions.Where(static kv => kv.Value.Gate.CurrentCount > 0)
            .OrderBy(static kv => kv.Value.LastTouchedUtc)
            .FirstOrDefault();
        if (!string.IsNullOrEmpty(victim.Key) && _sessions.TryRemove(victim.Key, out var proc))
        {
            proc.Dispose();
        }
    }

    private static string BuildPoolKey(string model, string effort, string? cwd, string conversationId)
        => $"{model}|{effort}|{cwd?.Trim() ?? string.Empty}|{conversationId}";

    [LoggerMessage(Level = LogLevel.Debug, Message = "Background agy standby pre-warm skipped.")]
    private static partial void LogStandbySkipped(ILogger logger, Exception ex);
}
