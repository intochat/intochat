using DigitalBrain;
using DigitalBrain.UI;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Ino;

/// <summary>
/// Renders the persistent 264px Arc left sidebar, trust posture header badges,
/// and live interactive Pinned Apps drawer body for Unified Messenger (<see cref="InoApp"/>).
/// </summary>
public static class InoArcSidebar
{
    public const double SidebarWidth = 264;
    public const string DrawerTabPinnedApps = "pinned-apps";
    public const string DrawerTabPinnedAppsKey = "ino:drawer-tab-pinned-apps";
    public const string SidebarToggleKey = "ino:sidebar-toggle";
    public const string NewSplitMenuKey = "ino:new-split-menu";
    public const string HistoryToggleKey = "ino:history-toggle";
    public const string ClearTodayKey = "ino:clear-today";
    public const string OpenPinnedAppsKey = "ino:open-pinned-apps";
    public const string AddFriendKey = "ino:add-friend";
    public const string SaveBrainForFriendsKey = "ino:save-brain-for-friends";
    public const string FriendsSectionTitle = "Friends & Rooms";

    public static Node RenderSidebar(
        InoAppState s,
        ThreadShelf shelf,
        ThreadPage? archived,
        string currentId,
        string? hostBrainId = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(shelf);

        // A flush column (DESIGN.md Ino sidebar): icon actions on top, 32 px thread rows under UPPERCASE labels.
        var items = new List<Node>
        {
            HStack(Space.Xs)[
                FlexSpacer(),
                IconButton("panel-left-close", "Hide sidebar")
                    .Key(SidebarToggleKey)
                    .Sends(new InoToggleSidebar()),
                IconButton("square-pen", "New")
                    .Key(NewSplitMenuKey)
                    .Sends(new InoToggleNewMenu())
            ],
        };

        if (s.NewMenuOpen)
        {
            items.Add(RenderNewSplitMenu());
        }

        // 1. @Ino, pinned first: the one thread with the OS agent.
        items.Add(RenderInoRow(shelf, currentId));

        // 2. Friends & rooms, newest first: always shown, so adding a friend is one tap away.
        var peopleAndRooms = shelf.Entries
            .Where(static e => e.Kind is ThreadKind.DirectPerson or ThreadKind.SharedRoom && string.IsNullOrWhiteSpace(e.Folder))
            .OrderByDescending(static e => e.UpdatedAt)
            .ToArray();
        Node[] friends = peopleAndRooms.Length == 0
            ? [MutedText(IsGuestBrain(hostBrainId)
                ? "Friends live on a saved brain. Save yours to add friends."
                : "Share your friend code to start a chat.").ToNode()]
            : [.. peopleAndRooms.Select(room => RenderThreadRow(room, currentId, "room"))];
        items.Add(SettingsSection("friends", FriendsSectionTitle, friends, trailing: RenderFriendsAction(hostBrainId), flat: true));

        // 3. Other pinned threads (agents and squads; people and rooms are listed above).
        var pinnedLoose = shelf.Pinned
            .Where(static e => string.IsNullOrWhiteSpace(e.Folder) && e.Kind is not (ThreadKind.DirectPerson or ThreadKind.SharedRoom))
            .ToArray();
        if (pinnedLoose.Length > 0)
        {
            items.Add(SettingsSection("pinned", "Pinned", [.. pinnedLoose.Select(entry => RenderThreadRow(entry, currentId, "pinned"))], flat: true));
        }

        // 4. Squads & projects.
        var folderedEntries = shelf.Entries
            .Where(static e => !string.IsNullOrWhiteSpace(e.Folder))
            .GroupBy(static e => e.Folder!, StringComparer.Ordinal)
            .OrderBy(static g => g.Key, StringComparer.Ordinal)
            .ToArray();
        var unfolderedSquads = shelf.Entries
            .Where(static e => e.Kind == ThreadKind.Squad && string.IsNullOrWhiteSpace(e.Folder) && !e.IsPinned)
            .ToArray();
        foreach (var group in folderedEntries)
        {
            items.Add(SettingsSection($"folder-{group.Key}", group.Key, [.. group.Select(entry => RenderThreadRow(entry, currentId, "folder"))],
                trailing: Text($"{group.Count()}").Muted().Tabular(), flat: true));
        }
        if (unfolderedSquads.Length > 0)
        {
            items.Add(SettingsSection("squads", "Squads", [.. unfolderedSquads.Select(squad => RenderThreadRow(squad, currentId, "squad"))], flat: true));
        }

        // 5. Today.
        var today = shelf.Entries
            .Where(static e => e.Kind == ThreadKind.DirectAssistant && !e.IsPinned && string.IsNullOrWhiteSpace(e.Folder)
                && !string.Equals(e.Id, "main", StringComparison.Ordinal))
            .ToArray();
        Node[] todayRows = today.Length == 0
            ? [MutedText("No other chats today.").ToNode()]
            : [.. today.Take(20).Select(entry => RenderThreadRow(entry, currentId, "today"))];
        // Clear archives today's sessions but spares favourites, so it shows only when it has something to archive.
        items.Add(SettingsSection("today", "Today", todayRows,
            trailing: today.Any(static e => !e.IsFavourite) ? GhostButton("Clear").Small().Key(ClearTodayKey).Sends(new InoClearToday()).ToNode() : null,
            flat: true));

        // 6. History.
        var archivedCount = archived?.Total ?? 0;
        var history = new List<Node>
        {
            ThreadRow(HistoryToggleKey, "History", "archive", Sends(new InoToggleHistory()), active: s.HistoryOpen,
                unread: 0, preview: archivedCount > 0 ? $"{archivedCount} archived" : null),
        };
        if (s.HistoryOpen && archived is { Entries.Length: > 0 })
        {
            foreach (var entry in archived.Entries.Take(12))
            {
                history.Add(SettingRow($"ino:archived:{entry.Id}", DisplayTitle(entry),
                    control: GhostButton("Restore", "rotate-ccw").Key($"ino:restore:{entry.Id}").Small().Sends(new InoRestoreThread(entry.Id))));
            }
        }
        items.Add(SettingsSection("history", "Earlier", [.. history], flat: true));

        return new Column([.. items]) { Gap = 2, Padding = 10 };
    }
    internal static bool IsGuestBrain(string? hostBrainId) => GuestSurface.IsGuestPrincipal(hostBrainId?.Trim());

