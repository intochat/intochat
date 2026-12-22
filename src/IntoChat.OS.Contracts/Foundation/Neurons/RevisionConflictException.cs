namespace DigitalBrain.Neurons;

public sealed class RevisionConflictException : Exception
{
    public RevisionConflictException() { }

    public RevisionConflictException(string message) : base(message) { }

    public RevisionConflictException(string message, Exception innerException) : base(message, innerException) { }

    public RevisionConflictException(string message, long currentRevision) : base(message) => CurrentRevision = currentRevision;

    public long CurrentRevision { get; }

    public const string Code = "RevisionConflict";
}
