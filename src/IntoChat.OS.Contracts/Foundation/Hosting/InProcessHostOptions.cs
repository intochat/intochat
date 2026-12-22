namespace DigitalBrain.Hosting;

public sealed class InProcessHostOptions
{
    public string? Home { get; set; }

    public IReadOnlyList<Type> Modules { get; set; } = [];

    public IReadOnlyDictionary<string, string?> Configuration { get; set; } = new Dictionary<string, string?>();
}
