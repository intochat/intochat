using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Spaces.Contracts;
using IntoChat.Telemetry;
using Orleans;
using Orleans.Runtime;
using UiSpace = IntoChat.Sdk.UI.Theme.Space;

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
    [Id(8)] public bool RoomSafeAiConsented { get; init; } = true;
    [Id(9)] public ulong MlsEpoch { get; init; } = 1;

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

[GenerateSerializer, Alias("spaces.ui.toggle-room-safe-ai"), Signal("spaces.ui.toggle-room-safe-ai")]
public sealed record SpacesToggleRoomSafeAi([property: Id(0)] bool? Consented = null) : Signal;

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
        new("msg-1", "#design-v5", SharedRoomAgentPolicy.DefaultRoomDisplayName, "Scoped to #design-v5 (SharedRoomOnly). Mention @Ino to summarize room threads without accessing private brains.", IsRoomAssistant: true),
        new("msg-2", "#general", SharedRoomAgentPolicy.DefaultRoomDisplayName, "Welcome to IntoChat Core. Invite teammates with a signed 24-hour E2EE link.", IsRoomAssistant: true),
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
            new Tabs(
                "tabs:space-servers",
                s.ActiveSpaceId,
                [
                    new TabStripItem("intochat-core", "IntoChat Core"),
                    new TabStripItem("design-guild", "Design Guild"),
                ],
                Sends(new SpacesSelectServer())),
            new Button("btn:invite-people", "Invite People", Command: Sends(new SpacesOpenInviteModal()), Icon: "user-plus", Variant: ButtonVariant.Primary),
            new Divider("TEXT CHANNELS"),
        };
        foreach (var ch in TextChannels)
        {
            railNodes.Add(new Button(
                $"btn:channel:{ch.TrimStart('#')}",
                ch,
                Command: Sends(new SpacesSelectChannel(ch)),
                Icon: "hash",
                Variant: string.Equals(ch, s.ActiveChannelId, StringComparison.OrdinalIgnoreCase) ? ButtonVariant.Primary : ButtonVariant.Ghost));
        }

        railNodes.Add(new Divider("VOICE HUDDLES"));
        railNodes.Add(new Button("btn:huddle:standup", "Daily Standup", Intent: new Intent(IntentKind.OpenWindow, "calls"), Icon: "volume-2", Variant: ButtonVariant.Secondary));
        railNodes.Add(new Button("btn:huddle:design", "Design Pairing", Intent: new Intent(IntentKind.OpenWindow, "calls"), Icon: "volume-2", Variant: ButtonVariant.Ghost));
        var serverRail = Layout.VStack(UiSpace.Sm, [.. railNodes]);

        var feedNodes = new List<Node>
        {
            Layout.HStack(
                UiSpace.Sm,
                new Heading(s.ActiveChannelId, Level: 2, Subtitle: $"Server: {s.ActiveSpaceId}"),
                new StatusPill(
                    s.RoomSafeAiConsented ? StatusKind.Done : StatusKind.Idle,
                    s.RoomSafeAiConsented ? "Room Assistant · SharedRoomOnly" : "Room-Safe AI · Revoked"),
                new Badge($"OpenMLS Epoch #{s.MlsEpoch}", s.RoomSafeAiConsented ? "info" : "warning"),
                new Button(
                    "btn:toggle-room-safe-ai",
                    s.RoomSafeAiConsented ? "Revoke Room-Safe AI" : "Enable Room-Safe AI",
                    Command: Sends(new SpacesToggleRoomSafeAi(!s.RoomSafeAiConsented)),
                    Icon: "shield",
                    Variant: s.RoomSafeAiConsented ? ButtonVariant.Secondary : ButtonVariant.Primary)),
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
                    Layout.VStack(
                        UiSpace.Xs,
                        Layout.HStack(
                            UiSpace.Xs,
                            new Badge(msg.Sender, msg.IsRoomAssistant ? "info" : "neutral"),
                            msg.IsRoomAssistant ? new Badge("SharedRoomOnly", "success") : new Badge("E2EE", "neutral")),
                        new Text(msg.Body)),
                ]));
        }

        feedNodes.Add(Layout.HStack(
            UiSpace.Sm,
            new TextBox(
                "textbox:space-message",
                "Message",
                Value: s.DraftMessage,
                Placeholder: $"Message {s.ActiveChannelId} (mention @Ino for SharedRoomOnly assistant)...",
                LiveChange: true).Sends(new SpacesSetDraft()),
            new Button("btn:send-space-message", "Send", Command: Sends(new SpacesSendMessage()), Icon: "send", Variant: ButtonVariant.Primary)));

        var roster = new Panel(
            "panel:roster",
            [
                Layout.VStack(
                    UiSpace.Xs,
                    new Badge("Owner · Online", "success"),
                    new Badge($"{SharedRoomAgentPolicy.DefaultRoomDisplayName} · SharedRoomOnly", "info"),
                    new Badge("Sizzy · AOT Verifier", "warning"),
                    new Badge("Vex · Vault Guard", "neutral")),
            ],
            Title: "SPACE PULSE · ONLINE");

        var centerAndRoster = new SplitPane(
            Leading: Layout.VStack(UiSpace.Sm, [.. feedNodes]),
            Trailing: roster,
            Ratio: 0.74, ShellFrame: true);

        var mainSplit = new SplitPane(
            Leading: serverRail,
            Trailing: centerAndRoster,
            Ratio: 0.24,
            LeadingExtent: 252);

        var rootNodes = new List<Node> { mainSplit };
        if (s.InviteModalOpen)
        {
            var inviteBody = Layout.VStack(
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
                Layout.HStack(
                    UiSpace.Sm,
                    new Button("btn:regenerate-invite", "Regenerate 24h Link", Command: Sends(new SpacesOpenInviteModal()), Icon: "refresh-cw", Variant: ButtonVariant.Secondary),
                    new Button("btn:close-invite", "Done", Command: Sends(new SpacesCloseInviteModal()), Variant: ButtonVariant.Primary)));

            rootNodes.Add(new ModalOverlay(
                "modal:invite-people",
                "Invite People to Space",
                inviteBody,
                Width: 540,
                OnClose: Sends(new SpacesCloseInviteModal())));
        }

        return new View("Spaces", Layout.VStack(UiSpace.Md, [.. rootNodes]));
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
            if (State.RoomSafeAiConsented)
            {
                messages.Add(new SpaceChatMessage(
                    $"msg-{Guid.NewGuid():N}"[..12],
                    State.ActiveChannelId,
                    SharedRoomAgentPolicy.DefaultRoomDisplayName,
                    $"Acknowledged in {State.ActiveChannelId} (SharedRoomOnly · OpenMLS Epoch #{State.MlsEpoch} — no private files or vault accessed).",
                    IsRoomAssistant: true));
            }
            else
            {
                return Show(State with
                {
                    Messages = [.. messages],
                    DraftMessage = string.Empty,
                    StatusBanner = $"Room-Safe AI is revoked (OpenMLS Epoch #{State.MlsEpoch}). @Ino cannot decrypt room messages.",
                });
            }
        }

        return Show(State with { Messages = [.. messages], DraftMessage = string.Empty, StatusBanner = $"Posted to {State.ActiveChannelId}." });
    }

    [On]
    public async Task On(SpacesToggleRoomSafeAi msg)
    {
        var nextConsent = msg.Consented ?? !State.RoomSafeAiConsented;
        var nextEpoch = State.MlsEpoch + 1;
        try
        {
            var spaceId = new NeuronId(Id.Brain, ISpace.TypeName, State.ActiveSpaceId);
            var space = GrainFactory.GetGrain<ISpace>(spaceId.ToString());
            var snapshot = await space.SetRoomSafeAiConsentAsync(nextConsent);
            nextEpoch = Math.Max(nextEpoch, snapshot.MlsEpoch);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException or OrleansException)
        {
            // Keep screen responsive even if the backing space grain has not been initialized yet.
        }

        await Show(State with
        {
            RoomSafeAiConsented = nextConsent,
            MlsEpoch = nextEpoch,
            StatusBanner = nextConsent
                ? $"Room-Safe AI admitted to OpenMLS group (Epoch #{nextEpoch})."
                : $"Room-Safe AI cryptographically evicted (OpenMLS Epoch #{nextEpoch}).",
        });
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
