namespace DigitalBrain.Operations;

public interface IOperationDriverLifetime
{
    string? Capture();
    bool? HasEnded(string token);
    bool? HasDriverEnded(string driver) => null;
}
