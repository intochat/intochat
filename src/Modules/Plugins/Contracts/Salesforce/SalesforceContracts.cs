namespace IntoChat.OS.Modules.Salesforce;

[DigitalBrain.Contracts.NeuronAlias("salesforce"), DigitalBrain.Contracts.DefaultNeuronType("salesforce")]
public interface ISalesforce
{
    Task<SalesforceWritePreview> PrepareWrite(PrepareSalesforceWrite command);

    Task<SalesforceWritePreview> ConfirmWrite(ConfirmSalesforceWrite command);

    Task<SalesforceQueryResult> Query(SoqlQuery query, CancellationToken cancellationToken = default);

    Task<SalesforceSchema> ReadSchema(ReadSalesforceSchema query, CancellationToken cancellationToken = default);

    Task<SalesforceUserInfo> ReadUserInfo(CancellationToken cancellationToken = default);
}

public sealed record PrepareSalesforceWrite(string Tool, string Arguments);

public sealed record ConfirmSalesforceWrite(string PreviewId, string ToolSchemaHash);

public sealed record ReadSalesforceSchema(string? ObjectName = null);

public sealed record SoqlQuery(string Query);

public sealed record SalesforceQueryResult(string Content, int TotalSize);

public sealed record SalesforceSchema(string Content);

public sealed record SalesforceUserInfo(string Content);

public sealed record SalesforceWritePreview(
    string PreviewId,
    string Tool,
    string ToolSchemaHash,
    string Arguments,
    DateTimeOffset ExpiresAt,
    string? RecordId = null);
