using System.Reflection;
using DigitalBrain.Contracts;
using DigitalBrain.Kernel;

namespace DigitalBrain.Runtime.Orleans.Hosting;

public static class NeutralCallMapping
{
    public static bool IsOneWay(MethodInfo method) => CallPolicy.IsOneWay(method);

    public static TimeSpan? TimeoutOf(MethodInfo method) => CallPolicy.TimeoutOf(method);
}
