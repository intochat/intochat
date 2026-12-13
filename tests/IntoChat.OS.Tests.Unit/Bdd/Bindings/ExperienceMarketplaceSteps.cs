using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Invocation;
using DigitalBrain.Testing;
using DigitalBrain.Testing.Bdd;
using DigitalBrain.UI;
using IntoChat.CreativeStudio;
using IntoChat.CreativeStudio.Screens;
using IntoChat.Markdraw;
using IntoChat.OS.Apps;
using IntoChat.OS.Apps.Marketplace;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity;
using IntoChat.OS.Modules.Identity.Codes;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Codes;
using IntoChat.OS.Modules.Identity.Contracts.Handles;
using IntoChat.OS.Modules.Identity.Contracts.Keys;
using IntoChat.OS.Modules.Identity.Handles;
using IntoChat.OS.Modules.Identity.Keys;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Modules.UI;
using IntoChat.OS.Tests.Support.Fakes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Reqnroll;

namespace IntoChat.OS.Bdd.Tests.Unit.Bindings;

[Binding]
public sealed class ExperienceMarketplaceSteps : IAsyncDisposable
{
    private readonly ScenarioContext _scenario;
    private MarketplaceFriendsHarness? _harness;
    private string? _sharedDmEntryId;
    private NeuronId? _sharedDmConversationId;
    private RecordCardNode? _bobRenderedCard;
    private string? _bobConsentOpenUri;

    public ExperienceMarketplaceSteps(ScenarioContext scenario)
    {
        _scenario = scenario ?? throw new ArgumentNullException(nameof(scenario));
    }

    private MarketplaceFriendsHarness Harness
        => _harness ?? throw new InvalidOperationException("Marketplace and Friends test environment has not been initialized.");

    [Given(@"a fresh Marketplace and Friends test environment")]
    public void GivenAFreshMarketplaceAndFriendsTestEnvironment()
    {
        _harness = MarketplaceFriendsHarness.Create();
        _scenario.Set(_harness);
    }

    [Then(@"the fresh Brain dock contains zero ArtCraft apps")]
    public async Task ThenTheFreshBrainDockContainsZeroArtCraftApps()
    {
        AppTile[] tiles;
        using (Harness.EnterPerson("owner"))
        {
            tiles = await Harness.Os
                .Get<IInstalledApps>(new NeuronId(new BrainId("owner"), "apps.installed", IInstalledApps.DefaultKey))
                .List()
                .ConfigureAwait(false);
        }

        var dock = tiles
            .Where(static t => t.Dock is > 0)
            .OrderBy(static t => t.Dock)
            .ThenBy(static t => t.Id, StringComparer.Ordinal)
            .Select(static t => t.Id)
            .ToArray();

        string[] expectedDock = ["ino", "files", "marketplace", "settings"];
        if (!dock.SequenceEqual(expectedDock, StringComparer.Ordinal))
        {
            throw new BddAssertionException(
                $"Expected fresh Brain dock [{string.Join(", ", expectedDock)}], but found [{string.Join(", ", dock)}].");
        }

        foreach (var studio in IntoChat.OS.Modules.ArtCraft.ArtCraftCatalog.All)
        {
            if (dock.Contains(studio.Id, StringComparer.OrdinalIgnoreCase))
            {
                throw new BddAssertionException($"Fresh Brain dock must not contain ArtCraft studio '{studio.Id}'.");
            }
        }

        using (Harness.EnterPerson("owner"))
        {
            var installedExperiences = await Harness.Os
                .Get<IExperienceStore>(new NeuronId(new BrainId("owner"), "apps.experiences", IExperienceStore.DefaultKey))
                .ListInstalled()
                .ConfigureAwait(false);
            if (installedExperiences.Length != 0)
            {
                throw new BddAssertionException($"Expected 0 pre-installed Experiences on fresh Brain, found {installedExperiences.Length}.");
            }
        }
    }

    [Then(@"Marketplace lists shipped Experience ""(.*)""")]
    public async Task ThenMarketplaceListsShippedExperience(string experienceId)
    {
        var list = await Harness.MarketplaceView.ListExperiences(CancellationToken.None).ConfigureAwait(false);
        if (!list.Any(m => string.Equals(m.ExperienceId, experienceId, StringComparison.OrdinalIgnoreCase)))
        {
            throw new BddAssertionException($"Expected Marketplace to list Experience '{experienceId}'.");
        }
    }

