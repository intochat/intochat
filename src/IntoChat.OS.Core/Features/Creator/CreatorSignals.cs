namespace IntoChat.OS.Apps.Creator;

[DigitalBrain.Signal("creator.open")]
public sealed record CreatorOpen(string? Input = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("creator.select")]
public sealed record CreatorSelect(string? Key = null, string? Value = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("creator.trace")]
public sealed record CreatorTrace(string? TraceId = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("creator.replay")]
public sealed record CreatorReplay(string? Cursor = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("creator.scenario")]
public sealed record CreatorScenario(string? Alias = null, string? Name = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("creator.share")]
public sealed record CreatorShare(string? Alias = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("creator.run")]
public sealed record CreatorRun(string? RunId = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("creator.approve")]
public sealed record CreatorApprove(string? ApprovalId = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("creator.reject")]
public sealed record CreatorReject(string? ApprovalId = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("creator.revoke-script")]
public sealed record CreatorRevokeScript(string? Name = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("creator.pack-skill")]
public sealed record CreatorPackSkill(
    string? SkillId = null,
    string? Version = null,
    bool PublishToMarketplace = false) : DigitalBrain.Signal;

[DigitalBrain.Signal("creator.refresh-observatory")]
public sealed record CreatorRefreshObservatory : DigitalBrain.Signal;

[DigitalBrain.Signal("creator.toggle-telemetry")]
public sealed record CreatorToggleTelemetryDrawer(bool? Show = null) : DigitalBrain.Signal;

