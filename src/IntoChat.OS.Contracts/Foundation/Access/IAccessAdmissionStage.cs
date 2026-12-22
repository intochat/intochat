namespace DigitalBrain.Access;

public readonly record struct AccessCall(Type Contract, string Method, OperationAccess Access, bool ReadOnly);

public interface IAccessAdmissionStage
{
    ValueTask AdmitAsync(NeuronId target, AccessCall call, CancellationToken cancellationToken = default);
}