    [When(@"owner opens SHA-256 consent and installs Experience ""(.*)"" in Marketplace")]
    public async Task WhenOwnerOpensShaConsentAndInstallsExperienceInMarketplace(string experienceId)
    {
        var bundle = await Harness.MarketplaceView.ReadExperience(experienceId, CancellationToken.None).ConfigureAwait(false)
            ?? throw new BddAssertionException($"Experience '{experienceId}' was not found in Marketplace.");

        var screenId = new NeuronId(new BrainId("owner"), "app.marketplace", "default");
        using (Harness.EnterPerson("owner"))
        {
            var screen = Harness.Os.Get<IScreen>(screenId);
            _ = await screen.Open().ConfigureAwait(false);
            await SendScreenSignalAsync(screen, "marketplace.select-experience", new MarketplaceSelectExperience(experienceId)).ConfigureAwait(false);
            await SendScreenSignalAsync(screen, "marketplace.open-experience-consent", new MarketplaceOpenExperienceConsent(experienceId, bundle.Sha256)).ConfigureAwait(false);
            await SendScreenSignalAsync(screen, "marketplace.confirm-install-experience", new MarketplaceConfirmInstallExperience(experienceId, bundle.Sha256)).ConfigureAwait(false);
            await Harness.Os.Idle().ConfigureAwait(false);
        }

        if (await ((DigitalBrain.Kernel.IBrainObserver)Harness.Os).State(screenId).ConfigureAwait(false) is { ValueKind: JsonValueKind.Object } stateJson
            && stateJson.TryGetProperty("error", out var errProp)
            && errProp.ValueKind == JsonValueKind.String
            && errProp.GetString() is { Length: > 0 } installError)
        {
            throw new BddAssertionException($"Marketplace install failed for '{experienceId}': {installError}");
        }
    }

    [Then(@"Experience ""(.*)"" is installed in ""(.*)"" Brain")]
    public async Task ThenExperienceIsInstalledInBrain(string experienceId, string personId)
    {
        using (Harness.EnterPerson(personId))
        {
            var record = await Harness.Os
                .Get<IExperienceStore>(new NeuronId(new BrainId(personId), "apps.experiences", IExperienceStore.DefaultKey))
                .ReadInstalled(experienceId)
                .ConfigureAwait(false);

            if (record is null)
            {
                throw new BddAssertionException($"Expected Experience '{experienceId}' to be installed in '{personId}' Brain.");
            }
        }
    }

    [Then(@"CreativeStudioApp screen ""(.*)"" is active in ""(.*)"" Brain")]
    public async Task ThenCreativeStudioAppScreenIsActiveInBrain(string screenKey, string personId)
    {
        var brainId = new BrainId(personId);
        using (Harness.EnterPerson(personId))
        {
            var appNeuron = IntoChat.OS.Host.Primitives.AppRef.Of(brainId, screenKey).Neuron;
            var snapshot = await Harness.Os
                .Get<IApp>(appNeuron)
                .Read()
                .ConfigureAwait(false);

            if (snapshot.Status != AppStatus.Live || string.IsNullOrWhiteSpace(snapshot.Manifest.Title))
            {
                throw new BddAssertionException(
                    $"Expected screen '{screenKey}' to be Live in '{personId}' Brain, but status was '{snapshot.Status}' (title: '{snapshot.Manifest.Title}').");
            }

            var studioScreen = Harness.Os.Get<IScreen>(new NeuronId(brainId, "app.creative-studio", "default"));
            var view = await studioScreen.Read().ConfigureAwait(false);
            if (view is null)
            {
                throw new BddAssertionException("Expected app.creative-studio screen to render a non-null View.");
            }
        }
    }

