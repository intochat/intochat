namespace DigitalBrain.Operations;

/// <summary>
/// A narrow, expected edge failure was contained and reported as a fact. Observable at the signal log instead of a
/// log line; the caller keeps its own refusal result. <see cref="Operation"/> names the boundary (for example
/// <c>ino.data.query</c>), <see cref="Code"/> the failure class, and <see cref="Detail"/> the exception message.
/// </summary>
/// <param name="Operation">The boundary that contained the failure.</param>
/// <param name="Code">The failure class, a stable lower-case code the caller may branch on.</param>
/// <param name="Retryable">Whether repeating the same call may succeed.</param>
/// <param name="Detail">The failure's message, or null when the boundary does not expose one.</param>
[Signal("os.operation.faulted")]
public sealed record OperationFaulted(string Operation, string Code, bool Retryable, string? Detail = null) : Signal;
