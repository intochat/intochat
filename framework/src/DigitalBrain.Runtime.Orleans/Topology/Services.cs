namespace DigitalBrain.Runtime.Orleans;

public sealed record ServiceProcess(string Name, string? Image, IReadOnlyList<int> Ports, IReadOnlyList<string> Volumes, IReadOnlyList<string> EnvironmentKeys);

public sealed record Services(IReadOnlyList<ServiceProcess> Processes, IReadOnlyList<string> AzureResourceKinds)
{
    public static Services Empty { get; } = new([], []);
}
