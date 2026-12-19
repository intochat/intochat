using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace DigitalBrain.Capabilities.Connections.Integrations;

public enum IntegrationStatus
{
    Unconfigured = 0,
    Partial = 1,
    Ready = 2,
}

public sealed record IntegrationSnapshot
{
    public string IntegrationId { get; init; } = "";
    public IntegrationStatus Status { get; init; }
    public string[] MissingFields { get; init; } = [];
    public Dictionary<string, string> Settings { get; init; } = [];
    public long Revision { get; init; }
}

public sealed record ConfigureIntegration
{
    public Dictionary<string, string> Values { get; init; } = [];

    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Record PrintMembers override signature.")]
    private bool PrintMembers(StringBuilder builder) => builder.Append("Values = <redacted>") is not null;
}

public sealed record ReleasedIntegration
{
    public Dictionary<string, string> Values { get; init; } = [];
    public IntegrationSnapshot Snapshot { get; init; } = new();

    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Record PrintMembers override signature.")]
    private bool PrintMembers(StringBuilder builder) => builder.Append("Values = <redacted>") is not null;
}
