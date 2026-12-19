namespace DigitalBrain.Runtime.Orleans;

public sealed record TopologyIssue(string Key, string Message)
{
    public override string ToString() => $"{Key}: {Message}";
}