    [Then(@"all 4 Creative Studio behavior scripts are mounted and running in ""(.*)"" Brain")]
    public async Task ThenAllCreativeStudioBehaviorScriptsAreMountedAndRunningInBrain(string personId)
    {
        var brainId = new BrainId(personId);
        using (Harness.EnterPerson(personId))
        {
            var mounted = await Harness.Os
                .Get<IBehaviorHost>(new NeuronId(brainId, "behavior.host", IBehaviorHost.DefaultKey))
                .ListMounted()
                .ConfigureAwait(false);

            string[] expectedScripts =
            [
                "creative-studio/director",
                "creative-studio/brand-designer",
                "creative-studio/motion-director",
                "creative-studio/deck-producer",
            ];

            foreach (var scriptId in expectedScripts)
            {
                var match = mounted.FirstOrDefault(m => string.Equals(m.ScriptId, scriptId, StringComparison.OrdinalIgnoreCase));
                if (match is null || match.Status != BehaviorMountStatus.Running)
                {
                    throw new BddAssertionException(
                        $"Expected behavior script '{scriptId}' to be mounted and Running, but found '{match?.Status.ToString() ?? "missing"}' (lastError: '{match?.LastError}').");
                }
            }

            var rules = await Harness.Os
                .Get<IMemory>(new NeuronId(brainId, "ai.memory", IMemory.DefaultKey))
                .ListRules("experience:into-chat/creative-studio")
                .ConfigureAwait(false);
            if (rules.Length == 0)
            {
                throw new BddAssertionException("Expected seeded OwnerRule in memory scope 'experience:into-chat/creative-studio'.");
            }
        }
    }

    [Given(@"^""([^""]+)"" claims public handle ""([^""]+)"" and publishes Experience ""([^""]+)""$")]
    public async Task GivenPersonClaimsPublicHandleAndPublishesExperience(string personId, string handle, string experienceId)
    {
        await ClaimHandleAsync(personId, handle).ConfigureAwait(false);

        const string scriptSource = """
            using DigitalBrain;
            using IntoChat.OS.Modules.Flutter.Conversations;

            await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
            {
                if (ev.Signal.ExperienceId != "standup-digest")
                {
                    continue;
                }

                var conv = Brain.Get<IConversation>(IConversation.KeyOf(ev.Signal.Id));
                await conv.PostReply("standup-digest", $"Standup summary ready: {ev.Signal.Text}", ct: ct);
            }
            """;

        var parts = experienceId.Split('/', 2);
        var publisher = parts[0];
        string[] requiredContracts = ["IntoChat.OS.Modules.Flutter.Conversations.IConversation"];
        var rawBundle = new ExperienceBundle(
            Manifest: new ExperienceManifest(
                ExperienceId: experienceId,
                Publisher: publisher,
                Version: "1.0.0",
                Title: "Daily Standup Digest",
                Summary: "Summarizes daily standup updates on demand.",
                Icon: "sparkles",
                Category: "Productivity",
                ScreenAppKeys: [],
                RequiredContracts: requiredContracts,
                Sha256: string.Empty,
                ScriptCount: 1,
                FeatureCount: 1,
                OwnerRuleCount: 1,
                IsPublic: true),
            Scripts:
            [
                new ExperienceBehaviorScript("standup/digest", scriptSource),
            ],
            FeatureFiles:
            [
                new ExperienceFeatureFile(
                    "standup-digest.feature",
                    "Feature: Daily Standup Digest\n  Scenario: Summarize standup\n    When standup digest runs\n    Then a summary reply is posted\n"),
            ],
            OwnerRules:
            [
                new ExperienceOwnerRule("Standup Digest", "Keep daily standup summaries concise and action-oriented.", 7),
            ]);

        var computedSha = rawBundle.ComputeSha256();
        var signedBundle = rawBundle with
        {
            Manifest = rawBundle.Manifest with { Sha256 = computedSha },
        };

        using (Harness.EnterPerson(personId))
        {
            var marketplace = Harness.Os.Get<IMarketplace>(new NeuronId(new BrainId("system"), "apps.marketplace", "main"));
            await marketplace.UpsertExperience(signedBundle).ConfigureAwait(false);
        }
    }

    [Given(@"^""([^""]+)"" claims public handle ""([^""]+)""$")]
    public Task GivenPersonClaimsPublicHandle(string personId, string handle)
        => ClaimHandleAsync(personId, handle);