    // A guest brain has no cross-brain identity: its one action is saving the brain; otherwise friends live in Settings > Team.
    private static Node RenderFriendsAction(string? hostBrainId) => IsGuestBrain(hostBrainId)
        ? IconButton("save", "Save your brain to add friends")
            .Key(SaveBrainForFriendsKey)
            .WithIntent(IntentKind.OpenWindow, "os://window/save-brain")
        : IconButton("user-plus", "Add a friend")
            .Key(AddFriendKey)
            .WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp("settings", "friends").Arg);
    private static Node RenderNewSplitMenu() =>
        Surface(SurfaceKind.Elevated)
            .Style(Mix.Style().Tone(UiTone.Elevated).Padding(8).Radius(12))[
            VStack(Space.Xxs)[
                Button("New chat", Icons.Plus)
                    .Small()
                    .Key(InoView.NewKey)
                    .Sends(new InoNew())
                    .ToNode(),
                Button("New squad", "users")
                    .Small()
                    .Key("ino:menu-new-squad")
                    .Sends(new InoCreateSquad("New Squad", ["ino"]))
                    .ToNode(),
                Button("New encrypted room", "message-square-plus")
                    .Small()
                    .Key("ino:menu-new-room")
                    .Sends(new InoCreateRoom("New Room", "SharedRoom"))
                    .ToNode(),
                Button("Invite / redeem friend code", "user-plus")
                    .Small()
                    .Key("ino:menu-add-friend")
                    .WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp("settings", "friends").Arg)
                    .ToNode(),
                Button("New specialist", Icons.Sparkles)
                    .Small()
                    .Key("ino:new-specialist")
                    .Sends(new InoToggleSpecialistPanel("new"))
                    .ToNode(),
                Button("Import SKILL.md", "upload")
                    .Small()
                    .Key("ino:import-skill")
                    .Sends(new InoToggleSpecialistPanel("import"))
                    .ToNode()
            ]
        ];

    public const string InoRowKey = "ino:pinned-ino";

    // @Ino, pinned first, with its latest line.
    private static Node RenderInoRow(ThreadShelf shelf, string currentId)
    {
        const string main = "main";
        var entry = shelf.Entries.Concat(shelf.Pinned).Concat(shelf.Favourites)
            .FirstOrDefault(static e => string.Equals(e.Id, main, StringComparison.Ordinal));
        return ThreadRow(
            InoRowKey,
            "Ino",
            "messages-square",
            Sends(new InoSwitchConversation(main)),
            preview: entry?.Preview,
            active: string.Equals(currentId, main, StringComparison.Ordinal),
            unread: entry?.UnreadCount ?? 0,
            pinned: true);
    }

    private static Node RenderThreadRow(ThreadEntry entry, string currentId, string section) => ThreadRow(
        $"session-{section}-{entry.Id}",
        DisplayTitle(entry),
        IconFor(entry),
        Sends(new InoSwitchConversation(entry.Id)),
        preview: entry.Preview,
        active: string.Equals(entry.Id, currentId, StringComparison.Ordinal),
        unread: entry.UnreadCount,
        pinned: entry.IsPinned);
    public static Node RenderTrustHeader(InoAppState s, ConversationView? view)
        => RenderTrustHeader(s, view is not null ? InoConversationHeader.FromView(view) : s.ActiveThreadHeader);

    public static Node RenderTrustHeader(InoAppState s, InoConversationHeader? header)
    {
        ArgumentNullException.ThrowIfNull(s);
        var items = new List<Node>();

        if (s.SidebarCollapsed)
        {
            items.Add(GhostButton("Sidebar", "panel-left-open")
                .Small()
                .Key(SidebarToggleKey)
                .Sends(new InoToggleSidebar())
                .ToNode());
        }

        var isShared = header is { TrustPosture: ThreadTrustPosture.CrossBrainShared };
        if (isShared)
        {
            items.Add(StatusWord(StatusKind.Done, "End-to-end encrypted"));
            var pinnedCount = header?.PinnedScreens?.Length ?? 0;
            items.Add(GhostButton(pinnedCount > 0 ? $"Pinned apps ({pinnedCount})" : "Pinned apps", "pin")
                .Small()
                .Key(OpenPinnedAppsKey)
                .Sends(new InoOpenPinnedApps())
                .ToNode());
        }
        return HStack(Space.Xs, [.. items]);
    }

    public static Node RenderPinnedAppsDrawerBody(InoAppState s, ConversationView? view, string? hostBrainId)
        => RenderPinnedAppsDrawerBody(s, view is not null ? InoConversationHeader.FromView(view) : s.ActiveThreadHeader, hostBrainId);

    public static Node RenderPinnedAppsDrawerBody(InoAppState s, InoConversationHeader? header, string? hostBrainId)
    {
        ArgumentNullException.ThrowIfNull(s);
        var pinned = header?.PinnedScreens ?? [];
        if (pinned.Length == 0)
        {
            return Card("Pinned Apps", "No [Shareable] mini-apps are pinned in this room yet.")
                .Style(OsMixStyles.Card())[
                MutedText("Pin a [Shareable] mini-app like Shared Checklist to collaborate live with everyone seated in this room.")
            ];
        }

        var cards = new List<Node>(pinned.Length);
        foreach (var screen in pinned)
        {
            var viewTarget = BuildPinnedScreenViewTarget(screen, hostBrainId);
            var liveSlot = viewTarget is not null ? InoCards.ToLiveSlot(viewTarget) : null;
            cards.Add(Card(
                HumanizeScreenType(screen.ScreenType),
                $"Live [Shareable] mini-app · {screen.ScreenType}/{screen.ScreenKey}")
                .Style(OsMixStyles.Card())[
                (Node?)liveSlot ?? MutedText($"Live view unavailable for {screen.ScreenType}/{screen.ScreenKey}.")
            ]);
        }

        return VStack(Space.Sm, [.. cards]);
    }

    internal static string? BuildPinnedScreenViewTarget(PinnedScreen screen, string? hostBrainId)
    {
        if (string.IsNullOrWhiteSpace(hostBrainId) || !BrainId.IsValid(hostBrainId.Trim()))
        {
            return null;
        }
        var brainId = new BrainId(hostBrainId.Trim());
        var slug = screen.ScreenType.StartsWith("app.", StringComparison.Ordinal)
            ? screen.ScreenType["app.".Length..]
            : screen.ScreenType;
        var appRef = IntoChat.OS.Host.Primitives.AppRef.Of(brainId, slug);
        return string.IsNullOrWhiteSpace(screen.ScreenKey) || string.Equals(screen.ScreenKey, "default", StringComparison.Ordinal)
            ? appRef.ViewKey
            : $"{appRef.Key}/{screen.ScreenKey}/view";
    }

    private static string HumanizeScreenType(string screenType) => screenType switch
    {
        "room.checklist" => "Shared Checklist",
        _ => screenType,
    };

    private static string DisplayTitle(ThreadEntry entry)
        => string.IsNullOrWhiteSpace(entry.Title)
            ? $"Chat · {entry.Id[..Math.Min(8, entry.Id.Length)]}"
            : entry.Title.Trim();


    private static string IconFor(ThreadEntry entry) => entry.Kind switch
    {
        ThreadKind.Squad => "users",
        ThreadKind.DirectPerson => "user",
        ThreadKind.SharedRoom => "messages-square",
        _ => Icons.Sparkles,
    };
}
