namespace IntoChat.Modules.Apps;

[GenerateSerializer]
public sealed record OperationReceipt(
    [property: Id(0)] Guid OperationId,
    [property: Id(1)] string RequestHash = "",
    [property: Id(2)] string Result = "")
{
    public OperationReceipt(Guid operationId) : this(operationId, string.Empty, string.Empty) { }
}