    [When(@"""(.*)"" sends a friend request to ""(.*)""")]
    public async Task WhenPersonSendsAFriendRequestTo(string senderId, string targetHandle)
    {
        using (Harness.EnterPerson(senderId))
        {
            var friends = Harness.Os.Get<IFriends>(FriendsDefaults.Id(senderId));
            var request = await friends.SendFriendRequest(targetHandle, "Let's share Experiences!").ConfigureAwait(false);
            if (request.Status != FriendRequestStatus.Pending)
            {
                throw new BddAssertionException($"Expected pending friend request, got '{request.Status}'.");
            }
        }
        await Harness.Os.Idle().ConfigureAwait(false);
    }

    [When(@"""(.*)"" accepts the pending friend request from ""(.*)""")]
    public async Task WhenPersonAcceptsThePendingFriendRequestFrom(string recipientId, string senderHandle)
    {
        var normalizedSender = IHandleDirectory.Normalize(senderHandle.TrimStart('@'));
        using (Harness.EnterPerson(recipientId))
        {
            var friends = Harness.Os.Get<IFriends>(FriendsDefaults.Id(recipientId));
            var incoming = await friends.IncomingRequests().ConfigureAwait(false);
            var match = incoming.FirstOrDefault(r =>
                r.Status == FriendRequestStatus.Pending
                && string.Equals(r.FromHandle, normalizedSender, StringComparison.OrdinalIgnoreCase))
                ?? throw new BddAssertionException($"Expected incoming pending request from '@{normalizedSender}' for '{recipientId}'.");

            _ = await friends.AcceptFriendRequest(match.RequestId).ConfigureAwait(false);
        }
        await Harness.Os.Idle().ConfigureAwait(false);

        using (Harness.EnterPerson(recipientId))
        {
            var bobFriends = await Harness.Os.Get<IFriends>(FriendsDefaults.Id(recipientId)).List().ConfigureAwait(false);
            if (!bobFriends.Any(f => string.Equals(f.Account.Value, normalizedSender, StringComparison.OrdinalIgnoreCase)))
            {
                throw new BddAssertionException($"Expected '{normalizedSender}' in '{recipientId}' friends list.");
            }
        }
    }

