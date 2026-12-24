using System.Runtime.Serialization;
using System.Text.Json.Serialization;

namespace IntoChat.Modules.Apps;

[GenerateSerializer, Alias("apps.state2")]
public sealed class AppState
{
    internal const int RetainedReceipts = 64;

    [Id(0)] public SoftwareScreenSpec? Manifest { get; set; }
    [Id(1)] public string Spec { get; set; } = string.Empty;
    [Id(5)] public string Version { get; set; } = "0.0.0";
    [Id(6)] public AppStatus Status { get; set; }
    [Id(7)] public string[] Activity { get; set; } = [];
    [Id(8)] public AppVersionRecord[] History { get; set; } = [];
    [Id(9)] public Guid BuildAttempt { get; set; }
    [Id(10)] public DateTimeOffset BuildStartedAt { get; set; }
    [Id(11)] public string? BrainScopeId { get; set; }
    [Id(12), JsonInclude, JsonPropertyName("principal"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal StoredPrincipalV1? LegacyPrincipal { get; set; }
    [Id(13), JsonInclude] internal AppPublisher? PublisherSource { get; set; }
    [Id(17)] public OperationReceipt[] Receipts { get; set; } = [];
    [Id(18)] public string? PublishedVersion { get; set; }
    [Id(19)] public AppOrigin? Origin { get; set; }
    [Id(20)] public bool Edited { get; set; }
    [Id(21)] public AppVersionRecord? Published { get; set; }
    [Id(22)] public string? Publisher { get; set; }
    [Id(23)] public RetainedRequest[] RequestRetention { get; set; } = [];
    [Id(24)] public long RequestSequence { get; set; }
    [Id(25)] public Signals.AppActivity? LastActivity { get; set; }
    [Id(26)] public long ActivitySequence { get; set; }
    [Id(28)] public AppReleaseRecord[] Releases { get; set; } = [];
    [Id(29)] public AppInstallReceipt? Installation { get; set; }
    [Id(30)] public long ProgramRevision { get; set; }
    [Id(31)] public AppPresentation? Presentation { get; set; }
    [Id(38)] public StringEntry[] FileEntries { get; set; } = [];
    [Id(39)] public StringEntry[] SettingEntries { get; set; } = [];
    [Id(40)] public StringEntry[] ConnectionEntries { get; set; } = [];
    [Id(43)] public long SignalCursor { get; set; }
    [Id(44)] public DeadLetterEntry[] DeadLetters { get; set; } = [];
    [Id(45)] public string? BuildFlowId { get; set; }
    [Id(46)] public string? Refused { get; set; }
    [Id(47), JsonInclude] internal PendingSlotBinding[] PendingSlotBindings { get; set; } = [];

    [IgnoreDataMember, JsonIgnore]
    public IReadOnlyDictionary<string, string> Files
    {
        get => StringEntry.ToMap(FileEntries);
        set => FileEntries = StringEntry.From(value);
    }

    [IgnoreDataMember, JsonIgnore]
    public IReadOnlyDictionary<string, string> Settings
    {
        get => StringEntry.ToMap(SettingEntries);
        set => SettingEntries = StringEntry.From(value);
    }

    [IgnoreDataMember, JsonIgnore]
    public IReadOnlyDictionary<string, string> Connections => StringEntry.ToMap(ConnectionEntries);

    public void PutFile(string path, string source) => Files = With(Files, path, source);
    public void PutSetting(string name, string value) => Settings = With(Settings, name, value);

    private static Dictionary<string, string> With(IReadOnlyDictionary<string, string> map, string key, string value)
        => new(map, StringComparer.Ordinal) { [key] = value };

    public bool MigrateLegacyPrincipal()
    {
        if (LegacyPrincipal is not { } legacy) { return false; }
        PublisherSource ??= legacy.AccountId is { Length: > 0 } account && legacy.BrainId is { Length: > 0 } brain
            ? new AppPublisher(account, brain)
            : null;
        LegacyPrincipal = null;
        return true;
    }

    public bool HasReceipt(Guid operationId)
    {
        for (var i = 0; i < Receipts.Length; i++)
        {
            if (Receipts[i].OperationId == operationId) { return true; }
        }
        return false;
    }

    public AppState Clone() => new()
    {
        Manifest = Manifest,
        Spec = Spec,
        FileEntries = [.. FileEntries],
        SettingEntries = [.. SettingEntries],
        ConnectionEntries = [.. ConnectionEntries],
        Version = Version,
        Status = Status,
        Activity = [.. Activity],
        History = [.. History],
        BuildAttempt = BuildAttempt,
        BuildStartedAt = BuildStartedAt,
        BrainScopeId = BrainScopeId,
        LegacyPrincipal = LegacyPrincipal,
        PublisherSource = PublisherSource,
        Receipts = [.. Receipts],
        PublishedVersion = PublishedVersion,
        Origin = Origin,
        Edited = Edited,
        Published = Published,
        Publisher = Publisher,
        RequestRetention = [.. RequestRetention],
        RequestSequence = RequestSequence,
        LastActivity = LastActivity,
        ActivitySequence = ActivitySequence,
        Releases = [.. Releases],
        Installation = Installation,
        ProgramRevision = ProgramRevision,
        Presentation = Presentation,
        SignalCursor = SignalCursor,
        DeadLetters = [.. DeadLetters],
        BuildFlowId = BuildFlowId,
        Refused = Refused,
        PendingSlotBindings = [.. PendingSlotBindings],
    };
}

[GenerateSerializer, Alias("apps.pending-binding")]
internal sealed record PendingSlotBinding(
    [property: Id(0)] string PlanId,
    [property: Id(1)] StringEntry[] Bindings,
    [property: Id(2)] DateTimeOffset RequestedAt);

[GenerateSerializer, Alias("apps.version-record")]
public sealed record AppVersionRecord(
    [property: Id(0)] string Version,
    [property: Id(1)] DateTimeOffset SavedAt,
    [property: Id(2)] SoftwareScreenSpec Manifest,
    [property: Id(3)] string Spec,
    [property: Id(5)] StringEntry[] FileEntries)
{
    internal AppVersionRecord(string version, DateTimeOffset savedAt, SoftwareScreenSpec manifest, string spec, IEnumerable<KeyValuePair<string, string>> files)
        : this(version, savedAt, manifest, spec, StringEntry.From(files)) { }

    [IgnoreDataMember, JsonIgnore]
    public IReadOnlyDictionary<string, string> Files => StringEntry.ToMap(FileEntries);
}

[GenerateSerializer, Alias("apps.release-record")]
public sealed record AppReleaseRecord(
    [property: Id(0)] AppPublication Publication,
    [property: Id(1)] SoftwareAppPackage Bundle);

[GenerateSerializer, Alias("into.apps.dead-letter")]
public sealed record DeadLetterEntry(
    [property: Id(0)] long Position,
    [property: Id(1)] string Publisher,
    [property: Id(2)] string SignalType,
    [property: Id(3)] string ErrorMessage,
    [property: Id(4)] DateTimeOffset At);

[GenerateSerializer, Alias("apps.retained-request")]
public sealed record RetainedRequest([property: Id(0)] long Sequence, [property: Id(1)] Signals.AppRequested Request);

[GenerateSerializer, Alias("apps.publisher")]
internal sealed record AppPublisher([property: Id(0)] string Account, [property: Id(1)] string Brain);

[GenerateSerializer, Alias("apps.stored-principal-v1")]
internal sealed record StoredPrincipalV1(
    [property: Id(0)] string? PrincipalId,
    [property: Id(1)] string? AccountId,
    [property: Id(2)] string? BrainId,
    [property: Id(3)] string? AppId,
    [property: Id(4)] string? ConversationId);
