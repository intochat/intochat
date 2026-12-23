using IntoChat.Testing;
using IntoChat.Modules.Apps;

namespace IntoChat.Tests.Unit.Modules.Catalog;

public sealed class MarketplaceAndSharePackageFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static AppPackage SampleEmailNotifierPackage() => new(
        "email-notifier",
        "1.0.0",
        "Email Notifier",
        "Notifies on matching emails",
        "mail",
        "Automation",
        "alice",
        [new AppSourceFile("EmailNotifierApp.cs", "// Email notifier")],
        new AppPackageNeeds([], ["mail.received"], [], []),
        "{}",
        "sha256:email-notifier");

    private static AppPackage SampleDownloadsInvoicesPackage() => new(
        "downloads-invoices",
        "1.0.0",
        "Downloads Invoices",
        "Processes invoices",
        "folder",
        "Automation",
        "alice",
        [new AppSourceFile("DownloadsInvoicesApp.cs", "// Downloads invoices")],
        new AppPackageNeeds([new AppSlotSpec("downloads", "IntoChat.Sdk.IFolder", true, "Downloads")], ["invoice.found"], [], []),
        "{}",
        "sha256:downloads-invoices");

    [Fact]
    public async Task DurableMarketplaceNeuronStoresListsReadsAndRemovesPackageListings()
    {
        // The system brain is platform territory: its directory, marketplace and circles are reached by platform code.
        using var kernel = IntoChat.Tests.TestEdge.Authority.EnterKernel(new BrainId("system"));
        await using var os = TestHost.Local().RegisterCatalog();
        var marketplace = os.Get<IMarketplace>(new NeuronId(new BrainId("system"), "apps.marketplace", "main"));

        var initial = await marketplace.List();
        Assert.Empty(initial);

        var package = SampleEmailNotifierPackage();
        var listing = package.ToMarketplaceListing(new AppSource.Brain("alice", "alice")) with
        {
            Publisher = "alice",
        };

        await marketplace.Upsert(listing);

        var listed = await marketplace.List();
        var stored = Assert.Single(listed);
        Assert.Equal("alice", stored.Publisher);
        Assert.Equal("email-notifier", stored.Name);
        Assert.NotNull(stored.Package);
        Assert.Equal(package.Digest, stored.Package!.Digest);

        var read = await marketplace.Read("alice", "email-notifier");
        Assert.NotNull(read);
        Assert.Equal("Email Notifier", read!.Title);

        await marketplace.Remove("alice", "email-notifier");
        Assert.Empty(await marketplace.List());
    }

    [Fact]
    public void AppPackageRoundtripsThroughAppBundleAndProfilePostFork()
    {
        var original = SampleDownloadsInvoicesPackage();
        var bundle = original.ToAppBundle();

        Assert.True(bundle.Files.ContainsKey(AppPackageExtensions.PackageManifestFile));
        Assert.True(bundle.Files.ContainsKey("DownloadsInvoicesApp.cs"));

        var restored = AppPackageExtensions.TryFromFiles(
            bundle.Name,
            bundle.Version,
            bundle.Files,
            bundle.Manifest.Title,
            bundle.Manifest.Description,
            original.Author);

        Assert.NotNull(restored);
        Assert.Equal(original.Key, restored!.Key);
        Assert.Equal(original.Digest, restored.Digest);
        Assert.Equal(original.Needs.Signals, restored.Needs.Signals);
        Assert.Single(restored.Needs.Slots);
    }

    // An App-Post carries its package's content-addressed attachment CID in the post store, and a remix
    // published from the stored post still preserves the attachment and package unit files.
    [Fact]
    public async Task PostStoreShareAndRemixPreserveAppPackageUnitFiles()
    {
        using var person = IntoChat.Tests.TestEdge.Authority.Enter(IntoChat.Tests.TestEdge.Authority.Person("alice", "alice", new BrainId("alice")));
        await using var os = TestHost.Local().RegisterCatalog();
        var posts = os.Get<IntoChat.Modules.Apps.Social.IPosts>(new NeuronId(new BrainId("alice"), "social.posts", IntoChat.Modules.Apps.Social.IPosts.DefaultKey));

        var package = SampleEmailNotifierPackage();
        var bundle = package.ToAppBundle();
        var bundleCid = $"cid:{package.Digest}";
        await posts.Publish(new IntoChat.Modules.Apps.Social.PostDraft(
            "Shareable email notifier automation",
            Id: "shared-email-notifier",
            Title: "Email Notifier",
            AttachmentCid: bundleCid), Ct);

        var shared = Assert.Single((await posts.Since(0, Ct)).Posts);
        Assert.Equal(bundleCid, shared.AttachmentCid);

        await posts.Publish(new IntoChat.Modules.Apps.Social.PostDraft(
            "My Email Notifier",
            Id: "remixed-email-notifier",
            Title: "My Email Notifier",
            AttachmentCid: shared.AttachmentCid), Ct);

        var remixed = Assert.Single((await posts.Since(0, Ct)).Posts, p => p.Id == "remixed-email-notifier");
        Assert.Equal(bundleCid, remixed.AttachmentCid);

        var restored = AppPackageExtensions.TryFromFiles(
            bundle.Name,
            bundle.Version,
            bundle.Files,
            bundle.Manifest.Title,
            bundle.Manifest.Description,
            package.Author);
        Assert.NotNull(restored);
        Assert.True(bundle.Files.ContainsKey(AppPackageExtensions.PackageManifestFile));
        Assert.True(bundle.Files.ContainsKey("EmailNotifierApp.cs"));
        Assert.Equal("// Email notifier", bundle.Files["EmailNotifierApp.cs"]);
        Assert.Equal(package.Key, restored!.Key);
    }
}
