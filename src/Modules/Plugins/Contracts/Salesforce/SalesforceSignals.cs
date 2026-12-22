namespace IntoChat.OS.Modules.Salesforce.Signals;

[IntoChat.OS.Signal("salesforce.record-written")]
public sealed record RecordWritten(SalesforceWritePreview Preview) : DigitalBrain.Signal;

[IntoChat.OS.Signal("salesforce.write-failed")]
public sealed record SalesforceWriteFailed(string PreviewId) : DigitalBrain.Signal;

[IntoChat.OS.Signal("salesforce.write-prepared")]
public sealed record SalesforceWritePrepared(SalesforceWritePreview Preview) : DigitalBrain.Signal;

[IntoChat.OS.Signal("salesforce.write-uncertain")]
public sealed record SalesforceWriteUncertain(string PreviewId) : DigitalBrain.Signal;
