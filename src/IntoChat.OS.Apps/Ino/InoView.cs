using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Controls;
using IntoChat.Markdraw;
using IntoChat.Markdraw.Screens;
using IntoChat.OS.Apps.AgentApp;
using IntoChat.OS.Host.Visuals;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;
using UIEntry = DigitalBrain.UI.Entry;

namespace IntoChat.OS.Apps.Ino;

public static partial class InoView
{
    public const string ConversationKey = "conversation";
    public const string ComposerKey = "composer";
    public const string ComposerField = "apps/ino/composer";
    public const string ProviderCredentialKey = "provider-credential";
    public const string ProviderCredentialField = "apps/ino/provider-credential";
    public const string UseLocalKey = "use-local-model";
    public const string NewKey = "new-conversation";
    public const string SendDraftKey = "ino:send-draft";
    public const string DismissDraftKey = "ino:dismiss-draft";
    public const string DrawerPinKey = "ino:drawer-pin";
    public const string DrawerPopoutKey = "ino:drawer-popout";
    public const string DrawerCloseKey = "ino:drawer-close";
    public const string DrawerApprovePrKey = "ino:drawer-approve-pr";
    public const string DrawerOpenPrKey = "ino:drawer-open-pr";
    public const string DrawerTabPreviewKey = "ino:drawer-tab-preview";
    public const string DrawerTabDiffKey = "ino:drawer-tab-diff";
    public const string DrawerTabLogsKey = "ino:drawer-tab-logs";
    public const int MaxRenderedMessages = 100;
    public const int MaxRenderedChars = 1_000_000;

    private static readonly IReadOnlyDictionary<string, AppManifest?> EmptyApps = new Dictionary<string, AppManifest?>(StringComparer.Ordinal);

    /// <summary>The messages the conversation thread holds for <paramref name="s"/> and <paramref name="view"/>, capped to the tail budget plus any pending prompt.</summary>
    public static IReadOnlyList<ThreadMessage> Thread(
        InoAppState s,
        ConversationView? view = null,
        IReadOnlyDictionary<string, AppManifest?>? apps = null,
        string? links = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        var source = view is not null ? InoThread.Messages(view, apps ?? EmptyApps, links) : [];
        return ConversationThreadProjection.CapAndAppendPending(
            source,
            pendingId: s.Pending?.Id,
            pendingText: s.Pending?.Text,
            maxMessages: MaxRenderedMessages,
            maxChars: MaxRenderedChars);
    }

    /// <summary>What Ino decides about its conversation thread: the composer, the model, the status and an error no message carries.</summary>
    public static ChatThreadProps ThreadProps(
        InoAppState s,
        VoiceAbilities voice,
        string? conversation,
        string? threadFailure = null,
        ConversationView? view = null,
        IReadOnlyList<ModelCard>? cards = null,
        IReadOnlyList<ModelAvailability>? availability = null,
        DeviceView? device = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(voice);
        var shown = Thread(s, view);
        var hasDraft = !string.IsNullOrWhiteSpace(s.DraftPrompt);
        var isSpecialist = !string.IsNullOrWhiteSpace(s.ActiveSpecialistAppId);
        var placeholder = hasDraft
            ? $"Ask Ino: {CompactSingleLine(SanitizePersonVisibleText(s.DraftPrompt!), 96)}"
            : isSpecialist
                ? $"Message {s.Title}..."
                : "Message Ino…";
        var emptyText = hasDraft
            ? $"Ready to ask: {CompactSingleLine(SanitizePersonVisibleText(s.DraftPrompt!), 120)}"
            : isSpecialist
                ? (string.IsNullOrWhiteSpace(s.ActiveSpecialistDescription) ? $"Start chatting with {s.Title}." : s.ActiveSpecialistDescription)
                : "What do you need?";
        ChatThreadError? explicitError = null;
        // While stopped, the header banner is the one message: the composer draws no second "stopped" card.
        if (s.Error is { } error && !(s.Blocked && error.Code == "paused"))
        {
            var line = InoErrors.Of(error);
            explicitError = new ChatThreadError(line.What, line.Detail, line.ActionLabel, line.Open, line.Retry);
            // Drawn without the view, the thread child still shows the failed reply with its own retry: do not draw a second one.
            if (view is null && line.Retry && s.ActiveThreadHeader is { LastReplyFailed: true })
            {
                explicitError = null;
            }
        }

        // The header: who the thread is with. Only a thread with an agent can be called; friends and rooms have no call button.
        var header = view is not null ? InoConversationHeader.FromView(view) : s.ActiveThreadHeader;
        var kind = header?.Kind ?? ThreadKind.DirectAssistant;
        var withAgent = kind == ThreadKind.DirectAssistant;
        var title = withAgent && !isSpecialist ? "Ino" : FirstNonBlank(header?.Title, s.Title, "Chat");
        var presence = kind switch
        {
            ThreadKind.DirectAssistant when s.Blocked => "stopped",
            ThreadKind.DirectAssistant when s.ActiveRunId is not null => "working…",
            ThreadKind.DirectAssistant => "online",
            ThreadKind.DirectPerson => "end-to-end encrypted",
            ThreadKind.SharedRoom => "encrypted room",
            ThreadKind.Squad => "squad",
            _ => null,
        };

        return ConversationThreadProjection.ToThreadProps(
            view,
            new ConversationThreadPropsOptions
            {
                Title = title,
                Presence = presence,
                AvatarKind = kind switch
                {
                    ThreadKind.DirectPerson => "person",
                    ThreadKind.SharedRoom => "room",
                    ThreadKind.Squad => "squad",
                    _ => "agent",
                },
                Placeholder = withAgent ? placeholder : $"Message {title}…",
                EmptyText = emptyText,
                ConversationKey = InoModel.ConversationKeyOf(s.ConversationId),
                SelectedModel = s.SelectedModel,
                DeriveModelFromView = false,
                Working = s.ActiveRunId is not null,
                Blocked = s.Blocked,
                HasPending = s.Pending is not null,
                StatusOverride = ConversationStatusOf(s),
                ThreadFailure = threadFailure ?? s.ThreadFailureText,
                Error = explicitError,
                DeriveErrorFromView = false,
                ShownMessages = shown,
                Models = cards is { Count: > 0 } ? Choices(cards, availability ?? [], device) : s.PickerChoices,
                Dictation = voice.Hear,
                ReadAloud = voice.Speak,
                TalkConversation = withAgent && voice.Talk && !string.IsNullOrWhiteSpace(conversation) ? conversation : null,
                ActiveContextLabel = string.IsNullOrWhiteSpace(s.ActiveContextName) ? null : s.ActiveContextName.Trim(),
                Waiting = BuildWaitingChoice(s),
            });
    }

    /// <summary>What Ino decides about its conversation thread: the composer, the model, the status and an error no message carries.</summary>
    public static ChatThreadProps ThreadProps(
        InoAppState s,
        ConversationView? view = null,
        VoiceAbilities? voice = null,
        string? threadFailure = null,
        IReadOnlyList<ModelCard>? cards = null,
        IReadOnlyList<ModelAvailability>? availability = null,
        DeviceView? device = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        return ThreadProps(s, voice ?? VoiceAbilities.None, s.ConversationId, threadFailure, view, cards, availability, device);
    }

    private static string FirstNonBlank(params string?[] values)
        => values.FirstOrDefault(static v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? "";

    /// <summary>Projects text-capable model cards and availability into composer picker choices split into local and cloud sections.</summary>
    public static IReadOnlyList<ModelChoice> Choices(
        IReadOnlyList<ModelCard> cards,
        IReadOnlyList<ModelAvailability> availability,
        DeviceView? device = null)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(availability);

        var byId = new Dictionary<string, ModelAvailability>(availability.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in availability)
        {
            byId[entry.Model.Value] = entry;
        }

        Dictionary<string, Install>? activeInstalls = null;
        Dictionary<string, DeviceModel>? deviceModels = null;
        Dictionary<string, RuntimeStatus>? runtimesById = null;
        if (device is not null)
        {
            activeInstalls = new Dictionary<string, Install>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in device.Queue)
            {
                if (entry.State is InstallState.Queued or InstallState.Downloading or InstallState.Verifying)
                {
                    activeInstalls.TryAdd(entry.Model.Value, entry);
                }
            }

            deviceModels = new Dictionary<string, DeviceModel>(device.Models.Length, StringComparer.OrdinalIgnoreCase);
            foreach (var model in device.Models)
            {
                deviceModels.TryAdd(model.Card.Id.Value, model);
            }

            runtimesById = new Dictionary<string, RuntimeStatus>(device.Runtimes.Length, StringComparer.OrdinalIgnoreCase);
            foreach (var runtime in device.Runtimes)
            {
                runtimesById.TryAdd(runtime.Id.Value, runtime);
            }
        }

