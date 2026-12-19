using DigitalBrain.Hosting;

namespace DigitalBrain.Testing;

public static class SiloHost
{
    public const string FactoryTypeName = "DigitalBrain.Runtime.Orleans.Testing.LocalSiloHostFactory, DigitalBrain.Runtime.Orleans";

    public static Task<IInProcessHost> Local(Action<InProcessHostOptions>? configure = null, CancellationToken ct = default)
    {
        var options = new InProcessHostOptions();
        configure?.Invoke(options);
        return Factory().Start(options, ct);
    }

    internal static IInProcessHostFactory Factory(string typeName = FactoryTypeName)
    {
        Type? type;
        try
        {
            type = Type.GetType(typeName, throwOnError: false);
        }
        catch (Exception error) when (error is FileLoadException or BadImageFormatException)
        {
            type = null;
        }
        if (type is null || !typeof(IInProcessHostFactory).IsAssignableFrom(type) || Activator.CreateInstance(type) is not IInProcessHostFactory factory)
        {
            throw new InvalidOperationException("SiloHost.Local requires a reference to DigitalBrain.Runtime.Orleans. Add the package to the test project.");
        }
        return factory;
    }
}
