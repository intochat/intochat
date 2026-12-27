using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Software.Spaces.Contracts;
using IntoChat.Telemetry;
using Orleans;
using Orleans.Runtime;
using UiSpace = IntoChat.Sdk.UI.Kit.Space;

namespace IntoChat.Software.Spaces.Internal;

[GenerateSerializer, Alias("spaces.ui-message")]
internal sealed record SpaceChatMessage(
    [property: Id(0)] string Id,
    [property: Id(1)] string ChannelId,
    [property: Id(2)] string Sender,
    [property: Id(3)] string Body,
    [property: Id(4)] bool IsRoomAssistant = false);

[GenerateSerializer, Alias("spaces.screen-state")]
internal sealed record SpacesScreenState(
    [property: Id(0)] string ActiveSpaceId = "intochat-core",
    [property: Id(1)] string ActiveChannelId = "#design-v5",
    [property: Id(2)] string DraftMessage = "",
    [property: Id(3)] bool InviteModalOpen = false,
    [property: Id(4)] string? InviteLink = null,
    [property: Id(5)] string? InviteCode = null,
    [property: Id(6)] SpaceChatMessage[]? Messages = null,
    [property: Id(7)] string? StatusBanner = null)
{
    public SpacesScreenState() : this("intochat-core", "#design-v5", "", false, null, null, null, null) { }
}

[Signal("spaces.open")]
public sealed record SpacesOpen(string? ChannelId = null) : Signal;

[Signal("spaces.ui.select-space")]
public sealed record SpacesSelectServer(string? Value = null) : Signal;

[Signal("spaces.ui.select-channel")]
public sealed record SpacesSelectChannel(string ChannelId) : Signal;

[Signal("spaces.ui.set-draft")]
public sealed record SpacesSetDraft(string? Value = null) : Signal;

[Signal("spaces.ui.send-message")]
public sealed record SpacesSendMessage(string? Body = null) : Signal;

[Signal("spaces.ui.open-invite")]
public sealed record SpacesOpenInviteModal : Signal;

[Signal("spaces.ui.close-invite")]
public sealed record SpacesCloseInviteModal : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(SpacesScreenState))]
[JsonSerializable(typeof(SpaceChatMessage))]
internal sealed partial class SpacesScreenJsonContext : JsonSerializerContext;

