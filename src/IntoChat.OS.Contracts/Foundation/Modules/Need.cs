using System.Diagnostics.CodeAnalysis;

namespace DigitalBrain.Modules;

public enum NeedKind
{
    State,

    Reminders,

    Secrets,

    Http,

    Sandbox,

    Model,
}

[SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "Need is the domain term for a module's runtime dependency.")]
public sealed record Need
{
    private Need(NeedKind kind, string? name)
    {
        Kind = kind;
        Name = name;
    }

    public NeedKind Kind { get; }

    public string? Name { get; }

    public string? BaseAddressSetting { get; init; }

    public int? RequestsPerMinute { get; init; }

    public string? TargetNeuronType { get; init; }

    public string? Image { get; init; }

    public static Need Reminders { get; } = new(NeedKind.Reminders, null);

    public static Need Secrets { get; } = new(NeedKind.Secrets, null);

    public static Need Http { get; } = new(NeedKind.Http, null);

    public static Need Sandbox { get; } = new(NeedKind.Sandbox, null);

    public static Need Model { get; } = new(NeedKind.Model, null);

    public static Need State(string name) => new(NeedKind.State, Names.Require(name, nameof(name), "state store"));

    public static Need HttpClient(string name, string? baseAddressSetting = null, int requestsPerMinute = 120)
        => new(NeedKind.Http, Names.Require(name, nameof(name), "http client"))
        {
            BaseAddressSetting = baseAddressSetting,
            RequestsPerMinute = requestsPerMinute,
        };

    public static Need Webhook(string path, string targetNeuronType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetNeuronType);
        return new(NeedKind.Http, path)
        {
            TargetNeuronType = targetNeuronType,
        };
    }

    public static Need Container(string name, string image)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(image);
        return new(NeedKind.Sandbox, Names.Require(name, nameof(name), "container"))
        {
            Image = image,
        };
    }

    public override string ToString() => Name is null ? Kind.ToString() : $"{Kind}({Name})";
}
