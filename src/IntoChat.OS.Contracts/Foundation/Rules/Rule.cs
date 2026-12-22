namespace DigitalBrain.Rules;

public abstract record Rule(string Name)
{
    public abstract bool Broken { get; }

    public abstract string Message { get; }
}
