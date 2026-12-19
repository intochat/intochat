using DigitalBrain;

namespace IntoChat.Aspire.Screens;

[Signal("aspire.open")]
public sealed record AspireOpen(
    string? Section = null,
    string? View = null,
    string? TraceId = null,
    string? BaseUrl = null,
    string? Input = null) : Signal;

[Signal("aspire.select-section")]
public sealed record AspireSelectSection(string? Section = null) : Signal;

[Signal("aspire.focus-trace")]
public sealed record AspireFocusTrace(string? TraceId = null) : Signal;

[Signal("aspire.connect")]
public sealed record AspireConnect(string? BaseUrl = null, string? Value = null) : Signal;

[Signal("aspire.toggle-connect")]
public sealed record AspireToggleConnect : Signal;

[Signal("aspire.reload")]
public sealed record AspireReload : Signal;

[Signal("aspire.open-external")]
public sealed record AspireOpenExternal : Signal;

[Signal("aspire.roll-kernel")]
public sealed record AspireRollKernel(string? Resource = null) : Signal;

[Signal("aspire.refresh-observatory")]
public sealed record AspireRefreshObservatory : Signal;

[Signal("aspire.ci-runners.pause")]
public sealed record AspirePauseCiRunners(string? Reason = null) : Signal;

[Signal("aspire.ci-runners.resume")]
public sealed record AspireResumeCiRunners : Signal;

[Signal("aspire.ci-runners.unlock")]
public sealed record AspireUnlockCiRunners : Signal;
