using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using Orleans.Concurrency;
namespace IntoChat.Sdk.Sandbox.Apps;

public sealed record GalleryEntry(
    string Group,
    string Publisher,
    string Name,
    string Title,
    string Description,
    string? Icon,
    bool Installed,
    bool UpdateAvailable,
    string? InstalledName,
    string Kind = "app",
    string? ConnectorId = null,
    bool Available = true);

public enum AppInstallStatus { Ok = 0, Refused = 1, NeedsConsent = 2 }

public sealed record AppInstallOutcome(
    bool Ok,
    string? InstalledName,
    string? Message,
    AppInstallStatus Status = AppInstallStatus.Ok,
    AppRequirements? Requires = null,
    AppRequirements? Latest = null)
{
    public static AppInstallOutcome Installed(string name) => new(true, name, null);
    public static AppInstallOutcome Refused(string message) => new(false, null, message, AppInstallStatus.Refused);
    public static AppInstallOutcome NeedsConsent(AppRequirements requires, AppRequirements? latest = null)
        => new(false, null, "Review what this app asks for, then install again.", AppInstallStatus.NeedsConsent, requires, latest ?? requires);
}

public sealed record AppRef(
    string Publisher,
    string App,
    string? Version = null,
    string? Digest = null)
{
    public bool IsExact() => (Version, Digest) switch
    {
        (null, null) => false,
        (not null, not null) => true,
        _ => throw new ArgumentException("An exact release names both its version and its digest."),
    };
}

public sealed record AppInstallRequest(
    AppRef Ref,
    string Consent,
    Guid OperationId,
    string? Name = null,
    Dictionary<string, string>? Bindings = null);

public sealed record UpdateRequest(string Name, string? Consent = null);

public sealed record AppDetail(
    string Publisher,
    string App,
    string Title,
    string Description,
    string? Icon,
    string? LatestVersion,
    string? InstalledName,
    string? InstalledVersion,
    bool Edited,
    AppRequirements Requires,
    AppRequirements? Consented,
    AppSlot[] Slots,
    string Status,
    string? Reason);

[IntoChat.Contracts.NeuronAlias("apps.store"), IntoChat.Contracts.DefaultNeuronType("apps.store")]
public interface IAppStore
{
    [IntoChat.Access.Public, ReadOnly, AlwaysInterleave] Task<IReadOnlyList<GalleryEntry>> List();
    Task<AppInstallOutcome> Get(string publisher, string name);
    Task<AppInstallOutcome> Install(AppInstallRequest request);
    Task<AppInstallOutcome> Update(UpdateRequest request);
    Task<AppInstallOutcome> Remove(string name);
    [ReadOnly, AlwaysInterleave] Task<AppDetail?> Describe(AppRef reference);
    static string Key(string brainId) => $"{brainId}/{Relative}";
    const string Relative = "apps/store";
}