    [When(@"""(.*)"" shares Experience ""(.*)"" in DM with ""(.*)""")]
    public async Task WhenPersonSharesExperienceInDmWith(string senderId, string experienceId, string recipientId)
    {
        var bundle = await Harness.MarketplaceView.ReadExperience(experienceId, CancellationToken.None).ConfigureAwait(false)
            ?? throw new BddAssertionException($"Experience '{experienceId}' was not found in Marketplace.");

        using (Harness.EnterPerson(senderId))
        {
            var friends = await Harness.Os.Get<IFriends>(FriendsDefaults.Id(senderId)).List().ConfigureAwait(false);
            var friend = friends.FirstOrDefault(f =>
                string.Equals(f.Account.Value, recipientId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(f.Brain.Value, recipientId, StringComparison.OrdinalIgnoreCase))
                ?? throw new BddAssertionException($"Friend '{recipientId}' was not found in '{senderId}' friends list.");

            var senderBrain = new BrainId(senderId);
            var threads = Harness.Os.Get<IThreadDirectory>(new NeuronId(senderBrain, Threads.Type, IThreadDirectory.DefaultKey));
            var title = string.IsNullOrWhiteSpace(friend.Name) ? friend.Account.Value : friend.Name;
            var roomId = await threads.CreateShared(title, ThreadKind.DirectPerson).ConfigureAwait(false);
            var conversation = Harness.Os.Get<IConversation>(roomId);
            await conversation.Configure(ThreadTrustPosture.CrossBrainShared, ThreadKind.DirectPerson, title).ConfigureAwait(false);
            await conversation.Invite(friend.Account, friend.Brain).ConfigureAwait(false);

            var payload = bundle.ToSharePayload();
            var messageText = EmbedExperienceShare(
                $"Shared Experience: {payload.Title} (v{payload.Version})",
                payload);
            await conversation.PostUserMessage(messageText).ConfigureAwait(false);
            await Harness.Os.Idle().ConfigureAwait(false);
        }

        using (Harness.EnterPerson(recipientId))
        {
            var threads = Harness.Os.Get<IThreadDirectory>(new NeuronId(new BrainId(recipientId), Threads.Type, IThreadDirectory.DefaultKey));
            var page = await threads.List(take: 10).ConfigureAwait(false);
            var dmEntry = page.Entries.FirstOrDefault(e => e.Thread is not null)
                ?? throw new BddAssertionException($"Expected shared DM thread in '{recipientId}' thread directory.");
            _sharedDmEntryId = dmEntry.Id;
            _sharedDmConversationId = dmEntry.Thread;
        }
    }

    [Then(@"""(.*)"" sees the shared DM Experience card for ""(.*)"" with Installed false and active Marketplace consent CTA")]
    public async Task ThenRecipientSeesSharedDmExperienceCardWithInstalledFalse(string recipientId, string experienceId)
    {
        var convId = _sharedDmConversationId ?? throw new BddAssertionException("Shared DM conversation ID was not recorded.");
        ConversationView convView;
        InstalledExperienceRecord? installed;
        using (Harness.EnterPerson(recipientId))
        {
            convView = await Harness.Os.Get<IConversation>(convId).Read().ConfigureAwait(false);
            installed = await Harness.Os
                .Get<IExperienceStore>(new NeuronId(new BrainId(recipientId), "apps.experiences", IExperienceStore.DefaultKey))
                .ReadInstalled(experienceId)
                .ConfigureAwait(false);
        }

        ExperienceSharePayload? sharedPayload = null;
        foreach (var said in convView.Entries.OfType<Said>())
        {
            if (!said.Deleted
                && TryExtractExperienceShare(said.Text, out _, out var extracted)
                && extracted is not null
                && string.Equals(extracted.ExperienceId, experienceId, StringComparison.OrdinalIgnoreCase))
            {
                sharedPayload = extracted;
                break;
            }
        }

        if (sharedPayload is null)
        {
            throw new BddAssertionException($"Expected shared Experience payload for '{experienceId}' in DM thread.");
        }

        var isInstalled = installed is not null;
        var navArgs = isInstalled
            ? new MarketplaceNavArgs(ExperienceId: sharedPayload.ExperienceId, Publisher: sharedPayload.Publisher, Tab: "experiences")
            : new MarketplaceNavArgs(ExperienceId: sharedPayload.ExperienceId, Publisher: sharedPayload.Publisher, Sha256: sharedPayload.Sha256, Tab: "experiences");
        var openAction = AppSignals.OpenApp(MarketplaceApp.AppName, navArgs);
        var linkLabel = isInstalled ? "Open in Marketplace" : "Install Experience";
        var card = new RecordCardNode(
            "Experience",
            sharedPayload.Title,
            [
                new RecordFieldNode("Experience", sharedPayload.ExperienceId),
                new RecordFieldNode("Publisher", sharedPayload.Publisher),
                new RecordFieldNode("Status", isInstalled ? "Installed" : "Not installed"),
            ],
            LinkLabel: linkLabel,
            Open: new Button($"exp-share:{sharedPayload.ExperienceId}", linkLabel, Intent: openAction));

        var statusField = card.Fields.FirstOrDefault(static f => f.Label == "Status");
        if (statusField?.Value != "Not installed")
        {
            throw new BddAssertionException($"Expected card Status 'Not installed' (Installed: false), got '{statusField?.Value}'.");
        }

        if (card.LinkLabel != "Install Experience" || card.Open is null)
        {
            throw new BddAssertionException($"Expected active 'Install Experience' Open CTA button, got LinkLabel='{card.LinkLabel}'.");
        }

        var openIntent = card.Open.Intent;
        if (openIntent is null || openIntent.Kind != IntentKind.OpenWindow || string.IsNullOrEmpty(openIntent.Arg) || !openIntent.Arg.Contains("marketplace", StringComparison.OrdinalIgnoreCase))
        {
            throw new BddAssertionException($"Expected Open button to target app.marketplace window intent, got '{openIntent?.Arg}'.");
        }

        _bobRenderedCard = card;
        _bobConsentOpenUri = openIntent.Arg;
        _ = _sharedDmEntryId;
        _ = _bobRenderedCard;
    }

    private const string ExperienceMarkerStart = "<!--experience-share:";
    private const string ExperienceMarkerEnd = "-->";

    private static string EmbedExperienceShare(string summaryText, ExperienceSharePayload payload)
    {
        var json = JsonSerializer.Serialize(payload, MarketplaceContractsJson.Default.ExperienceSharePayload);
        var prefix = string.IsNullOrWhiteSpace(summaryText)
            ? $"Shared Experience: {payload.Title} (v{payload.Version})"
            : summaryText.Trim();
        return $"{prefix}\n{ExperienceMarkerStart}{json}{ExperienceMarkerEnd}";
    }

    private static bool TryExtractExperienceShare(string? rawText, out string cleanText, out ExperienceSharePayload? payload)
    {
        cleanText = rawText ?? string.Empty;
        payload = null;
        if (string.IsNullOrEmpty(rawText))
        {
            return false;
        }

        var start = rawText.IndexOf(ExperienceMarkerStart, StringComparison.Ordinal);
        if (start < 0)
        {
            return false;
        }

        var jsonStart = start + ExperienceMarkerStart.Length;
        var end = rawText.IndexOf(ExperienceMarkerEnd, jsonStart, StringComparison.Ordinal);
        if (end < 0)
        {
            return false;
        }

        var json = rawText[jsonStart..end].Trim();
        try
        {
            payload = JsonSerializer.Deserialize(json, MarketplaceContractsJson.Default.ExperienceSharePayload);
        }
        catch (JsonException)
        {
            return false;
        }

        if (payload is null)
        {
            return false;
        }

        var before = rawText[..start].TrimEnd();
        var after = rawText[(end + ExperienceMarkerEnd.Length)..].TrimStart();
        cleanText = before.Length == 0 ? after : after.Length == 0 ? before : $"{before}\n{after}";
        return true;
    }

    [When(@"""(.*)"" opens the DM card CTA and approves SHA-256 rights for ""(.*)"" in Marketplace")]
    public async Task WhenRecipientOpensDmCardCtaAndApprovesShaRightsInMarketplace(string recipientId, string experienceId)
    {
        var openUri = _bobConsentOpenUri ?? throw new BddAssertionException("Marketplace consent URI was not captured from DM card.");
        if (!TryParseOpenAppArgs(openUri, out var targetApp, out var navArgs) || targetApp != MarketplaceApp.AppName || navArgs is null)
        {
            throw new BddAssertionException($"Expected OpenApp URI targeting '{MarketplaceApp.AppName}', got '{openUri}'.");
        }

        if (string.IsNullOrWhiteSpace(navArgs.Sha256))
        {
            throw new BddAssertionException("Expected non-empty SHA-256 in MarketplaceNavArgs from DM CTA.");
        }

        var screenId = new NeuronId(new BrainId(recipientId), "app.marketplace", "default");
        using (Harness.EnterPerson(recipientId))
        {
            var marketplaceScreen = Harness.Os.Get<IScreen>(screenId);
            _ = await marketplaceScreen.Open().ConfigureAwait(false);
            await SendScreenSignalAsync(marketplaceScreen, "marketplace.open-experience-consent", new MarketplaceOpenExperienceConsent(navArgs.ExperienceId ?? experienceId, navArgs.Sha256)).ConfigureAwait(false);
            await SendScreenSignalAsync(marketplaceScreen, "marketplace.confirm-install-experience", new MarketplaceConfirmInstallExperience(navArgs.ExperienceId ?? experienceId, navArgs.Sha256)).ConfigureAwait(false);
            await Harness.Os.Idle().ConfigureAwait(false);
        }

        if (await ((DigitalBrain.Kernel.IBrainObserver)Harness.Os).State(screenId).ConfigureAwait(false) is { ValueKind: JsonValueKind.Object } bobStateJson
            && bobStateJson.TryGetProperty("error", out var bobErrProp)
            && bobErrProp.ValueKind == JsonValueKind.String
            && bobErrProp.GetString() is { Length: > 0 } bobInstallError)
        {
            throw new BddAssertionException($"Marketplace install failed for '{recipientId}' on '{experienceId}': {bobInstallError}");
        }
    }

    [Then(@"Experience ""(.*)"" is installed and running in ""(.*)"" Brain")]
    public async Task ThenExperienceIsInstalledAndRunningInBrain(string experienceId, string personId)
    {
        var brainId = new BrainId(personId);
        using (Harness.EnterPerson(personId))
        {
            var installed = await Harness.Os
                .Get<IExperienceStore>(new NeuronId(brainId, "apps.experiences", IExperienceStore.DefaultKey))
                .ReadInstalled(experienceId)
                .ConfigureAwait(false);

            if (installed is null)
            {
                throw new BddAssertionException($"Expected Experience '{experienceId}' in '{personId}' IExperienceStore.");
            }

            var mounted = await Harness.Os
                .Get<IBehaviorHost>(new NeuronId(brainId, "behavior.host", IBehaviorHost.DefaultKey))
                .ListMounted()
                .ConfigureAwait(false);

            if (!mounted.Any(m => string.Equals(m.ExperienceId, experienceId, StringComparison.OrdinalIgnoreCase)
                && m.Status == BehaviorMountStatus.Running))
            {
                throw new BddAssertionException($"Expected mounted Running behavior script for '{experienceId}' in '{personId}' Brain.");
            }
        }
    }

    private static Task SendScreenSignalAsync<TSignal>(IScreen screen, string alias, TSignal signal)
        where TSignal : Signal
    {
        var element = RuntimeProtocol.SerializeToElement(signal, typeof(TSignal));
        return screen.Request(alias, element);
    }

    private static bool TryParseOpenAppArgs(string openUri, out string? app, out MarketplaceNavArgs? navArgs)
    {
        app = null;
        navArgs = null;
        if (!Uri.TryCreate(openUri, UriKind.Absolute, out var uri))
        {
            return false;
        }

        string? argsJson = null;
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            if (kv.Length != 2)
            {
                continue;
            }

            var key = Uri.UnescapeDataString(kv[0]);
            var val = Uri.UnescapeDataString(kv[1]);
            if (key == "app")
            {
                app = val;
            }
            else if (key == "args")
            {
                argsJson = val;
            }
        }

        if (string.IsNullOrWhiteSpace(app))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(argsJson))
        {
            using var doc = JsonDocument.Parse(argsJson);
            navArgs = RuntimeProtocol.Deserialize(doc.RootElement, typeof(MarketplaceNavArgs)) as MarketplaceNavArgs;
        }
        return true;
    }

    private async Task ClaimHandleAsync(string personId, string rawHandle)
    {
        Harness.RegisterOwner(personId, personId);
        var clean = IHandleDirectory.Normalize(rawHandle.Trim().TrimStart('@'));
        using (Harness.EnterPerson(personId))
        {
            var claimed = await Harness.Os.Get<IHandleDirectory>(IHandleDirectory.IdOf(clean)).Claim(personId).ConfigureAwait(false);
            if (!claimed)
            {
                throw new BddAssertionException($"Could not claim handle '@{clean}' for '{personId}'.");
            }

            var profile = Harness.Os.Get<IProfile>(new NeuronId(new BrainId(personId), "os.profile", "profile"));
            _ = await profile.SetBio(clean, $"{personId} bio", []).ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync().ConfigureAwait(false);
            _harness = null;
        }
    }

    private sealed class MarketplaceFriendsHarness : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        private readonly MultiBrainOwners _owners;

        private MarketplaceFriendsHarness(TestOS os, ServiceProvider services, FeatureCatalog catalog, MarketplaceView marketplaceView, MultiBrainOwners owners)
        {
            Os = os;
            _services = services;
            Catalog = catalog;
            MarketplaceView = marketplaceView;
            _owners = owners;
        }

        public TestOS Os { get; }
        public FeatureCatalog Catalog { get; }
        public MarketplaceView MarketplaceView { get; }

        public static MarketplaceFriendsHarness Create()
        {
            _ = typeof(UiModule).Assembly;
            _ = typeof(MarkdrawModule).Assembly;

            TestOS? osRef = null;
            var owners = new MultiBrainOwners();
            owners.Register("owner", "owner");
            owners.Register("alice", "alice");
            owners.Register("bob", "bob");

            var config = new ConfigurationBuilder().Build();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton(_ => osRef!.Edge);
            services.AddSingleton<ICallerAmbient>(new DelegatingCallerAmbient(() => osRef!.Callers));
            services.AddSingleton(_ => osRef!.Proxies);
            services.AddSingleton<IBrainOwners>(owners);
            services.AddSingleton<ICodeBook, InMemoryCodeBook>();
            services.AddSingleton<IBrainSecretSealer, InMemoryBrainSecretSealer>();
            services.AddSingleton<IBrainKeySigner, IdentityBrainKeySigner>();

            CreativeStudioModule.ConfigureServices(services, config);
            MarkdrawModule.ConfigureServices(services, config);
            ShippedShellAppsModule.ConfigureServices(services, config);
            AppsModule.ConfigureServices(services, config);
            AIModule.ConfigureServices(services, config);
            RoslynModule.ConfigureServices(services, config);

            services.RemoveAll<ISecretRedactor>();
            services.AddSingleton<ISecretRedactor>(NoopSecretRedactor.Instance);
            services.AddSingleton<DigitalBrain.Scripting.ISimulatedScriptRunner>(new DigitalBrain.Runtime.Synapses.SimulationScriptRunner());

            var provider = services.BuildServiceProvider();
            var os = TestOS.Local(options =>
            {
                options.DefaultBrain = new BrainId("owner");
                options.Services = provider;
            });
            osRef = os;

            os.RegisterCatalog();
            os.Register(typeof(AppsModule).Assembly);
            os.Register(typeof(AIModule).Assembly);
            os.Register(typeof(IdentityModule).Assembly);
            os.Register(typeof(AuthorityPlainNeurons).Assembly);
            os.Register(typeof(UiModule).Assembly);
            os.Register(typeof(CreativeStudioApp).Assembly);
            os.Register(typeof(MarkdrawModule).Assembly);
            os.Register(typeof(SettingsApp).Assembly);
            os.Register<HandleDirectoryNeuron>();

            var catalog = provider.GetRequiredService<FeatureCatalog>();
            var marketplaceView = provider.GetRequiredService<MarketplaceView>();
            return new MarketplaceFriendsHarness(os, provider, catalog, marketplaceView, owners);
        }

        public void RegisterOwner(string brainId, string account) => _owners.Register(brainId, account);

        public IDisposable EnterPerson(string personId)
            => Os.Edge.Enter(Os.Edge.Person(personId, personId, new BrainId(personId)));

        public async ValueTask DisposeAsync()
        {
            await Os.DisposeAsync().ConfigureAwait(false);
            await _services.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class DelegatingCallerAmbient(Func<ICallerAmbient> resolve) : ICallerAmbient
    {
        public Caller? Current => resolve().Current;
    }

    private sealed class MultiBrainOwners : IBrainOwners
    {
        private readonly ConcurrentDictionary<string, string> _owners = new(StringComparer.Ordinal);

        public void Register(string brainId, string account) => _owners[brainId] = account;

        public Task<string?> OwnerAccount(BrainId brain, CancellationToken ct = default)
            => Task.FromResult(_owners.TryGetValue(brain.Value, out var account) ? account : null);
    }

    private sealed class InMemoryCodeBook : ICodeBook
    {
        private readonly byte[] _hmacKey = RandomNumberGenerator.GetBytes(32);
        private readonly ConcurrentDictionary<string, (CodePurpose Purpose, BrainId Brain, string Ref, DateTimeOffset ExpiresAt)> _entries = new(StringComparer.Ordinal);

        public Task<string> Bind(Code code, CodePurpose purpose, BrainId brain, string reference, DateTimeOffset expiresAt)
        {
            var hash = code.Hash(_hmacKey);
            _entries[hash] = (purpose, brain, reference, expiresAt);
            return Task.FromResult(hash);
        }

        public Task<string> HashOf(Code code) => Task.FromResult(code.Hash(_hmacKey));

        public Task<CodeTarget?> Find(CodePurpose purpose, string hash)
            => Task.FromResult(_entries.TryGetValue(hash, out var e) && e.Purpose == purpose ? new CodeTarget(e.Brain, e.Ref, e.ExpiresAt) : null);

        public Task<CodeTarget?> Lookup(CodePurpose purpose, string hash) => Find(purpose, hash);

        public Task Spend(string hash)
        {
            _entries.TryRemove(hash, out _);
            return Task.CompletedTask;
        }
    }

    private sealed class NoopSecretRedactor : ISecretRedactor
    {
        public static NoopSecretRedactor Instance { get; } = new();
        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);
        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }
}