[GrainType("app.spaces")]
[OwnerSurface]
[Screen("app.spaces", Title = "Spaces", Icon = "users", Category = "Social", Dock = 9)]
internal sealed class SpacesScreen(
    [PersistentState("spaces-screen-v5", "brain-state")] IPersistentState<SpacesScreenState> state,
    SpaceInviteSigner inviteSigner,
    TimeProvider? clock = null)
    : Screen<SpacesScreenState>(state), ISpacesScreen
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private static readonly string[] TextChannels = ["#general", "#design-v5", "#architecture"];

    private static readonly SpaceChatMessage[] DefaultMessages =
    [
        new("msg-1", "#design-v5", "Maya · Design", "Uploaded the UI v5 56-node token parity checklist for Slice 08."),
        new("msg-2", "#design-v5", SharedRoomAgentPolicy.DefaultRoomDisplayName, "Scoped to #design-v5 (SharedRoomOnly). Ready to summarize room threads without accessing private brains.", IsRoomAssistant: true),
        new("msg-3", "#general", "Alex · Systems", "SQLite WAL durability tests are green across all software packages."),
        new("msg-4", "#architecture", "Owner", "Zero peer-software ProjectReferences enforced by Architecture ratchets."),
    ];

    static SpacesScreen()
    {
        RuntimeProtocol.Register(SpacesScreenJsonContext.Default);
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<SpacesScreen>(
        "spaces",
        "1.6.0",
        description: "Slack/Discord-style encrypted Spaces with #channels, Voice Huddles, signed E2EE invites, and SharedRoomOnly Room Assistant.",
        operations:
        [
            new("open", "Open Spaces on the active server and channel."),
        ]);

    public View Render() => Preview(State);

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        if (State.Messages is not { Length: > 0 })
        {
            await Show(State with { Messages = DefaultMessages });
        }
    }

    protected override View Render(SpacesScreenState s)
    {
        var messages = s.Messages is { Length: > 0 } stored ? stored : DefaultMessages;
        var channelMessages = messages
            .Where(m => string.Equals(m.ChannelId, s.ActiveChannelId, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var railNodes = new List<Node>
        {
            Ui.Tabs(
                "tabs:space-servers",
                s.ActiveSpaceId,
                [
                    new TabStripItem("intochat-core", "IntoChat Core"),
                    new TabStripItem("design-guild", "Design Guild"),
                ],
                new SpacesSelectServer()),
            Ui.Button("btn:invite-people", "Invite People", Sends(new SpacesOpenInviteModal()), icon: "user-plus", variant: ButtonVariant.Primary),
            new Divider("TEXT CHANNELS"),
        };
        foreach (var ch in TextChannels)
        {
            railNodes.Add(Ui.Button(
                $"btn:channel:{ch.TrimStart('#')}",
                ch,
                Sends(new SpacesSelectChannel(ch)),
                icon: "hash",
                variant: string.Equals(ch, s.ActiveChannelId, StringComparison.OrdinalIgnoreCase) ? ButtonVariant.Primary : ButtonVariant.Ghost));
        }

        railNodes.Add(new Divider("VOICE HUDDLES"));
        railNodes.Add(Ui.Button("btn:huddle:standup", "Daily Standup", new Intent(IntentKind.OpenWindow, "calls"), icon: "volume-2", variant: ButtonVariant.Secondary));
        railNodes.Add(Ui.Button("btn:huddle:design", "Design Pairing", new Intent(IntentKind.OpenWindow, "calls"), icon: "volume-2", variant: ButtonVariant.Ghost));
        var serverRail = Ui.VStack(UiSpace.Sm, [.. railNodes]);

        var feedNodes = new List<Node>
        {
            Ui.HStack(
                UiSpace.Sm,
                new Heading(s.ActiveChannelId, Level: 2, Subtitle: $"Server: {s.ActiveSpaceId}"),
                new StatusPill(StatusKind.Done, "Room Assistant · SharedRoomOnly")),
        };

        if (!string.IsNullOrWhiteSpace(s.StatusBanner))
        {
            feedNodes.Add(new StatusPill(StatusKind.Done, s.StatusBanner));
        }

        foreach (var msg in channelMessages)
        {
            feedNodes.Add(new Panel(
                $"msg:{msg.Id}",
                [
                    Ui.VStack(
                        UiSpace.Xs,
                        Ui.HStack(
                            UiSpace.Xs,
                            new Badge(msg.Sender, msg.IsRoomAssistant ? "info" : "neutral"),
                            msg.IsRoomAssistant ? new Badge("SharedRoomOnly", "success") : new Badge("E2EE", "neutral")),
                        new Text(msg.Body)),
                ]));
        }

        feedNodes.Add(Ui.HStack(
            UiSpace.Sm,
            Ui.TextBox(
                "textbox:space-message",
                "Message",
                new SpacesSetDraft(),
                value: s.DraftMessage,
                placeholder: $"Message {s.ActiveChannelId} (mention @Ino for SharedRoomOnly assistant)...",
                liveChange: true),
            Ui.Button("btn:send-space-message", "Send", Sends(new SpacesSendMessage()), icon: "send", variant: ButtonVariant.Primary)));

        var roster = new Panel(
            "panel:roster",
            [
                Ui.VStack(
                    UiSpace.Xs,
                    new Badge("Owner · Online", "success"),
                    new Badge($"{SharedRoomAgentPolicy.DefaultRoomDisplayName} · SharedRoomOnly", "info"),
                    new Badge("Maya · Design", "neutral"),
                    new Badge("Alex · Systems", "neutral")),
            ],
            Title: "ONLINE — 4");

        var centerAndRoster = Ui.SplitPane(
            leading: Ui.VStack(UiSpace.Sm, [.. feedNodes]),
            trailing: roster,
            ratio: 0.74);

        var mainSplit = Ui.SplitPane(
            leading: serverRail,
            trailing: centerAndRoster,
            ratio: 0.24,
            leadingExtent: 252);

        var rootNodes = new List<Node> { mainSplit };
        if (s.InviteModalOpen)
        {
            var inviteBody = Ui.VStack(
                UiSpace.Sm,
                new Text("Share this signed E2EE mesh invite link or 24-hour Friend Code. Room Assistant stays strictly SharedRoomOnly."),
                new PropertyGrid(
                    "grid:invite-details",
                    [
                        new PropertyGridRow("E2EE Invite Link", s.InviteLink ?? "Generating...", Copyable: true),
                        new PropertyGridRow("24h Friend Code", s.InviteCode ?? "IC-24H-READY", Copyable: true),
                        new PropertyGridRow("Role", "Member"),
                        new PropertyGridRow("Room Assistant Authority", "SharedRoomOnly"),
                    ]),
                Ui.HStack(
                    UiSpace.Sm,
                    Ui.Button("btn:regenerate-invite", "Regenerate 24h Link", Sends(new SpacesOpenInviteModal()), icon: "refresh-cw", variant: ButtonVariant.Secondary),
                    Ui.Button("btn:close-invite", "Done", Sends(new SpacesCloseInviteModal()), variant: ButtonVariant.Primary)));

            rootNodes.Add(new ModalOverlay(
                "modal:invite-people",
                "Invite People to Space",
                inviteBody,
                Width: 540,
                OnClose: Sends(new SpacesCloseInviteModal())));
        }

        return new View("Spaces", Ui.VStack(UiSpace.Md, [.. rootNodes]));
    }

    [On]
    public Task On(SpacesOpen msg)
    {
        var messages = State.Messages is { Length: > 0 } stored ? stored : DefaultMessages;
        var channel = string.IsNullOrWhiteSpace(msg.ChannelId) ? State.ActiveChannelId : msg.ChannelId.Trim();
        return Show(State with { ActiveChannelId = channel, Messages = messages });
    }

    [On]
    public Task On(SpacesSelectServer msg)
        => Show(State with { ActiveSpaceId = string.IsNullOrWhiteSpace(msg.Value) ? "intochat-core" : msg.Value.Trim(), InviteModalOpen = false });

    [On]
    public Task On(SpacesSelectChannel msg)
        => Show(State with { ActiveChannelId = string.IsNullOrWhiteSpace(msg.ChannelId) ? "#design-v5" : msg.ChannelId.Trim() });

    [On]
    public Task On(SpacesSetDraft msg)
        => Show(State with { DraftMessage = msg.Value ?? string.Empty });

    [On]
    public Task On(SpacesSendMessage msg)
    {
        var body = (msg.Body ?? State.DraftMessage).Trim();
        if (string.IsNullOrWhiteSpace(body)) { return Task.CompletedTask; }

        var messages = (State.Messages is { Length: > 0 } stored ? stored : DefaultMessages).ToList();
        messages.Add(new SpaceChatMessage($"msg-{Guid.NewGuid():N}"[..12], State.ActiveChannelId, "Owner", body));
        IntoChatTelemetry.SpacesMessages.Add(1, new KeyValuePair<string, object?>("channel", State.ActiveChannelId));

        if (body.Contains("@Ino", StringComparison.OrdinalIgnoreCase))
        {
            messages.Add(new SpaceChatMessage(
                $"msg-{Guid.NewGuid():N}"[..12],
                State.ActiveChannelId,
                SharedRoomAgentPolicy.DefaultRoomDisplayName,
                $"Acknowledged in {State.ActiveChannelId} (SharedRoomOnly — no private files or vault accessed).",
                IsRoomAssistant: true));
        }

        return Show(State with { Messages = [.. messages], DraftMessage = string.Empty, StatusBanner = $"Posted to {State.ActiveChannelId}." });
    }

    [On]
    public Task On(SpacesOpenInviteModal _)
    {
        var expiresAt = _clock.GetUtcNow().AddHours(24);
        var invite = inviteSigner.Sign(State.ActiveSpaceId, SpaceRole.Member, expiresAt);
        var link = $"intochat://space/join?space={Uri.EscapeDataString(invite.SpaceId)}&role={invite.Role}&nonce={Uri.EscapeDataString(invite.Nonce)}&sig={Uri.EscapeDataString(invite.SignatureHex)}";
        var code = $"IC-24H-{invite.Nonce[..Math.Min(8, invite.Nonce.Length)].ToUpperInvariant()}";
        return Show(State with { InviteModalOpen = true, InviteLink = link, InviteCode = code });
    }

    [On]
    public Task On(SpacesCloseInviteModal _)
        => Show(State with { InviteModalOpen = false });
}
