using System.Buffers;
using System.Text.Json;

namespace DigitalBrain;

public sealed record Ask(string Slot, string Operation, JsonElement Arguments, string Key)
{
    public bool Repeatable { get; init; }
    public TimeSpan? Timeout { get; init; }
    public bool KeepAlive { get; init; }
}

public readonly record struct Asks<TContract>(string Slot) where TContract : class
{
    public Ask Call(string operation, string key, JsonElement arguments) => new(Slot, operation, arguments, key);
}

public enum AnswerStatus
{
    Ok,
    Failed,
    Refused,
    Expired,
    Cancelled,
    Unknown,
}

public sealed record Answer(
    string Slot,
    string Operation,
    string Key,
    AnswerStatus Status,
    JsonElement Result,
    string? Error,
    int Remaining,
    string? Detail = null)
{
    public bool Ok => Status == AnswerStatus.Ok;
}

[Signal("unit.answered")]
public sealed record Answered(string Unit, IReadOnlyList<Answer> Answers) : Signal;

[Signal("unit.ask.progressed")]
[EphemeralSignal]
public sealed record AskProgressed(string Unit, string RunId, string Key, string Status, double? Fraction = null) : Signal;

public sealed class AskRun
{
    private static readonly AsyncLocal<AskRun?> Ambient = new();
    private readonly Func<string, double?, CancellationToken, ValueTask> _report;
    private readonly Func<TimeSpan?, CancellationToken, ValueTask<bool>> _renew;

    internal AskRun(
        string runId,
        string unit,
        string key,
        Func<string, double?, CancellationToken, ValueTask> report,
        Func<TimeSpan?, CancellationToken, ValueTask<bool>> renew)
    {
        RunId = runId;
        Unit = unit;
        Key = key;
        _report = report;
        _renew = renew;
    }

    public static AskRun? Current => Ambient.Value;
    public string RunId { get; }
    public string Unit { get; }
    public string Key { get; }

    public static ValueTask Report(string status, double? fraction = null, CancellationToken ct = default) =>
        Ambient.Value is { } run ? run.ReportProgress(status, fraction, ct) : ValueTask.CompletedTask;

    public static ValueTask<bool> Heartbeat(TimeSpan? extension = null, CancellationToken ct = default) =>
        Ambient.Value is { } run ? run.RenewLease(extension, ct) : ValueTask.FromResult(false);

    public ValueTask ReportProgress(string status, double? fraction = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(status);
        return _report(status, ClampFraction(fraction), ct);
    }

    public ValueTask<bool> RenewLease(TimeSpan? extension = null, CancellationToken ct = default) => _renew(extension, ct);

    internal static IDisposable Enter(AskRun run)
    {
        var previous = Ambient.Value;
        Ambient.Value = run;
        return new Scope(previous);
    }

    internal static double? ClampFraction(double? fraction) =>
        fraction is { } value
            ? double.IsNaN(value) || double.IsInfinity(value) ? null : Math.Clamp(value, 0.0, 1.0)
            : null;

    private sealed class Scope(AskRun? previous) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) { Ambient.Value = previous; }
        }
    }
}

public static class AskLimits
{
    public const int MaxAsksPerReaction = 1000;
    public const int Concurrency = 4;
    public const int MaxOpenAsks = 2000;
    public const int MaxAsksPerHour = 2000;
    public const int MaxArgumentsBytes = 16 * 1024;
    public const int MaxResultBytes = 256 * 1024;
    public const int MaxAttempts = 3;
    public const int AnswersPerSignal = 25;
    public const int MaxKeyLength = 128;
    public const int MaxBatchBytes = 1024 * 1024;

    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan MaxTimeout = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan AnswerFlush = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);
    public static readonly TimeSpan ProgressThrottle = TimeSpan.FromMilliseconds(250);
}

public static class AsksExtensions
{
    public static async Task<Answer> Invoke(this IUnit unit, string operation, JsonElement arguments, string? key = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(operation);
        return await unit.Handle(new Ask(string.Empty, operation, arguments, key ?? Guid.NewGuid().ToString("N")), ct).ConfigureAwait(false);
    }

    public static async Task<JsonElement> GetJson(this IUnit unit, string operation, JsonElement arguments, string? key = null, CancellationToken ct = default)
    {
        var answer = await unit.Invoke(operation, arguments, key, ct).ConfigureAwait(false);
        if (!answer.Ok) { throw new InvalidOperationException(answer.Error ?? answer.Detail ?? "GetJson failed"); }
        return answer.Result;
    }

    public static async Task<string> ReadText(this IUnit unit, string operation, JsonElement arguments, string? key = null, CancellationToken ct = default)
    {
        var answer = await unit.Invoke(operation, arguments, key, ct).ConfigureAwait(false);
        if (!answer.Ok) { throw new InvalidOperationException(answer.Error ?? answer.Detail ?? "ReadText failed"); }
        return answer.Result.ValueKind == JsonValueKind.String ? answer.Result.GetString()! : answer.Result.GetRawText();
    }

    public static async Task<Answer> WriteText(this IUnit unit, string operation, string text, string? key = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(text);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("text"u8, text);
            writer.WriteEndObject();
            writer.Flush();
        }
        return await unit.Invoke(operation, JsonElement.Parse(buffer.WrittenSpan), key, ct).ConfigureAwait(false);
    }
}
