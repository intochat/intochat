namespace IntoChat.OS.Modules.Salesforce.Signals;

[DigitalBrain.Signal("salesforce.record-written")]
public sealed record RecordWritten(SalesforceWritePreview Preview) : DigitalBrain.Signal;

[DigitalBrain.Signal("salesforce.write-failed")]
public sealed record SalesforceWriteFailed(string PreviewId) : DigitalBrain.Signal;

[DigitalBrain.Signal("salesforce.write-prepared")]
public sealed record SalesforceWritePrepared(SalesforceWritePreview Preview) : DigitalBrain.Signal;

[DigitalBrain.Signal("salesforce.write-uncertain")]
public sealed record SalesforceWriteUncertain(string PreviewId) : DigitalBrain.Signal;