        var result = new List<ModelChoice>(cards.Count);
        foreach (var card in cards)
        {
            if (!card.Can.HasFlag(Abilities.Text)
                || card.Provider == AiProvider.TypeSafe
                || card.Id == KnownModels.LocalJev.Id)
            {
                continue;
            }

            var hasAvail = byId.TryGetValue(card.Id.Value, out var avail);
            var ready = !hasAvail || avail!.Ready;
            var note = ready ? null : avail!.Reason;
            double? progress = null;

            if (activeInstalls is not null && activeInstalls.TryGetValue(card.Id.Value, out var install))
            {
                ready = false;
                var clamped = Math.Clamp(install.Percent, 0d, 100d);
                (note, progress) = install.State switch
                {
                    InstallState.Downloading => ($"Downloading {(int)Math.Floor(clamped)}%", clamped / 100.0),
                    InstallState.Verifying => ("Verifying", 1.0),
                    _ => ("Queued", 0.0),
                };
            }
            else if (card.Where == Where.Device && !ready && device is not null)
            {
                deviceModels!.TryGetValue(card.Id.Value, out var deviceModel);
                var runtimeKnownDown = deviceModel is not null
                    && runtimesById!.TryGetValue(deviceModel.Runtime.Value, out var runtimeStatus)
                    && !runtimeStatus.Reachable;

                if (deviceModel is { Fit: Fit.WontFit })
                {
                    note = "Too big for this device";
                }
                else if (!runtimeKnownDown
                    && (deviceModel is not null || string.Equals(note, "Not installed", StringComparison.OrdinalIgnoreCase)))
                {
                    note = FormatInstallNote(card.Bytes ?? deviceModel?.Card.Bytes, deviceModel?.Fit);
                }
            }

            var abilities = new List<string>(4);
            if (card.Can.HasFlag(Abilities.Tools)) { abilities.Add("tools"); }
            if (card.Can.HasFlag(Abilities.Vision)) { abilities.Add("vision"); }
            if ((card.Can & (Abilities.Hear | Abilities.Speak | Abilities.Talk)) != 0) { abilities.Add("voice"); }
            if (card.Can.HasFlag(Abilities.Reasoning)) { abilities.Add("reasoning"); }

            result.Add(new ModelChoice(
                Id: card.Id.Value,
                Label: card.Name,
                Section: card.Where == Where.Device ? "local" : "cloud",
                Icon: card.IconKey(),
                Abilities: abilities.Count > 0 ? abilities : null,
                Available: ready,
                Note: note,
                Progress: progress));
        }

