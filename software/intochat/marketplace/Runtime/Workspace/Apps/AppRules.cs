using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Signals;
using IntoChat.Rules;
using IntoChat.Sdk.Sandbox.Rules;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Apps;

internal sealed record VersionExists(string Version, string[] Known) : Rule("apps.version-exists")
{
    public override bool Broken => !Known.Contains(Version, StringComparer.Ordinal);
    public override string Message => $"No version {Version}. This app has: {string.Join(", ", Known)}.";
}

internal sealed record VersionContentIsUnchanged(AppReleaseRecord? Existing, AppPublicationRef ExpectedReference) : Rule("apps.version-content")
{
    public override bool Broken => Existing is not null && Existing.Publication.Reference != ExpectedReference;
    public override string Message => "This version has already been published with different content. Create a new version.";
}

internal sealed record SettingsAreNotReserved(IReadOnlyCollection<string> Keys) : Rule("apps.settings-reserved")
{
    public override bool Broken => Keys.Any(static key => key.StartsWith("__", StringComparison.Ordinal));
    public override string Message => "Settings whose keys start with \"__\" are reserved to the kernel.";
}

internal sealed record RequestPayloadFits(int Length) : Rule("apps.request-payload")
{
    public override bool Broken => Length > 64 * 1024;
    public override string Message => "A request input is at most 64 KiB.";
}

internal sealed record BundleNameIsValid(string BundleName, string Key) : Rule("apps.bundle-name")
{
    public override bool Broken => BundleName != Key || string.IsNullOrWhiteSpace(BundleName)
        || !BundleName.All(static ch => (ch is >= 'a' and <= 'z') || (ch is >= '0' and <= '9') || ch == '-');
    public override string Message => $"'{BundleName}' is not a valid app name: lowercase letters, digits and dashes, matching the key.";
}

internal sealed record ActivityStateIsKnown(string State) : Rule("apps.activity-state")
{
    public override bool Broken => !AppActivity.States.Contains(State, StringComparer.Ordinal);
    public override string Message => $"'{State}' is not an activity state: {string.Join(", ", AppActivity.States)}.";
}

internal sealed record BundleVersionIsSemantic(string Version) : Rule("apps.bundle-version")
{
    public override bool Broken => string.IsNullOrWhiteSpace(Version)
        || Version.Split('.') is not [var maj, var min, var pat]
        || !int.TryParse(maj, out _) || !int.TryParse(min, out _) || !int.TryParse(pat, out _);
    public override string Message => $"'{Version}' is not a version of the form major.minor.patch.";
}

internal sealed record AppRecordIsUsable(string AppName, string? Refused) : Rule("apps.record-refused")
{
    public override bool Broken => Refused is not null;
    public override string Message => $"App {AppName} was refused on activation ({Refused}); the Creator must rebuild it before it can be changed here.";
}

internal sealed record BuilderIsIdle(AppStatus Status, DateTimeOffset? BuildStartedAt, TimeSpan FreshFor, DateTimeOffset Now) : Rule("apps.builder-idle")
{
    public override bool Broken => Status == AppStatus.Building && BuildStartedAt is { } started && Now - started < FreshFor;
    public override string Message => "The Builder is already working on this app.";
}

internal sealed record AppNameIsFree(string AppName, SoftwareScreenSpec? Manifest) : Rule("apps.name-free")
{
    public override bool Broken => Manifest is not null;
    public override string Message => $"You already have an app named {AppName}. Open it in the Creator, or describe this one differently.";
}

internal sealed record OperationIsDeclared(string Operation, string[] Operations, string App) : Rule("apps.operation")
{
    public override bool Broken => !Operations.Contains(Operation, StringComparer.Ordinal);
    public override string Message => $"{Operation} is not an operation of {App}. It offers: {string.Join(", ", Operations)}.";
}

internal sealed record FocusFits(string[] Keys) : Rule("apps.focus")
{
    public override bool Broken => Keys.Length > App.MaxFocus || Keys.Any(static k => k.Length > App.MaxFocusKeyLength);
    public override string Message => Keys.Length > App.MaxFocus
        ? $"Focus on at most {App.MaxFocus} neurons."
        : $"A focus key is at most {App.MaxFocusKeyLength} characters.";
}

internal sealed record HasPublishedVersion(AppVersionRecord? Published) : Rule("apps.published-version")
{
    public override bool Broken => Published is null;
    public override string Message => "This app has no published version.";
}

internal sealed record PublisherIsSignedIn(string? PersonId) : Rule("apps.publisher-signed-in")
{
    public override bool Broken => string.IsNullOrWhiteSpace(PersonId);
    public override string Message => "Publishing needs a signed-in publisher.";
}

internal sealed record AssignmentIsCurrent(long ExpectedProgramRevision, long CurrentProgramRevision) : Rule("apps.assignment-current")
{
    public override bool Broken => ExpectedProgramRevision != CurrentProgramRevision;
    public override string Message => "The program was replaced; this assignment may not publish.";
}

internal sealed record InstalledCopyIsUnchanged(SoftwareAppPackage Held, AppInstallReceipt Installation) : Rule("apps.installed-copy")
{
    public override bool Broken => Held.Version != Installation.Publication.Version || AppPublicationDigest.Of(Held) != Installation.Publication.Digest;
    public override string Message => "This installed copy has changed; it cannot resume the original install.";
}

internal sealed record ReceiptMatchesPublication(AppInstallReceipt Installation, AppOrigin? Origin, SoftwareAppPackage Bundle, string AppName, string AccountId) : Rule("apps.receipt")
{
    public override bool Broken => !PublishedRelease.IsReceiptMatching(Installation, Origin, Bundle, AppName, AccountId);
    public override string Message => "The installation receipt does not match this publication.";
}

internal sealed record PublicationIsNotForeign(string? PublishedFrom, string Brain) : Rule("apps.publication-brain")
{
    public override bool Broken => PublishedFrom is not null && PublishedFrom != Brain;
    public override string Message => $"{PublishedFrom} is already published from another brain.";
}

internal sealed record AppExists(string AppName, SoftwareScreenSpec? Manifest) : Rule("apps.exists")
{
    public override bool Broken => Manifest is null;
    public override string Message => $"No app named {AppName} exists in this brain.";
}

internal sealed record BlackboardKeysAreDeclarable(string[] Keys) : Rule("apps.presentation-keys")
{
    public override bool Broken => Keys.Any(static key => string.IsNullOrWhiteSpace(key)
        || string.Equals(key, "running", StringComparison.Ordinal)
        || string.Equals(key, "attention", StringComparison.Ordinal));
    public override string Message => "Declare nonempty keys; running and attention are reserved blackboard keys.";
}
