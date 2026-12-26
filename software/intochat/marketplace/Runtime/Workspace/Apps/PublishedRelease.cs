using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;
using System.Text.RegularExpressions;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Apps;

internal sealed partial class PublishedRelease
{
    public const int MaxPreviewLength = 240;

    [GeneratedRegex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex DigestRegex();

    public AppPublicationRef Reference { get; }
    public DateTimeOffset PublishedAt { get; }
    public SoftwareScreenSpec Manifest { get; }
    public string? Preview { get; }
    public SoftwareAppPackage Bundle { get; }

    public string Publisher => Reference.Publisher;
    public AppSource.Brain Source => Reference.Source;
    public string Name => Reference.Name;
    public string Version => Reference.Version;
    public string Digest => Reference.Digest;

    public PublishedRelease(AppPublication publication, SoftwareAppPackage bundle)
    {
        ArgumentNullException.ThrowIfNull(publication);
        ArgumentNullException.ThrowIfNull(bundle);
        ValidatePublication(publication, bundle);
        Reference = publication.Reference;
        PublishedAt = publication.PublishedAt;
        Manifest = publication.Manifest;
        Preview = TruncatePreview(publication.Preview);
        Bundle = bundle with { Files = new Dictionary<string, string>(bundle.Files, StringComparer.Ordinal) };
    }

    private static void ValidatePublication(AppPublication publication, SoftwareAppPackage bundle)
    {
        if (!IsValidDigest(publication.Reference.Digest))
        {
            throw new ArgumentException($"Publication digest '{publication.Reference.Digest}' must be a 64-character lowercase hex SHA-256 string.", nameof(publication));
        }
        if (!string.Equals(publication.Reference.Version, bundle.Version, StringComparison.Ordinal))
        {
            throw new ArgumentException($"Bundle version '{bundle.Version}' does not match publication reference version '{publication.Reference.Version}'.", nameof(bundle));
        }
        if (!string.Equals(publication.Reference.Name, bundle.Name, StringComparison.Ordinal))
        {
            throw new ArgumentException($"Bundle name '{bundle.Name}' does not match publication reference name '{publication.Reference.Name}'.", nameof(bundle));
        }
    }

    public static PublishedRelease Create(AppVersionRecord version, string publisher, AppSource.Brain source, string appName)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentException.ThrowIfNullOrWhiteSpace(publisher);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(appName);

        var bundle = new SoftwareAppPackage(appName, version.Version, version.Manifest, version.Spec, new Dictionary<string, string>(version.Files, StringComparer.Ordinal));
        var digest = AppPublicationDigest.Of(bundle);
        var preview = TruncatePreview(bundle.Files.GetValueOrDefault("preview.txt"));
        var reference = new AppPublicationRef(publisher, source, appName, version.Version, digest);
        return new PublishedRelease(new AppPublication(reference, version.SavedAt, version.Manifest, preview), bundle);
    }

    public static PublishedRelease FromBundle(SoftwareAppPackage bundle, string publisher, AppSource.Brain source, DateTimeOffset publishedAt)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentException.ThrowIfNullOrWhiteSpace(publisher);
        ArgumentNullException.ThrowIfNull(source);

        var digest = AppPublicationDigest.Of(bundle);
        var preview = TruncatePreview(bundle.Files.GetValueOrDefault("preview.txt"));
        var reference = new AppPublicationRef(publisher, source, bundle.Name, bundle.Version, digest);
        return new PublishedRelease(new AppPublication(reference, publishedAt, bundle.Manifest, preview), bundle);
    }

    public static PublishedRelease FromRecord(AppReleaseRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return new PublishedRelease(record.Publication, record.Bundle);
    }

    public AppReleaseRecord ToRecord() => new(Publication, Bundle);
    public AppPublication Publication => new(Reference, PublishedAt, Manifest, Preview);

    public MarketplaceListing ToMarketplaceListing() =>
        new(
            Publisher, Source, Name, Manifest.Title, Manifest.Description, Version, Manifest.Icon, Manifest.Requires,
            AppPackageExtensions.TryFromFiles(Name, Version, Bundle.Files, Manifest.Title, Manifest.Description, Publisher));

    public AppInstallReceipt CreateInstallReceipt(Guid operationId, string targetName, string accountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetName);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        if (operationId == Guid.Empty) { throw new ArgumentException("Operation ID cannot be empty.", nameof(operationId)); }
        return new AppInstallReceipt(operationId, Reference, targetName, accountId);
    }

    public AppOrigin CreateOrigin(string accountId, AppRequirements? consented = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        return new AppOrigin(Publisher, Source, Name, Version, Digest, accountId, consented);
    }

    public bool Matches(string version, string digest) =>
        string.Equals(Version, version, StringComparison.Ordinal) && string.Equals(Digest, digest, StringComparison.Ordinal);

    public bool HasSameContent(PublishedRelease other) => other is not null && Reference == other.Reference;

    public void EnsureMatches(string expectedVersion, string expectedDigest)
    {
        if (!Matches(expectedVersion, expectedDigest))
        {
            throw new InvalidDataException($"Published release {Name} {Version} does not match expected version {expectedVersion} and digest {expectedDigest}.");
        }
    }

    public static bool IsReceiptMatching(
        AppInstallReceipt receipt, AppOrigin? origin, SoftwareAppPackage bundle, string expectedTargetName, string expectedAccountId)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        ArgumentNullException.ThrowIfNull(bundle);

        var reference = receipt.Publication;
        if (receipt.OperationId == Guid.Empty
            || !string.Equals(receipt.TargetName, expectedTargetName, StringComparison.Ordinal)
            || !string.Equals(receipt.AccountId, expectedAccountId, StringComparison.Ordinal))
        {
            return false;
        }
        var expectedOrigin = new AppOrigin(reference.Publisher, reference.Source, reference.Name, reference.Version, reference.Digest, expectedAccountId);
        var normalizedOrigin = origin is null ? null : origin with { Consented = null };
        return normalizedOrigin == expectedOrigin
            && string.Equals(bundle.Version, reference.Version, StringComparison.Ordinal)
            && string.Equals(AppPublicationDigest.Of(bundle), reference.Digest, StringComparison.Ordinal);
    }

    public static bool IsValidDigest(string? digest) => !string.IsNullOrWhiteSpace(digest) && digest.Length == 64 && DigestRegex().IsMatch(digest);
    public static string? TruncatePreview(string? preview) => preview is { Length: > MaxPreviewLength } ? preview[..MaxPreviewLength] : preview;
}
