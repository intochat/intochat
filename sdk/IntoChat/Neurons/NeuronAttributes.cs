namespace IntoChat.Neurons;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class NeuronAttribute(string type) : Attribute
{
    public string Type { get; } = type;

    public string? State { get; init; }

    public bool Stateless { get; init; }

    public bool Bridge { get; init; } = true;
}

[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class OnAttribute : Attribute
{
    public OnAttribute() { }
}

public sealed class RevisionConflictException : Exception
{
    public RevisionConflictException() { }

    public RevisionConflictException(string message) : base(message) { }

    public RevisionConflictException(string message, Exception innerException) : base(message, innerException) { }

    public RevisionConflictException(string message, long currentRevision) : base(message) => CurrentRevision = currentRevision;

    public long CurrentRevision { get; }

    public const string Code = "RevisionConflict";
}
