namespace DigitalBrain.Access;

public interface ICallerAmbient
{
    Caller? Current { get; }
}

internal interface ICallerCarrier : ICallerAmbient
{
    bool IsKernelActive { get; }

    IDisposable Enter(Caller? caller);

    IDisposable EnterKernelScope(bool clearCaller);
}