        return result;
    }

    private static string FormatInstallNote(long? bytes, Fit? fit)
    {
        var parts = new List<string>(3) { "Install" };
        if (bytes is > 0)
        {
            const long mib = 1024L * 1024L;
            const long gib = 1024L * mib;
            parts.Add(bytes.Value >= gib
                ? string.Create(CultureInfo.InvariantCulture, $"{bytes.Value / (double)gib:0.#} GB")
                : string.Create(CultureInfo.InvariantCulture, $"{Math.Max(1L, bytes.Value / mib)} MB"));
        }

        if (fit is { } value)
        {
            parts.Add(value switch
            {
                Fit.Good => "Good",
                Fit.Slow => "Slow",
                _ => value.ToString(),
            });
        }

        return string.Join(" · ", parts);
    }
    /// <summary>The 20 newest sessions drawn when Ino's <c>chats</c> section is open, each switching conversation.</summary>
    public static Node Sessions(ThreadPage page, string current)
    {
        ArgumentNullException.ThrowIfNull(page);
        var items = page.Entries.Take(20).ToArray();
        Node[] navs =
        [
            .. items.Select(session =>
            {
                var isCurrent = string.Equals(session.Id, current, StringComparison.Ordinal);
                var label = string.IsNullOrWhiteSpace(session.Title)
                    ? $"Chat · {session.Id[..Math.Min(8, session.Id.Length)]}"
                    : session.Title;
                return NavItem(
                    $"session-{session.Id}",
                    label,
                    Icons.Sparkles,
                    "switch-conversation",
                    selected: isCurrent,
                    badge: isCurrent ? "Current" : null,
                    command: Sends(new InoSwitchConversation(session.Id)));
            }),
        ];

        var collection = new Collection(
        [
            .. items.Select(session =>
            {
                var isCurrent = string.Equals(session.Id, current, StringComparison.Ordinal);
                var label = string.IsNullOrWhiteSpace(session.Title)
                    ? $"Chat · {session.Id[..Math.Min(8, session.Id.Length)]}"
                    : session.Title;
                return new UIEntry(session.Id, label, isCurrent ? "Current" : "Switch");
            }),
        ]);

        return Surface(SurfaceKind.Acrylic)
            .Style(Mix.Style()
                .Tone(UiTone.Elevated)
                .Elevation(UiElevation.Subtle)
                .Padding(16)
                .Radius(18))[
            VStack(Space.Xs)[
                HStack(Space.Xs)[
                    Heading($"Chats ({items.Length})", 3),
                    PrimaryButton("+ New", Icons.Plus)
                        .Small()
                        .Style(OsMixStyles.PrimaryButton(small: true).Motion(UiMotion.Spring))
                        .Key(NewKey)
                        .Sends(new InoNew())
                        .ToNode(),
                    Button("+ New Specialist", Icons.Sparkles)
                        .Small()
                        .Key("ino:new-specialist")
                        .Sends(new InoToggleSpecialistPanel("new"))
                        .ToNode(),
                    Button("Import SKILL.md", "upload")
                        .Small()
                        .Key("ino:import-skill")
                        .Sends(new InoToggleSpecialistPanel("import"))
                        .ToNode()
                ],
                VStack(Space.Xs, navs),
                collection
            ]
        ];
    }

    /// <summary>
    /// Ino's screen: the conversation thread (<paramref name="thread"/> draws its slot with the props) and what waits on the user under it
    /// (approvals, model setup, cards no message carries).
    /// </summary>
    public static View Screen(
        InoAppState s,
        VoiceAbilities voice,
        Func<ChatThreadProps, Node> thread,
        ConversationView? view = null,
        ThreadPage? sessions = null,
        string? threadFailure = null,
        Rejected? departureRejection = null,
        IReadOnlyList<ModelCard>? cards = null,
        IReadOnlyList<ModelAvailability>? availability = null,
        DeviceView? device = null)
        => new("Chat", ScreenNode(s, voice, thread, view, sessions, threadFailure, departureRejection, cards, availability, device));

    /// <summary>Projects Ino's root <see cref="Node"/> for <see cref="AggregateScreen{TState}"/> and detached previews.</summary>
    public static Node ScreenNode(
        InoAppState s,
        VoiceAbilities voice,
        Func<ChatThreadProps, Node> thread,
        ConversationView? view = null,
        ThreadPage? sessions = null,
        string? threadFailure = null,
        Rejected? departureRejection = null,
        IReadOnlyList<ModelCard>? cards = null,
        IReadOnlyList<ModelAvailability>? availability = null,
        DeviceView? device = null,
        Func<string, KanbanProps, Node>? kanban = null,
        Func<string, CheckBoxProps, Node>? checkBox = null,
        ThreadShelf? shelf = null,
        ThreadPage? archivedSessions = null,
        string? hostBrainId = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(voice);
        ArgumentNullException.ThrowIfNull(thread);

        var effectiveHeader = view is not null ? InoConversationHeader.FromView(view) : s.ActiveThreadHeader;
        var effectiveShelf = shelf ?? (sessions is null ? s.Shelf : null);
        var effectiveSessions = sessions ?? (effectiveShelf is not null ? new ThreadPage(effectiveShelf.Entries, effectiveShelf.Entries.Length) : null);
        var effectiveArchived = archivedSessions ?? s.ArchivedSessions;
        var effectiveThreadFailure = threadFailure ?? s.ThreadFailureText;

        var projectedCardIds = effectiveHeader?.ProjectedCardIds is { Length: > 0 } ids
            ? new HashSet<string>(ids, StringComparer.Ordinal)
            : [];
        Node[] loose = [.. s.ActiveCards.Where(c => !projectedCardIds.Contains(c.Id)).SelectMany(RenderCardNodes)];
        Node[] setup = ShouldShowModelSetup(s) ? RenderModelSetupNodes(s, device) : [];
        Node[] approvals = s.Approvals is { Length: > 0 } pending ? [.. pending.Select(RenderApproval)] : [];
        Node[] tasks =
        [
            .. s.ActiveTasks.Select(RenderTaskJobCard),
            .. s.SquadEngineerRuns.Select(InoSquads.RenderEngineerRunJobCard),
        ];
        var navAboveList = new List<Node>
        {
            InoArcSidebar.RenderTrustHeader(s, effectiveHeader),
        };
        if (RenderStoppedBanner(s) is { } stopped)
        {
            navAboveList.Add(stopped);
        }
        if (effectiveShelf is null && string.Equals(s.ActiveSection, "chats", StringComparison.Ordinal) && effectiveSessions is not null)
        {
            navAboveList.Add(Sessions(effectiveSessions, s.ConversationId));
        }
        if (s.SpecialistPanelMode is "new" or "import" || !string.IsNullOrWhiteSpace(s.SpecialistError))
        {
            navAboveList.Add(RenderSpecialistAuthoringPanel(s));
        }
        if (!string.IsNullOrWhiteSpace(s.SquadError))
        {
            navAboveList.Add(Banner("Squad Room", s.SquadError, tone: "error"));
        }
        if (effectiveHeader is { Kind: ThreadKind.Squad })
        {
            navAboveList.Add(InoSquads.RenderSquadHeader(s, effectiveHeader));
        }
        if (!string.IsNullOrWhiteSpace(s.ActiveSpecialistAppId))
        {
            navAboveList.Add(RenderSpecialistBanner(s, effectiveHeader));
        }
        if (InoSquads.RenderChatAboutChoiceBanner(s) is { } choiceBanner)
        {
            navAboveList.Add(choiceBanner);
        }
        navAboveList.AddRange(RenderNavigationSeedNodes(s, departureRejection));
        Node[] navAbove = [.. navAboveList];

        var conversation = thread(ThreadProps(s, voice, s.ConversationId, effectiveThreadFailure, view, cards, availability, device));
        Node leftColumn;
        if (HasUnprojectedVaultSecretPrompt(s, effectiveHeader))
        {
            Node[] above = [.. navAbove, .. s.ActiveCards.SelectMany(RenderCardNodes)];
            Node[] below = [.. tasks, .. approvals, .. setup];
            leftColumn = Filling(above, conversation, below);
        }
        else
        {
            Node[] under = [.. tasks, .. approvals, .. loose, .. setup];
            leftColumn = Filling(navAbove, conversation, under);
        }

        var isPlanDrawer = string.Equals(s.DrawerTab, InoSquads.DrawerTabPlan, StringComparison.Ordinal);
        var isPinnedAppsDrawer = string.Equals(s.DrawerTab, InoArcSidebar.DrawerTabPinnedApps, StringComparison.Ordinal);
        Node mainPane = leftColumn;
        if (s.DrawerOpen && (s.ActiveArtifact is not null || isPlanDrawer || isPinnedAppsDrawer))
        {
            var effectiveArtifact = s.ActiveArtifact ?? new InoDrawerArtifact(
                Id: isPinnedAppsDrawer ? $"pinned-apps:{s.ConversationId}" : $"squad-plan:{s.ConversationId}",
                Title: isPinnedAppsDrawer
                    ? (string.IsNullOrWhiteSpace(s.Title) ? "Pinned Apps" : $"{s.Title} · Pinned Apps")
                    : (string.IsNullOrWhiteSpace(s.Title) ? "Squad Plan" : $"{s.Title} · Plan"),
                Kind: isPinnedAppsDrawer ? "pinned-apps" : "squad-plan",
                Status: "done");
            mainPane = new SplitPane(
                leftColumn,
                RenderArtifactDrawer(s, effectiveArtifact, kanban, checkBox, effectiveHeader, hostBrainId),
                LeadingExtent: 520,
                Gap: 16,
                TrailingDrawer: true,
                CollapseBreakpoint: 1024,
                TrailingFraction: 0.58);
        }

        if (effectiveShelf is not null && !s.SidebarCollapsed)
        {
            return new SplitPane(
                InoArcSidebar.RenderSidebar(s, effectiveShelf, effectiveArchived, s.ConversationId, hostBrainId),
                mainPane,
                LeadingExtent: InoArcSidebar.SidebarWidth,
                Gap: 0,
                CollapseBreakpoint: 720);
        }

        return mainPane;
    }

    // While an interrupt holds Ino, the header says so for as long as it lasts. For the owner's Stop Ino, Resume opens the Danger
    // zone: it never runs from here, so clearing the stop stays on the one owner-checked path.
    internal const string StoppedBannerKey = "ino-stopped";

    internal static Node? RenderStoppedBanner(InoAppState s)
    {
        if (!s.Blocked) { return null; }
        var reason = string.IsNullOrWhiteSpace(s.BlockedReason) || string.Equals(s.BlockedReason.Trim(), IntoChat.OS.Modules.AI.Agents.Context.SecurityPosture.StopText, StringComparison.Ordinal)
            ? null
            : s.BlockedReason.Trim();

        // "By you" and Resume only for the owner's stop from Settings; any other interrupt is not Settings' to resume.
        return s.StoppedByOwner
            ? Banner(
                "Ino is stopped by you",
                reason ?? "Ino starts no flows and takes no turns until you resume it.",
                tone: "warning",
                action: Button("Resume in Settings", Icons.Play)
                    .Small()
                    .Key(StoppedBannerKey + ":resume")
                    .WithIntent(IntentKind.OpenWindow, "os://window/settings?section=danger")
                    .ToButton(),
                key: StoppedBannerKey)
            : Banner(
                "Ino is stopped",
                reason ?? "Ino starts no flows and takes no turns while an interrupt holds it.",
                tone: "warning",
                key: StoppedBannerKey);
    }

    private static Node RenderSpecialistBanner(InoAppState s, InoConversationHeader? header)
    {
        var titleRow = new List<Node>(2) { Heading(s.Title, 3) };
        if (!string.IsNullOrWhiteSpace(s.ActiveSpecialistHandle))
        {
            titleRow.Add(MutedText(s.ActiveSpecialistHandle));
        }

        var headerChildren = new List<Node>(3) { HStack(Space.Sm, [.. titleRow]) };
        if (!string.IsNullOrWhiteSpace(s.ActiveSpecialistDescription))
        {
            headerChildren.Add(MutedText(s.ActiveSpecialistDescription));
        }

        var hasMessages = header is { HasMessages: true };
        if (!hasMessages && s.SpecialistStarters is { Length: > 0 })
        {
            var starterButtons = s.SpecialistStarters
                .Select((starter, index) => Button(starter)
                    .Key($"starter:{index}")
                    .Small()
                    .Sends(new InoSend(Message: starter))
                    .ToNode())
                .ToArray();
            headerChildren.Add(HStack(Space.Sm, starterButtons));
        }

        return Surface(SurfaceKind.Acrylic)
            .Style(Mix.Style().Tone(UiTone.Elevated).Padding(12).Radius(14))[
            VStack(Space.Xs, [.. headerChildren])
        ];
    }

    private static Node RenderSpecialistAuthoringPanel(InoAppState s)
    {
        var isImport = string.Equals(s.SpecialistPanelMode, "import", StringComparison.Ordinal);
        var children = new List<Node>(4)
        {
            HStack(Space.Sm)[
                Heading(isImport ? "Import SKILL.md Specialist" : "New Custom Specialist", 3),
                Button("Close", "x")
                    .Small()
                    .Key("ino:specialist-panel-close")
                    .Sends(new InoToggleSpecialistPanel(null))
                    .ToNode()
            ],
            MutedText(isImport
                ? "Paste or upload a SKILL.md file to create a least-privilege custom specialist bot in Unified Messenger."
                : "Create a custom specialist bot with a unique @handle, curated least-privilege contracts, optional MCP tool sources, and optional isolated memory."),
        };
        if (!string.IsNullOrWhiteSpace(s.SpecialistError))
        {
            children.Add(Text(s.SpecialistError));
        }

        return Surface(SurfaceKind.Acrylic)
            .Style(Mix.Style().Tone(UiTone.Elevated).Padding(14).Radius(16))[
            VStack(Space.Sm, [.. children])
        ];
    }

    internal static Node? BuildWaitingChoice(InoAppState s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var askTask = s.ActiveTasks.FirstOrDefault(static t =>
            string.Equals(t.Status, "needs-you", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(t.AskQuestion)
            && t.AskOptions is { Length: >= 2 });
        if (askTask is null)
        {
            return null;
        }

        // While the user clicked "Chat about this", release the composer without losing the pending choice.
        if (string.Equals(s.ChattingAboutChoiceTaskId, askTask.TaskId, StringComparison.Ordinal))
        {
            return null;
        }

        var count = Math.Min(9, askTask.AskOptions.Length);
        var options = new ChoiceOptionNode[count];
        for (var i = 0; i < count; i++)
        {
            var label = askTask.AskOptions[i];
            var detail = askTask.AskRecommendedIndex == i ? "Recommended" : null;
            var pick = WithRootTarget(Button(label)
                .Key($"task-ask:{askTask.TaskId}:{i}")
                .Sends(new InoAnswerTaskAsk(askTask.TaskId, label, i, askTask.ConfirmationPlanId))
                .ToButton());
            options[i] = new ChoiceOptionNode(label, detail, pick);
        }

        return new ChoiceCardNode($"task-ask:{askTask.TaskId}", askTask.AskQuestion!, options);
    }

    internal static JobCardNode RenderTaskJobCard(InoTaskSummary task)
    {
        ArgumentNullException.ThrowIfNull(task);
        var (jobStatus, stepStatus, progress) = task.Status.ToLowerInvariant() switch
        {
            "completed" or "done" => ("done", "done", 1.0),
            "failed" or "error" => ("error", "failed", 1.0),
            "needs-you" => ("running", "waiting", 0.55),
            "queued" => ("running", "waiting", 0.15),
            _ => ("running", "running", 0.5),
        };

        var hasArtifact = !string.IsNullOrWhiteSpace(task.ArtifactUri) || !string.IsNullOrWhiteSpace(task.FlowId);
        Button? openArtifact = hasArtifact
            ? Button("Open artifact", "external-link")
                .Small()
                .Key($"open-task-artifact:{task.TaskId}")
                .Sends(new InoOpenDrawer(
                    ArtifactId: task.TaskId,
                    FlowId: task.FlowId,
                    Title: string.IsNullOrWhiteSpace(task.ArtifactLabel) ? task.Title : task.ArtifactLabel,
                    LiveViewPath: task.ArtifactUri,
                    Kind: InoCards.IsEngineerFlowId(task.FlowId)
                        ? InoDrawerArtifact.EngineerPrKind
                        : (!string.IsNullOrWhiteSpace(task.FlowId) ? "code-orchestration" : "artifact")))
                .ToButton()
            : null;

        return new JobCardNode(
            task.Title,
            [new JobStepNode(task.Status == "needs-you" ? "Needs your answer" : task.Title, stepStatus, task.Summary)],
            Progress: progress,
            Status: jobStatus,
            ResultText: task.Summary,
            OpenArtifact: openArtifact);
    }

    internal static JobCardNode RenderCodeOrchestrationJobCard(InoDrawerArtifact artifact)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        var stepStatus = artifact.Status switch
        {
            "done" => "done",
            "failed" => "failed",
            _ => "running",
        };
        var progress = artifact.Status switch
        {
            "done" => 1.0,
            "failed" => 1.0,
            _ => 0.6,
        };
        var steps = new JobStepNode[]
        {
            new("Compile & sanitize script", "done"),
            new("Run in sandbox", stepStatus, artifact.ExecutionTarget),
        };
        var openButton = WithRootTarget(Button("Open artifact", "external-link")
            .Small()
            .Key($"open-artifact:{artifact.Id}")
            .Sends(new InoOpenDrawer(
                ArtifactId: artifact.Id,
                FlowId: artifact.FlowId,
                Title: artifact.Title,
                LiveViewPath: artifact.LiveViewPath,
                Kind: artifact.Kind))
            .ToButton());

        return new JobCardNode(
            artifact.Title,
            steps,
            Progress: progress,
            Status: artifact.Status,
            ResultText: artifact.Summary,
            OpenArtifact: openButton);
    }

    internal static Node RenderArtifactDrawer(
        InoAppState s,
        InoDrawerArtifact artifact,
        Func<string, KanbanProps, Node>? kanban = null,
        Func<string, CheckBoxProps, Node>? checkBox = null,
        ConversationView? view = null,
        string? hostBrainId = null)
        => RenderArtifactDrawer(s, artifact, kanban, checkBox, view is not null ? InoConversationHeader.FromView(view) : s.ActiveThreadHeader, hostBrainId);

    internal static Node RenderArtifactDrawer(
        InoAppState s,
        InoDrawerArtifact artifact,
        Func<string, KanbanProps, Node>? kanban,
        Func<string, CheckBoxProps, Node>? checkBox,
        InoConversationHeader? threadHeader,
        string? hostBrainId = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(artifact);

        var isEngineerPr = string.Equals(artifact.Kind, InoDrawerArtifact.EngineerPrKind, StringComparison.Ordinal);

        var statusKind = artifact.Status switch
        {
            "done" => StatusKind.Done,
            "failed" => StatusKind.Error,
            "waiting" => StatusKind.NeedsYou,
            _ => StatusKind.Working,
        };
        var statusLabel = artifact.Status switch
        {
            "done" => "Done",
            "failed" => "Failed",
            "waiting" => "Awaiting Approval",
            _ => "Working",
        };

        var activeTab = InoAppState.SupportedDrawerTabs.Contains(s.DrawerTab, StringComparer.Ordinal)
            ? s.DrawerTab
            : "preview";
        var showPinnedAppsTab = threadHeader is { TrustPosture: ThreadTrustPosture.CrossBrainShared }
            || (threadHeader?.PinnedScreens?.Length ?? 0) > 0
            || string.Equals(activeTab, InoArcSidebar.DrawerTabPinnedApps, StringComparison.Ordinal);

        Node TabButton(string id, string label, string key) =>
            Button(label)
                .Small()
                .Key(key)
                .Style(OsMixStyles.FilterPill(selected: string.Equals(activeTab, id, StringComparison.Ordinal)))
                .Sends(new InoSelectDrawerTab(id))
                .ToNode();

        Node closeAction = GhostButton("Close", "x")
            .Small()
            .Key(DrawerCloseKey)
            .Sends(new InoCloseDrawer())
            .ToNode();

        if (isEngineerPr)
        {
            return RenderEngineerPrDrawer(artifact, activeTab, statusKind, statusLabel, TabButton, closeAction);
        }

        var isPinned = !string.IsNullOrWhiteSpace(artifact.PinnedAppAlias);
        var canPin = !string.IsNullOrWhiteSpace(artifact.FlowId);
        Node pinAction = isPinned
            ? PrimaryButton("Open Pinned App", "external-link")
                .Small()
                .Style(OsMixStyles.PrimaryButton(small: true))
                .Key(DrawerPinKey)
                .WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp(artifact.PinnedAppAlias!).Arg)
                .ToNode()
            : PrimaryButton("Pin as App", "pin")
                .Small()
                .Style(OsMixStyles.PrimaryButton(small: true))
                .Key(DrawerPinKey)
                .Disabled(!canPin)
                .Sends(new InoPinArtifact(artifact.FlowId, null, artifact.Title))
                .ToNode();

        var popoutTarget = !string.IsNullOrWhiteSpace(artifact.PinnedAppAlias)
            ? AppSignals.OpenApp(artifact.PinnedAppAlias).Arg
            : null;

        Node popoutAction = popoutTarget is not null
            ? GhostButton("Pop out", "external-link")
                .Small()
                .Key(DrawerPopoutKey)
                .WithIntent(IntentKind.OpenWindow, popoutTarget)
                .ToNode()
            : GhostButton("Pop out", "external-link")
                .Small()
                .Key(DrawerPopoutKey)
                .Disabled(true)
                .Tooltip("Pin as App to pop out")
                .ToNode();

        var tabNodes = new List<Node>(5)
        {
            TabButton("preview", "Preview", DrawerTabPreviewKey),
            TabButton("diff", "Diff", DrawerTabDiffKey),
            TabButton("logs", "Logs", DrawerTabLogsKey),
            TabButton(InoSquads.DrawerTabPlan, "Plan / Board", InoSquads.DrawerTabPlanKey),
        };
        if (showPinnedAppsTab)
        {
            tabNodes.Add(TabButton(InoArcSidebar.DrawerTabPinnedApps, "Pinned Apps", InoArcSidebar.DrawerTabPinnedAppsKey));
        }
        var header = VStack(Space.Xs)[
            HStack(Space.Sm)[
                Text(artifact.Title).Strong(),
                StatusPill(statusKind, statusLabel),
                closeAction
            ],
            HStack(Space.Xs, [.. tabNodes]),
            HStack(Space.Xs)[
                pinAction,
                popoutAction
            ]
        ];

        var banners = new List<Node>();
        if (isPinned)
        {
            banners.Add(Banner("Pinned as App", $"Installed '{artifact.Title}' as '{artifact.PinnedAppAlias}' in sandbox.", tone: "done"));
        }

        if (!string.IsNullOrWhiteSpace(artifact.PinError))
        {
            banners.Add(Banner("Could not pin app", artifact.PinError, tone: "error"));
        }

        Func<string, KanbanProps, Node> effectiveKanban = kanban ?? FallbackKanbanNode;
        Func<string, CheckBoxProps, Node> effectiveCheckBox = checkBox ?? FallbackCheckBoxNode;

        Node body = activeTab switch
        {
            InoArcSidebar.DrawerTabPinnedApps => InoArcSidebar.RenderPinnedAppsDrawerBody(s, threadHeader, hostBrainId),
            InoSquads.DrawerTabPlan => InoSquads.RenderSquadPlanBody(s, s.ActiveTasks, effectiveKanban, effectiveCheckBox),
            "diff" => Card("Artifact Summary & Script", artifact.Summary ?? "Compiled script and artifact changes.")
                .Style(OsMixStyles.Card())[
                Text(string.IsNullOrWhiteSpace(artifact.DiffText)
                    ? (string.IsNullOrWhiteSpace(artifact.CompiledScript) ? "No diff or script output yet." : artifact.CompiledScript)
                    : artifact.DiffText).Tabular()
            ],
            "logs" => Card("Run Logs & Scoped Contracts", artifact.ExecutionTarget is { Length: > 0 } exec ? $"Target: {exec}" : "Sandbox execution telemetry")
                .Style(OsMixStyles.Card())[
                Text(string.IsNullOrWhiteSpace(artifact.LogsText)
                    ? $"Status: {statusLabel}"
                    : artifact.LogsText).Tabular()
            ],
            _ => !string.IsNullOrWhiteSpace(artifact.LiveViewPath) && InoCards.ToLiveSlot(artifact.LiveViewPath) is { } liveSlot
                ? liveSlot
                : Card(artifact.Title, artifact.Summary ?? "Live preview will appear here once ready.")
                    .Style(OsMixStyles.Card())[
                    StatusPill(statusKind, statusLabel)
                ],
        };

        return Surface(SurfaceKind.Elevated)
            .Style(Mix.Style()
                .Tone(UiTone.Elevated)
                .Padding(12)
                .Radius(14))[
            VStack(Space.Sm, [header, .. banners, body]).Extents([-1d, .. banners.Select(static _ => -1d), 1d])
        ];
    }

    private static Node FallbackKanbanNode(string key, KanbanProps props)
        => Card(props.Title, $"{props.Cards.Count} card(s)").ToNode();

    private static Node FallbackCheckBoxNode(string key, CheckBoxProps props)
        => StatusPill(props.IsOn == true ? StatusKind.Done : StatusKind.Idle, props.Label);

    private static Node RenderEngineerPrDrawer(
        InoDrawerArtifact artifact,
        string activeTab,
        StatusKind statusKind,
        string statusLabel,
        Func<string, string, string, Node> tabButton,
        Node closeAction)
    {
        var hasValidPrUrl = InoCards.TryNormalizeHttpsPullRequestUrl(artifact.PullRequestUrl, out var validPrUrl);
        var hasSha = !string.IsNullOrWhiteSpace(artifact.CandidateSha);
        var canApprove = !hasValidPrUrl
            && !string.IsNullOrWhiteSpace(artifact.FlowId)
            && string.Equals(artifact.Status, "waiting", StringComparison.Ordinal)
            && artifact.HasVerificationReceipt
            && artifact.BuildVerified
            && artifact.LiveVerified
            && artifact.SelfReviewPassed
            && hasSha;

        Node prAction = hasValidPrUrl
            ? PrimaryButton("Open PR on GitHub", "external-link")
                .Small()
                .Style(OsMixStyles.PrimaryButton(small: true))
                .Key(DrawerOpenPrKey)
                .Tooltip($"Copy PR URL ({validPrUrl})")
                .WithIntent(IntentKind.Copy, validPrUrl)
                .ToNode()
            : PrimaryButton("Approve & Open Draft PR", "git-pull-request")
                .Small()
                .Style(OsMixStyles.PrimaryButton(small: true))
                .Key(DrawerApprovePrKey)
                .Disabled(!canApprove)
                .Sends(new InoApproveEngineerPr(artifact.FlowId, artifact.CandidateSha))
                .ToNode();

        var shortSha = hasSha
            ? (artifact.CandidateSha!.Length <= 8 ? artifact.CandidateSha : artifact.CandidateSha[..8])
            : "pending";

        var header = VStack(Space.Xs)[
            HStack(Space.Sm)[
                Text(artifact.Title).Strong(),
                StatusPill(statusKind, statusLabel),
                StatusPill(StatusKind.Idle, $"SHA · {shortSha}")
            ],
            HStack(Space.Xs)[
                tabButton("preview", "Tournament", DrawerTabPreviewKey),
                tabButton("diff", "Diff", DrawerTabDiffKey),
                tabButton("logs", "Logs", DrawerTabLogsKey),
                prAction,
                closeAction
            ]
        ];

        var banners = new List<Node>();
        if (!artifact.SelfReviewPassed)
        {
            banners.Add(Banner(
                "Self-Review Gate Failed",
                string.IsNullOrWhiteSpace(artifact.SelfReviewSummary)
                    ? "LocalSelfReview did not pass. Approval is blocked until self-review passes."
                    : artifact.SelfReviewSummary,
                tone: "error"));
        }
        else if (!string.IsNullOrWhiteSpace(artifact.SelfReviewSummary))
        {
            banners.Add(Banner("Self-Review Passed", artifact.SelfReviewSummary, tone: "done"));
        }

        if (!string.IsNullOrWhiteSpace(artifact.ApprovalError))
        {
            banners.Add(Banner("Draft PR Approval Blocked", artifact.ApprovalError, tone: "error"));
        }

        if (hasValidPrUrl)
        {
            banners.Add(Banner("Draft PR Opened", $"SHA-locked Draft PR ready at {validPrUrl}", tone: "done"));
        }
        else if (canApprove && !string.IsNullOrWhiteSpace(artifact.ConfirmationPlanId))
        {
            banners.Add(new ApprovalCardNode(
                $"engineer-pr-approval-{artifact.ConfirmationPlanId}",
                artifact.ConfirmationPlanId!,
                "Approve & Open Draft PR",
                $"Push branch '{artifact.HeadBranch ?? "candidate"}' and open a Draft PR for commit {shortSha} on {artifact.RepoSlug ?? "os"}.",
                [
                    new ApprovalRowNode("Commit SHA", "", artifact.CandidateSha ?? shortSha),
                    new ApprovalRowNode("Repository", "", artifact.RepoSlug ?? "os"),
                    new ApprovalRowNode("Self-Review", "", artifact.SelfReviewSummary ?? "passed"),
                ],
                SystemName: "Ino",
                Status: "pending",
                CapabilityLabel: "GitHub Draft PR"));
        }

        Node body = activeTab switch
        {
            "diff" => Card(
                "Winning Unified Diff",
                $"Repository: {artifact.RepoSlug ?? "os"} · Commit: {shortSha}")
                .Style(OsMixStyles.Card())[
                Text(string.IsNullOrWhiteSpace(artifact.DiffText)
                    ? "No unified diff available yet."
                    : artifact.DiffText).Tabular()
            ],
            "logs" => Card(
                "Verification & Audit Logs",
                "Roslyn build, TRX tests, MCP probe, Playwright check, and OTel spans")
                .Style(OsMixStyles.Card())[
                Text(string.IsNullOrWhiteSpace(artifact.LogsText)
                    ? $"Status: {statusLabel}"
                    : artifact.LogsText).Tabular()
            ],
            _ => RenderEngineerTournamentTab(artifact, shortSha),
        };

        return Surface(SurfaceKind.Elevated)
            .Style(Mix.Style()
                .Tone(UiTone.Elevated)
                .Padding(12)
                .Radius(14))[
            VStack(Space.Sm, [header, .. banners, body]).Extents([-1d, .. banners.Select(static _ => -1d), 1d])
        ];
    }

    private static Node RenderEngineerTournamentTab(InoDrawerArtifact artifact, string shortSha)
    {
        var candidates = artifact.TournamentCandidates;
        var summarySubtitle = string.Create(
            CultureInfo.InvariantCulture,
            $"Repo: {artifact.RepoSlug ?? "os"} · Branch: {artifact.HeadBranch ?? "pending"} · Reviewed SHA: {shortSha}");

        var children = new List<Node>(3);
        if (!string.IsNullOrWhiteSpace(artifact.VerificationSummary))
        {
            children.Add(MutedText(artifact.VerificationSummary));
        }

        if (candidates is { Length: > 0 })
        {
            string[] columns = ["Rank", "Candidate", "Score", "Gates", "Self-Review", "Delta", "SHA", "Status"];
            IReadOnlyList<string>[] rows = [.. candidates.Select(static c =>
            {
                var rankCell = c.IsSelected ? $"#{c.Rank} Winner" : $"#{c.Rank}";
                var gates = string.Create(
                    CultureInfo.InvariantCulture,
                    $"B:{(c.BuildPassed ? "OK" : "FAIL")} T:{(c.TestsPassed ? "OK" : "FAIL")} L:{(c.LiveVerifyPassed ? "OK" : "FAIL")} O:{(c.ZeroTelemetryErrors ? "OK" : "FAIL")}");
                var selfReview = c.SelfReviewPassed
                    ? (string.IsNullOrWhiteSpace(c.SelfReviewSummary) ? "PASS" : $"PASS · {c.SelfReviewSummary}")
                    : (string.IsNullOrWhiteSpace(c.SelfReviewSummary) ? "FAIL" : $"FAIL · {c.SelfReviewSummary}");
                var sha = string.IsNullOrWhiteSpace(c.CommitSha)
                    ? "pending"
                    : (c.CommitSha.Length <= 8 ? c.CommitSha : c.CommitSha[..8]);
                return (IReadOnlyList<string>)
                [
                    rankCell,
                    c.StrategyLabel,
                    c.TotalScore.ToString(CultureInfo.InvariantCulture),
                    gates,
                    selfReview,
                    string.Create(CultureInfo.InvariantCulture, $"{c.ChangedLines} lines"),
                    sha,
                    c.Status,
                ];
            })];
            children.Add(new DataTable(
                "Candidate Tournament Scoreboard",
                columns,
                rows,
                SourceNeuronUri: artifact.FlowId,
                From: artifact.RepoSlug ?? "os"));
        }
        else
        {
            children.Add(MutedText(artifact.Summary ?? "No tournament candidates recorded yet."));
        }

        return Card("Tournament Scoreboard", summarySubtitle)
            .Style(OsMixStyles.Card())[
            VStack(Space.Sm, [.. children])
        ];
    }

    private static Button WithRootTarget(Button button)
        => button.Command is null ? button : button with { Command = button.Command with { Target = "/" } };

    private static Node[] RenderNavigationSeedNodes(InoAppState s, Rejected? departureRejection)
    {
        // A prompt refused because Ino is stopped is already said by the stopped banner; it is not a provider setup to finish.
        if (s.Blocked && departureRejection is { Rules: var rules } && rules.Contains("not_blocked", StringComparer.Ordinal))
        {
            departureRejection = null;
        }
        var hasDraft = !string.IsNullOrWhiteSpace(s.DraftPrompt);
        var hasFocus = !string.IsNullOrWhiteSpace(s.ActiveFocusTarget);
        if (departureRejection is null && !hasDraft && !hasFocus)
        {
            return [];
        }

        var nodes = new List<Node>(2);
        if (departureRejection is not null)
        {
            var message = departureRejection.Messages is { Length: > 0 } msgs && !string.IsNullOrWhiteSpace(msgs[0])
                ? msgs[0]
                : "Finish or discard provider credential setup before leaving.";
            nodes.Add(Banner("Provider setup unsaved", message, tone: "warning"));
        }

        if (hasDraft || hasFocus)
        {
            var canSend = s.ActiveRunId is null && s.Pending is null && !s.Blocked;
            var focusLabel = FormatFocusTargetLabel(s.ActiveFocusTarget);
            List<Node?> headerItems =
            [
                StatusPill(StatusKind.NeedsYou, "Ask Ino"),
                focusLabel is { Length: > 0 } ? StatusPill(StatusKind.Idle, $"Context · {focusLabel}") : null,
                hasDraft
                    ? PrimaryButton("Send Prompt", Icons.Sparkles)
                        .Small()
                        .Style(OsMixStyles.PrimaryButton(small: true).Elevation(UiElevation.Raised).Motion(UiMotion.Spring))
                        .Key(SendDraftKey)
                        .Disabled(!canSend)
                        .Sends(new InoSend(Message: s.DraftPrompt))
                        .ToNode()
                    : null,
                GhostButton("Dismiss")
                    .Small()
                    .Key(DismissDraftKey)
                    .Sends(new InoDismissDraft())
                    .ToNode(),
            ];

            nodes.Add(Surface(SurfaceKind.Acrylic)
                .Style(Mix.Style()
                    .Tone(UiTone.AccentTint)
                    .Elevation(UiElevation.Subtle)
                    .Padding(16)
                    .Radius(16))[
                VStack(Space.Xs)[
                    HStack(Space.Xs, [.. headerItems]),
                    hasDraft ? Text(SanitizePersonVisibleText(s.DraftPrompt!)).ToNode() : null
                ]
            ]);
        }

        return [.. nodes];
    }

    private static string CompactSingleLine(string raw, int maxChars)
    {
        var single = raw.ReplaceLineEndings(" ").Trim();
        return single.Length <= maxChars ? single : single[..(maxChars - 1)] + "…";
    }

    private static string SanitizePersonVisibleText(string raw)
    {
        var clean = StripNeuronUri(raw);
        clean = clean.Replace("app.ino", "Ino", StringComparison.OrdinalIgnoreCase)
            .Replace("ino.send", "send", StringComparison.OrdinalIgnoreCase)
            .Replace("InoApp", "Ino", StringComparison.Ordinal)
            .Replace("IntoChat.", string.Empty, StringComparison.Ordinal);
        return clean.Trim();
    }

    internal static string FormatFocusTargetLabel(string? rawFocus)
    {
        if (string.IsNullOrWhiteSpace(rawFocus))
        {
            return string.Empty;
        }

        var clean = StripNeuronUri(rawFocus);
        foreach (var prefix in new[] { "focus:", "node:", "window:" })
        {
            if (clean.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                clean = clean[prefix.Length..].Trim();
                break;
            }
        }

        if (clean.StartsWith("app.", StringComparison.OrdinalIgnoreCase) && clean.Length > 4)
        {
            var slug = clean[4..];
            clean = char.ToUpperInvariant(slug[0]) + slug[1..];
        }

        return SanitizePersonVisibleText(clean);
    }

    // The thread fills the height a bounded parent gives (extent 1); what sits above and below it stretches to the width (extent -1).
    private static Node Filling(Node[] above, Node thread, Node[] below)
        => VStack(Space.Md, [.. above, thread, .. below]).Extents([.. above.Select(static _ => -1d), 1d, .. below.Select(static _ => -1d)]);

    internal static bool IsVaultSecretUri(string? uri)
        => !string.IsNullOrWhiteSpace(uri) && uri.Contains("/vault/secrets", StringComparison.OrdinalIgnoreCase);

    internal static bool HasUnprojectedVaultSecretPrompt(InoAppState s, ConversationView? view = null)
        => HasUnprojectedVaultSecretPrompt(s, view is not null ? InoConversationHeader.FromView(view) : s.ActiveThreadHeader);

    internal static bool HasUnprojectedVaultSecretPrompt(InoAppState s, InoConversationHeader? header)
        => (header is null || !header.HasMessages)
            && s.Pending is null
            && s.ActiveCards.Any(static c => string.Equals(c.Kind, "secret", StringComparison.Ordinal) && IsVaultSecretUri(c.SourceNeuronUri));

    internal static ActivityNode ToActivityNode(InoActivity a)
    {
        var (visual, detail) = ResolveActivityPresentation(a);
        return new ActivityNode(a.Id, visual.Label, a.Error is { Length: > 0 } ? "failed" : "done", detail, visual.IconKey, visual.Category);
    }

    private static string ConversationStatusOf(InoAppState s)
        => s.Blocked || string.Equals(s.Status, InoModel.Paused, StringComparison.Ordinal) ? "paused"
            : s.ActiveRunId is not null || s.Pending is not null || string.Equals(s.Status, InoModel.Working, StringComparison.Ordinal) ? "working"
            : s.Error is not null || string.Equals(s.Status, InoModel.Failed, StringComparison.Ordinal) ? "failed"
            : "ready";

    public static ModelCard? ResolveModel(string? model)
        => KnownModels.Find(model);

    public static VisualDescriptor ResolveApprovalVisual(string? sourceOrSubject)
        => VisualCatalog.ForApproval(sourceOrSubject);

    public static VisualDescriptor ResolveActivityVisual(InoActivity activity)
        => ResolveActivityPresentation(activity).Visual;

    public static (VisualDescriptor Visual, string? Detail) ResolveActivityPresentation(InoActivity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        var rawResult = StripNeuronUri(activity.Error ?? activity.Result);
        var resultDetail = string.IsNullOrWhiteSpace(rawResult) ? null : rawResult;

        if (string.IsNullOrWhiteSpace(activity.Title))
        {
            return (new VisualDescriptor("Tool call", "capability:studio", "#64748B", "Tool"), resultDetail);
        }

        var clean = StripNeuronUri(activity.Title);
        if (clean.IndexOf(" · ", StringComparison.Ordinal) is > 0 and var sep)
        {
            var head = clean[..sep].Trim();
            var tail = clean[(sep + 3)..].Trim();
            if (VisualCatalog.TryForContract(head, out var preformatted))
            {
                return (preformatted, CombineActivityDetail(string.IsNullOrWhiteSpace(tail) ? null : tail, resultDetail));
            }
        }

        if (VisualCatalog.TryForContract(clean, out var direct))
        {
            var action = ExtractMethodSuffix(clean, direct.Label);
            return (direct, CombineActivityDetail(action, resultDetail));
        }

        var fallback = clean switch
        {
            "neurons_search" => new VisualDescriptor("Capability Search", "capability:studio", "#6366F1", "Studio"),
            "neurons_list" => new VisualDescriptor("Capability List", "capability:studio", "#6366F1", "Studio"),
            "neurons_context" => new VisualDescriptor("Brain Context", "brand:intochat", "#6366F1", "Studio"),
            _ => new VisualDescriptor(StripInternalToolLabel(clean), "capability:studio", "#64748B", "Tool"),
        };
        return (fallback, resultDetail);
    }

    private static string? CombineActivityDetail(string? action, string? result)
        => (action, result) switch
        {
            ({ Length: > 0 } a, { Length: > 0 } r) => $"{a} · {r}",
            ({ Length: > 0 } a, _) => a,
            (_, { Length: > 0 } r) => r,
            _ => null,
        };

    private static string? ExtractMethodSuffix(string rawTitle, string resolvedLabel)
    {
        var lastDot = rawTitle.LastIndexOf('.');
        if (lastDot < 0 || lastDot + 1 >= rawTitle.Length) { return null; }
        var candidate = rawTitle[(lastDot + 1)..].Trim();
        if (!candidate.Any(char.IsUpper) || VisualCatalog.TryForContract(candidate, out _)) { return null; }
        if (candidate.EndsWith("Async", StringComparison.Ordinal) && candidate.Length > 5) { candidate = candidate[..^5]; }
        if (candidate.StartsWith("Get", StringComparison.Ordinal) && candidate.Length > 3 && char.IsUpper(candidate[3])) { candidate = candidate[3..]; }
        var humanized = HumanizeMethodName(candidate);
        return string.IsNullOrWhiteSpace(humanized) || string.Equals(humanized, resolvedLabel, StringComparison.OrdinalIgnoreCase) ? null : humanized;
    }

    private static string HumanizeMethodName(string method)
    {
        var sb = new StringBuilder(method.Length + 4);
        for (var i = 0; i < method.Length; i++)
        {
            var c = method[i];
            if (i > 0 && char.IsUpper(c) && (char.IsLower(method[i - 1]) || char.IsDigit(method[i - 1]))) { sb.Append(' '); }
            sb.Append(c);
        }

        return sb.ToString().Trim();
    }

    private static string StripInternalToolLabel(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) { return "Tool call"; }
        var clean = StripNeuronUri(title);
        return clean.Contains("IntoChat.", StringComparison.Ordinal) && clean.LastIndexOf('.') is >= 0 and var dot && dot + 1 < clean.Length
            ? clean[(dot + 1)..]
            : clean.Contains("IntoChat.", StringComparison.Ordinal) ? "Tool call" : clean;
    }

    internal static bool ShouldShowModelSetup(InoAppState s) => s.Error?.Code is "no-provider" or "provider-rejected-key";

    internal static Node[] RenderModelSetupNodes(InoAppState s, DeviceView? device = null)
    {
        var liveLocal = InoModelSetup.InstalledLocalModels(device);
        var localModels = liveLocal.Length > 0
            ? liveLocal
            : s.DetectedLocalModels is { Length: > 0 } list
                ? list
                : s.DetectedLocalModel is { Length: > 0 } single
                    ? [single]
                    : [];
        var preferredLocal = liveLocal.Length > 0 ? liveLocal[0] : s.DetectedLocalModel;
        ChoiceOptionNode[] options =
        [
            .. localModels.Take(3).Select(static m => new ChoiceOptionNode($"Local Ollama · {m}", "Ready on this machine")),
            new("OpenAI", "Cloud API key in Secure store"),
            new("Anthropic", "Cloud API key in Secure store"),
            new("Google Gemini", "Cloud API key in Secure store"),
            new("OpenRouter", "Cloud API key in Secure store"),
        ];

        var activeDownload = device?.Queue.FirstOrDefault(static q => q.State is InstallState.Downloading or InstallState.Queued or InstallState.Verifying);
        var subtitle = activeDownload is not null
            ? $"Preparing local model {activeDownload.Model.Value} ({activeDownload.State.ToString().ToLowerInvariant()}){(activeDownload.Percent > 0 ? $" · {(int)Math.Round(activeDownload.Percent)}%" : "")}. You can also paste a cloud API key below."
            : !string.IsNullOrWhiteSpace(s.ActiveModelDownloadNote)
                ? s.ActiveModelDownloadNote
                : preferredLocal is { Length: > 0 } local
                    ? $"Local Ollama model {local} was detected on this machine, or paste a provider API key below."
                    : "Start local Ollama or paste an OpenAI, Anthropic, Google, or OpenRouter API key below.";
        Node? useLocal = preferredLocal is { Length: > 0 } preferred
            ? PrimaryButton($"Use local model ({preferred})", "cpu")
                .Style(OsMixStyles.HeroCta())
                .Key(UseLocalKey)
                .Sends(new InoUseLocalModel(Model: preferred))
                .ToNode()
            : null;

        return
        [
            new ChoiceCardNode("model-setup-choice", "Choose a model source", options),
            Card("Connect a model", subtitle)
                .Style(OsMixStyles.Card(elevated: true))[
                useLocal,
                SecretField(ProviderCredentialField, "Paste API key and press Enter to save").Key(ProviderCredentialKey).Sends(new InoSaveProvider())
            ],
        ];
    }

    internal static Node RenderApproval(Approval approval)
    {
        var visual = ResolveApprovalVisual(approval.Subject);
        return new ApprovalCardNode(
            $"approval-{approval.PlanId}", approval.PlanId, approval.Title, approval.Detail,
            [new ApprovalRowNode("Subject", "", approval.Subject)],
            SystemName: "Ino", Status: "pending",
            Icon: visual.IconKey, CapabilityLabel: visual.Label);
    }

    public static string StripNeuronUri(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri)) { return string.Empty; }
        var text = uri.Trim();
        if (text.StartsWith("neuron://", StringComparison.OrdinalIgnoreCase))
        {
            var afterScheme = text["neuron://".Length..];
            var slash = afterScheme.IndexOf('/');
            text = slash >= 0 && slash + 1 < afterScheme.Length ? afterScheme[(slash + 1)..] : afterScheme;
        }

        return BareScopeRegex().Replace(ParenScopeRegex().Replace(PipeScopeRegex().Replace(text, ""), ""), "").Trim();
    }

    [GeneratedRegex(@"\s*\|\s*scope:[^\s\)]*", RegexOptions.IgnoreCase)]
    private static partial Regex PipeScopeRegex();

    [GeneratedRegex(@"\s*\(scope:[^\)]*\)", RegexOptions.IgnoreCase)]
    private static partial Regex ParenScopeRegex();

    [GeneratedRegex(@"scope:[^\s\)]*", RegexOptions.IgnoreCase)]
    private static partial Regex BareScopeRegex();

    private static string ColumnOr(InoCard card, int index, string fallback) =>
        card.Columns is { } cols && cols.Length > index && !string.IsNullOrWhiteSpace(cols[index]) ? cols[index] : fallback;

    internal static IEnumerable<Node> RenderCardNodes(InoCard card)
    {
        switch (card.Kind)
        {
            case "slot":
                if (InoCards.ToLiveSlot(card.SourceNeuronUri) is { } directSlot) { yield return directSlot; }
                break;

            case "applet" or "unit":
                yield return Card(card.Title, card.Summary)
                    .Style(OsMixStyles.Card())[
                    HStack(Space.Sm)[
                        StatusPill(string.Equals(card.Status, "failed", StringComparison.OrdinalIgnoreCase) ? StatusKind.Error : StatusKind.Done, card.Status),
                        MutedText(StripNeuronUri(card.SourceNeuronUri)).Mono()
                    ],
                    InoCards.ToLiveSlot(card.SourceNeuronUri, string.Equals(card.Kind, "unit", StringComparison.OrdinalIgnoreCase) ? "unit" : "view")
                ];
                break;

            case "approval":
                // A tool result's card reports an approval; it never answers one. The plan is answered on the inbox approval (RenderApproval).
                var cardApprovalVisual = ResolveApprovalVisual(StripNeuronUri(card.SourceNeuronUri));
                yield return new ApprovalCardNode(
                    $"card-{card.Id}", card.Id, card.Title, card.Summary,
                    [
                        new ApprovalRowNode("Status", "pending", card.Status),
                        new ApprovalRowNode("Source", "local", StripNeuronUri(card.SourceNeuronUri)),
                        new ApprovalRowNode("Scope", "ino", StripNeuronUri(card.EffectiveScopeUri)),
                    ],
                    SystemName: "Ino",
                    Status: card.Status,
                    SourceNeuronUri: StripNeuronUri(card.SourceNeuronUri),
                    Icon: cardApprovalVisual.IconKey,
                    CapabilityLabel: cardApprovalVisual.Label);
                break;

            case "choice":
                yield return new ChoiceCardNode(
                    card.Id, card.Title,
                    [new ChoiceOptionNode("Primary Workspace", "circles/enterprise"), new ChoiceOptionNode("Executive Board Group", "circles/board")],
                    PickedIndex: card.Status == "approved" ? 0 : null);
                break;

            case "draft":
                yield return new DraftCardNode(
                    card.Id, "email", "user@intochat.os", "team@intochat.os", card.Summary,
                    Subject: card.Title, Status: card.Status == "approved" ? "sent" : card.Status);
                break;

            case "secret":
                var savedSource = IsVaultSecretUri(card.SourceNeuronUri) ? card.SourceNeuronUri : StripNeuronUri(card.SourceNeuronUri);
                yield return new SecretCardNode(
                    card.Title, card.Summary,
                    SavedIn: string.IsNullOrWhiteSpace(savedSource) ? "Secure Vault" : $"Secure Vault ({savedSource})",
                    Status: card.Status == "approved" ? "saved" : card.Status,
                    Enter: PrimaryButton("Save to vault", Icons.KeyRound).Small().Key("enter-secret").WithIntent(IntentKind.OpenWindow, "os://window/secure").ToButton());
                break;

            case "app-install":
                yield return new RecordCardNode(
                    "Smart App Manifest", card.Title,
                    [
                        new RecordFieldNode("Publisher", "IntoChat OS (Verified)"),
                        new RecordFieldNode("Capabilities", "Files (read), Postgres (read)"),
                        new RecordFieldNode("Status", card.Status),
                    ],
                    Subtitle: card.Summary, LinkLabel: "Review & Install",
                    Open: PrimaryButton("Review & Install").Small().Key("review-install").WithIntent(IntentKind.OpenWindow, "os://sheet/install").ToButton());
                break;

            case "node":
                if (!string.IsNullOrWhiteSpace(card.Node) && InoNodeCard.TryRead(card.Node, out var parsedNode, out _))
                {
                    yield return Card(card.Title, card.Summary).Style(OsMixStyles.Card())[parsedNode];
                }
                break;

            case "table" when card.Columns is { Length: > 0 } cols && card.Rows is { Length: > 0 } rows:
                yield return new DataTable(card.Title, cols, rows.Select(static r => (IReadOnlyList<string>)r).ToArray(), StripNeuronUri(card.SourceNeuronUri), From: "Postgres");
                break;

            case "chart" when card.ChartPoints is { Length: > 0 } points:
                yield return new Chart(card.ChartKind ?? "bar", card.Title, points.Select(static pt => new ChartPointNode(pt.Label, pt.Value)).ToArray(), SeriesName: "Current", SourceNeuronUri: StripNeuronUri(card.SourceNeuronUri), From: "Postgres", Prefix: "€");
                break;

            case "markdraw":
                var activeDoc = ColumnOr(card, 0, "/work/architecture.markdraw");
                var format = ColumnOr(card, 1, "markdraw");
                var rev = int.TryParse(ColumnOr(card, 2, "1"), out var parsedRev) ? parsedRev : 1;
                var content = ColumnOr(card, 3, MarkdrawApp.DefaultArchitectureScene);
                var exportPath = card.Columns is { Length: >= 5 } && !string.IsNullOrWhiteSpace(card.Columns[4]) ? card.Columns[4] : null;
                var elements = MarkdrawSceneEngine.ParseSceneElements(content);
                List<RecordFieldNode> markdrawFields =
                [
                    new("Status", card.Status),
                    new("Workspace File", activeDoc),
                    new("Format", format),
                    new("Elements", $"{elements.Length} item(s) · rev {rev}"),
                ];
                if (exportPath is not null)
                {
                    markdrawFields.Add(new("Last Export", exportPath));
                }
                yield return new RecordCardNode(
                    "Markdraw · Diagram & Canvas Studio", card.Title,
                    markdrawFields,
                    Subtitle: card.Summary, LinkLabel: "Open Markdraw Studio",
                    Open: Button("Open Markdraw Studio").Small().Style(OsMixStyles.LinkAction()).Key("open-markdraw").EmitsOrIntent(AppSignals.OpenApp("markdraw", activeDoc)));
                break;

            case "engineer":
                var engRepo = ColumnOr(card, 0, "os");
                var engTopology = ColumnOr(card, 1, "1x LocalGit");
                var engStageOrSha = ColumnOr(card, 2, card.Status);
                yield return new RecordCardNode(
                    "Code Run · Multi-Worktree Pipeline", card.Title,
                    [
                        new RecordFieldNode("Status", card.Status),
                        new RecordFieldNode("Repository", engRepo),
                        new RecordFieldNode("Worktrees", engTopology),
                        new RecordFieldNode("Checkpoint", engStageOrSha),
                    ],
                    Subtitle: card.Summary,
                    LinkLabel: "Open in Drawer",
                    Open: WithRootTarget(Button("Open in Drawer", "external-link")
                        .Small()
                        .Style(OsMixStyles.LinkAction())
                        .Key($"open-run-drawer:{card.Id}")
                        .Sends(new InoOpenDrawer(ArtifactId: card.Id, FlowId: card.Id, Title: card.Title, Kind: InoDrawerArtifact.EngineerPrKind))
                        .ToButton()));
                break;

            default:
                if (IntoChat.OS.Modules.ArtCraft.ArtCraftCatalog.TryGet(card.Kind, out var studio))
                {
                    yield return new RecordCardNode(
                        $"{studio.Title} · {studio.Subtitle}", card.Title,
                        [new RecordFieldNode("Status", card.Status), new RecordFieldNode("Studio", StripNeuronUri(card.SourceNeuronUri)), new RecordFieldNode("Scope", StripNeuronUri(card.EffectiveScopeUri))],
                        Subtitle: card.Summary, LinkLabel: $"Open {studio.Title} Studio",
                        Open: Button($"Open {studio.Title} Studio").Small().Style(OsMixStyles.LinkAction()).Key($"open-{studio.Id}").EmitsOrIntent(AppSignals.OpenApp(studio.Id)));
                    yield return WebBrowser(studio.StaticWebPath, card.Title, $"{card.Id}-studio", 420, "wasm-ui");
                }
                else
                {
                    yield return new RecordCardNode(
                        card.Kind, card.Title,
                        [new RecordFieldNode("Status", card.Status), new RecordFieldNode("Source", StripNeuronUri(card.SourceNeuronUri)), new RecordFieldNode("Scope", StripNeuronUri(card.EffectiveScopeUri))],
                        Subtitle: card.Summary, LinkLabel: card.Kind == "file" ? "Open in Files" : "Open",
                        Open: card.Kind == "file" ? Button("Open in Files").Small().Style(OsMixStyles.LinkAction()).Key("open-files").EmitsOrIntent(AppSignals.OpenApp("files")) : null);
                }
                break;
        }
    }

    private static Button EmitsOrIntent(this ButtonBuilder builder, Intent intent)
        => builder.WithIntent(intent.Kind, intent.Arg).ToButton();
}
