using DigitalBrain.Access;
using DigitalBrain.Runtime.Orleans.Access;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration;

internal static class TestStamp
{
    public static IDisposable Kernel() => OrleansCallerAmbient.Instance.Enter(Caller.OfKernel(BrainId.Kernel));
}
