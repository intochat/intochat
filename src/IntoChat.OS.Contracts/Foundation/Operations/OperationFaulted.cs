namespace DigitalBrain.Operations;

[Signal("os.operation.faulted")]
public sealed record OperationFaulted(string Operation, string Code, bool Retryable, string? Detail = null) : Signal;
