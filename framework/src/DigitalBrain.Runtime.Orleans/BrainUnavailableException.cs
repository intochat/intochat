namespace DigitalBrain.Runtime.Orleans;

public sealed class BrainUnavailableException : Exception
{
    public BrainUnavailableException()
        : base("The brain silo or grain is currently unavailable.")
    {
    }

    public BrainUnavailableException(string message)
        : base(message)
    {
    }

    public BrainUnavailableException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }
}
