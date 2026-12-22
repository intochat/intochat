namespace DigitalBrain.Operations;

[Signal("storage.operation.started")]
public sealed record OperationStarted(OperationId Operation, string Kind, string Origin) : Signal;

[Signal("operation.awaiting")]
public sealed record OperationAwaitingApproval(OperationId Operation, string PlanId) : Signal;

[Signal("storage.operation.progress")]
public sealed record OperationProgress(OperationId Operation, double Fraction) : Signal;

[Signal("storage.operation.done")]
public sealed record OperationDone(OperationId Operation, OperationResult Result) : Signal;
