using DigitalBrain.Capabilities.Connections;

namespace IntoChat.OS.Modules.Salesforce;

[GenerateSerializer, Alias("salesforce.state")]
internal sealed record SalesforceState : ConnectionState
{
    [Id(8)] public SalesforceWritePreview? PendingWrite { get; set; }
    [Id(9)] public SalesforceWritePreview? SubmittingWrite { get; set; }
}
