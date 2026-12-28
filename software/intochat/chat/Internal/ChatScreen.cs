using System.Globalization;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Chat.Contracts;
using IntoChat.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Chat.Internal;

[GenerateSerializer, Alias("chat.screen-state")]
internal sealed record ChatScreenState(
    [property: Id(0)] string ActiveThreadId = "main",
    [property: Id(1)] string Status = "Ready",
    [property: Id(2)] string SearchQuery = "",
    [property: Id(3)] bool RouterPopoverOpen = false,
    [property: Id(4)] string SelectedModelId = "auto",
    [property: Id(5)] ModelProviderStatusDto[]? CachedProviders = null,
    [property: Id(6)] ChatThreadSummaryDto[]? CachedThreads = null,
    [property: Id(7)] ChatMessageDto[]? CachedMessages = null,
    [property: Id(8)] AgentTaskProgressDto? CachedProgress = null)
{
    public ChatScreenState() : this("main", "Ready") { }
}

[Signal("chat.screen.send")]
public sealed record ChatScreenSendPrompt(string Value = "") : Signal;

[Signal("chat.screen.new")]
public sealed record ChatScreenNewThread : Signal;

[Signal("chat.screen.select-thread")]
public sealed record ChatScreenSelectThread(string Value = "") : Signal;

[Signal("chat.screen.search")]
public sealed record ChatScreenSearchThreads(string Value = "") : Signal;

[Signal("chat.screen.toggle-router")]
public sealed record ChatScreenToggleRouter : Signal;

[Signal("chat.screen.select-model")]
public sealed record ChatScreenSelectModel(string Value = "") : Signal;

[Signal("chat.screen.approve-card")]
public sealed record ChatScreenApproveCard(string Value = "") : Signal;

[Signal("chat.screen.deny-card")]
public sealed record ChatScreenDenyCard(string Value = "") : Signal;

[GrainType("app.ino")]
[Screen("app.ino", Title = "Chat", Icon = "messages-square", Category = "System", Dock = 0)]
internal sealed class ChatScreen : Screen<ChatScreenState>
{
    private static readonly ModelProviderStatusDto[] DefaultProviders =
    [
        new("ollama", "Ollama Local", "assets/icons/brands/ollama.png", true, true,
        [
            new("ollama/qwen2.5-coder", "Ollama Local · qwen2.5-coder", "Local GPU · Private", IsLocal: true),
        ]),
        new("openrouter", "OpenRouter", "assets/icons/brands/openrouter.png", false, false,
        [
            new("openrouter/auto", "OpenRouter Auto", "Multi-provider smart failover"),
        ]),
        new("google", "Google Gemini", "assets/icons/brands/google.png", false, false,
        [
            new("gemini-2.5-pro", "Gemini Pro · High Reasoning", "Fast · Multimodal"),
        ]),
        new("openai", "OpenAI", "assets/icons/brands/openai.png", false, false,
        [
            new("gpt-4.1", "GPT-4.1 · Flagship", "General reasoning"),
        ]),
        new("anthropic", "Anthropic", "assets/icons/brands/anthropic.png", false, false,
        [
            new("claude-sonnet-4-6", "Claude Sonnet 4.6", "Coding & synthesis"),
        ]),
        new("foundry", "Local AI Foundry", "assets/icons/brands/foundry.png", false, true,
        [
            new("llamacpp/local", "Local Foundry · Phi-4 NPU", "Local NPU · Private", IsLocal: true),
        ]),
    ];

    [ActivatorUtilitiesConstructor]
    public ChatScreen(
        [PersistentState("chat-screen", "brain-state")] IPersistentState<ChatScreenState> state)
        : base(state)
    {
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<ChatScreen>(
        "ino",
        "1.0.0",
        description: "IntoChat AI Chat & Unified Messenger with Provider Router Popover, Live Task Progress, and Inline Neuron UI Cards.",
        operations:
        [
            new("open", "Open Chat workspace."),
            new("send", "Send a message to Assistant."),
        ]);

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        await RefreshFromDomainAsync(State);
    }

    [On]
    public async Task On(ChatScreenSendPrompt msg)
    {
        var prompt = (msg.Value ?? string.Empty).Trim();
        if (prompt.Length == 0) { return; }
        var threadId = string.IsNullOrWhiteSpace(State.ActiveThreadId) ? "main" : State.ActiveThreadId;
        if (IsAttached)
        {
            var conv = ResolveContract<IConversation>(new NeuronId(Id.Brain, IConversation.TypeName, threadId));
            _ = await conv.PostUserMessageAsync(new PostMessageCommand(prompt));
        }

        await RefreshFromDomainAsync(State with { ActiveThreadId = threadId, Status = "Sent" });
    }

    [On]
    public async Task On(ChatScreenNewThread _)
    {
        var nextId = $"c-{Guid.NewGuid():N}";
        if (IsAttached)
        {
            var history = ResolveContract<IChatHistory>(new NeuronId(Id.Brain, IChatHistory.TypeName, ChatDefaults.HistoryDefaultKey));
            var created = await history.CreateAssistantThreadAsync("New chat", ChatDefaults.DefaultAgentId);
            nextId = created.Id;
        }

        await RefreshFromDomainAsync(State with { ActiveThreadId = nextId, Status = "Ready" });
    }

    [On]
    public Task On(ChatScreenSelectThread msg)
    {
        var id = (msg.Value ?? string.Empty).Trim();
        return id.Length == 0 ? Task.CompletedTask : RefreshFromDomainAsync(State with { ActiveThreadId = id });
    }

    [On]
    public Task On(ChatScreenSearchThreads msg)
        => Show(State with { SearchQuery = msg.Value ?? string.Empty });

    [On]
    public async Task On(ChatScreenToggleRouter _)
    {
        var next = State with { RouterPopoverOpen = !State.RouterPopoverOpen };
        await RefreshFromDomainAsync(next);
    }

    [On]
    public async Task On(ChatScreenSelectModel msg)
    {
        var modelId = string.IsNullOrWhiteSpace(msg.Value) ? "auto" : msg.Value.Trim();
        if (IsAttached)
        {
            try
            {
                var models = ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey));
                _ = await models.SelectRouterModelAsync(modelId);
            }
            catch (InvalidOperationException)
            {
            }
        }
        else
        {
            IntoChatTelemetry.AiRouterSelectedProvider.Add(1, new KeyValuePair<string, object?>("model", modelId));
        }

        await RefreshFromDomainAsync(State with { SelectedModelId = modelId, RouterPopoverOpen = false });
    }

    [On]
    public Task On(ChatScreenApproveCard msg) => AnswerCardAsync(msg.Value, approved: true);

    [On]
    public Task On(ChatScreenDenyCard msg) => AnswerCardAsync(msg.Value, approved: false);

    private async Task AnswerCardAsync(string? cardId, bool approved)
    {
        var id = (cardId ?? string.Empty).Trim();
        if (id.Length == 0) { return; }
        if (IsAttached)
        {
            var threadId = string.IsNullOrWhiteSpace(State.ActiveThreadId) ? "main" : State.ActiveThreadId;
            var conv = ResolveContract<IConversation>(new NeuronId(Id.Brain, IConversation.TypeName, threadId));
            await conv.AnswerCardAsync(id, approved);
        }

        await RefreshFromDomainAsync(State with { Status = approved ? "Approved" : "Rejected" });
    }

    private async Task RefreshFromDomainAsync(ChatScreenState seed)
    {
        var providers = seed.CachedProviders ?? DefaultProviders;
        var selectedModel = string.IsNullOrWhiteSpace(seed.SelectedModelId) ? "auto" : seed.SelectedModelId;
        var threads = seed.CachedThreads ?? [];
        var messages = seed.CachedMessages ?? [];
        var progress = seed.CachedProgress;

        if (IsAttached)
        {
            try
            {
                var models = ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey));
                var router = await models.ReadRouterAsync();
                providers = router.Providers;
                selectedModel = router.SelectedModelId;
            }
            catch (InvalidOperationException)
            {
            }

            try
            {
                var history = ResolveContract<IChatHistory>(new NeuronId(Id.Brain, IChatHistory.TypeName, ChatDefaults.HistoryDefaultKey));
                var snap = await history.ReadHistoryAsync();
                threads = snap.Threads;
            }
            catch (InvalidOperationException)
            {
            }

            try
            {
                var threadId = string.IsNullOrWhiteSpace(seed.ActiveThreadId) ? "main" : seed.ActiveThreadId;
                var conv = ResolveContract<IConversation>(new NeuronId(Id.Brain, IConversation.TypeName, threadId));
                var page = await conv.ReadPageAsync();
                messages = page.Messages;
                progress = page.ActiveProgress ?? messages.LastOrDefault(static m => m.Progress is not null)?.Progress;
            }
            catch (InvalidOperationException)
            {
            }
        }

        await Show(seed with
        {
            SelectedModelId = selectedModel,
            CachedProviders = providers,
            CachedThreads = threads,
            CachedMessages = messages,
            CachedProgress = progress,
        });
    }

    protected override View Render(ChatScreenState s)
    {
        var providers = s.CachedProviders is { Length: > 0 } p ? p : DefaultProviders;
        var sidebar = RenderCleanSidebar(s);
        var timeline = RenderTimeline(s);
        var composer = RenderComposerWithRouter(s, providers);

        return new View(
            "IntoChat",
            new SplitPane(
                Ratio: 0.22,
                LeadingExtent: 264,
                Leading: sidebar,
                Trailing: new DockPanel(
                    "dock:chat",
                    Center: new ScrollViewer("sv:timeline", timeline, MaxContentWidth: 760, Padding: 16),
                    Bottom: composer)));
    }

    private static Node RenderCleanSidebar(ChatScreenState s)
    {
        var query = (s.SearchQuery ?? string.Empty).Trim();
        var threads = s.CachedThreads ?? [];
        var filtered = query.Length == 0
            ? threads
            : threads.Where(t => t.Title.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();

        var items = new List<Node>
        {
            new Button("btn:new-chat", "New chat", Variant: ButtonVariant.Secondary, Icon: "plus").Sends(new ChatScreenNewThread()),
            new TextBox("textbox:search-chats", "Search chats", Kind: TextBoxKind.Search, Value: s.SearchQuery, Placeholder: "Search chats...", LiveChange: true).Sends(new ChatScreenSearchThreads()),
        };

        foreach (var th in filtered)
        {
            items.Add(new ListItem(
                Key: $"thread:{th.Id}",
                Title: th.Title,
                Icon: "messages-square",
                Selected: string.Equals(th.Id, s.ActiveThreadId, StringComparison.Ordinal),
                OnSelect: ScreenCommands.Sends(new ChatScreenSelectThread(th.Id))));
        }

        items.Add(new Divider());
        items.Add(new ListItem(
            Key: "btn:command-center",
            Title: "Command Center",
            Subtitle: "Ctrl + /",
            BrandAsset: "assets/icons/apps/command_center.png",
            TrailingBadge: "Ctrl + /"));
        items.Add(new ListItem(
            Key: "btn:owner-profile",
            Title: "Owner",
            Subtitle: "Profile & Settings",
            BrandAsset: "assets/icons/apps/profile.png"));

        return Layout.VStack(Space.Sm, [.. items]);
    }

    private static Node RenderTimeline(ChatScreenState s)
    {
        var nodes = new List<Node>();
        if (s.CachedProgress is { Steps.Length: > 0 } prog)
        {
            nodes.Add(new TaskProgressCard(
                "card:progress",
                prog.Title,
                [.. prog.Steps.Select(static st => new TaskProgressStep(st.Label, st.Status))]));
        }

        var messages = s.CachedMessages ?? [];
        if (messages.Length == 0)
        {
            nodes.Add(new Heading("What do you need?", 1, "Automatic smart routing is active across local & cloud models."));
        }
        else
        {
            foreach (var msg in messages)
            {
                nodes.Add(new Text($"{msg.AuthorName}: {msg.Text}"));
                if (msg.Hyperlinks is { Length: > 0 } links)
                {
                    nodes.Add(Layout.HStack(Space.Sm, [.. links.Select(static l => new HyperlinkPill(l.Key, l.Label, l.AppIcon, l.BrandAsset))]));
                }

                if (msg.Cards is { Length: > 0 } cards)
                {
                    foreach (var card in cards)
                    {
                        nodes.Add(RenderCardNode(card));
                    }
                }
            }
        }

        return Layout.VStack(Space.Md, [.. nodes]);
    }

    private static Node RenderCardNode(ChatCardStateDto card)
    {
        if (string.Equals(card.Kind, "chart", StringComparison.OrdinalIgnoreCase))
        {
            var series = card.Fields
                .Select(kv => new ChartSeries(kv.Key, double.TryParse(kv.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0))
                .ToArray();
            return new ChartCard($"chart:{card.CardId}", card.Title, "bar", series);
        }

        if (string.Equals(card.Kind, "markdraw", StringComparison.OrdinalIgnoreCase))
        {
            card.Fields.TryGetValue("svgMarkup", out var svg);
            return new MarkdrawCard($"markdraw:{card.CardId}", card.Title, 1, svg ?? string.Empty);
        }

        if (string.Equals(card.Kind, "voice", StringComparison.OrdinalIgnoreCase))
        {
            card.Fields.TryGetValue("duration", out var dur);
            card.Fields.TryGetValue("transcript", out var tr);
            return new VoiceClipCard($"voice:{card.CardId}", card.CardId, dur ?? "0:24", tr);
        }

        if (string.Equals(card.Kind, "approval", StringComparison.OrdinalIgnoreCase))
        {
            var children = new List<Node>
            {
                new ApprovalCard(
                    Key: $"approval:{card.CardId}",
                    Id: card.CardId,
                    Title: card.Title,
                    Summary: card.Status,
                    Rows: [.. card.Fields.Select(static kv => new ApprovalRowNode(kv.Key, "", kv.Value))],
                    Status: card.Status),
            };
            if (string.Equals(card.Status, "Pending", StringComparison.OrdinalIgnoreCase))
            {
                children.Add(Layout.HStack(
                    Space.Sm,
                    new Button($"btn:approve:{card.CardId}", "Allow once", Variant: ButtonVariant.Primary, Icon: "check").Sends(new ChatScreenApproveCard(card.CardId)),
                    new Button($"btn:deny:{card.CardId}", "Deny", Variant: ButtonVariant.DangerSecondary, Icon: "x").Sends(new ChatScreenDenyCard(card.CardId))));
            }

            return Layout.VStack(Space.Sm, [.. children]);
        }

        return Layout.Panel($"card:{card.CardId}", new Text(card.Status), title: card.Title);
    }

    private static Node RenderComposerWithRouter(ChatScreenState s, ModelProviderStatusDto[] providers)
    {
        var routerItems = new List<Node>
        {
            new Button(
                "btn:model:auto",
                "IntoChat Auto (Smart Router)",
                Variant: string.Equals(s.SelectedModelId, "auto", StringComparison.OrdinalIgnoreCase) ? ButtonVariant.Primary : ButtonVariant.Secondary,
                Icon: "sparkles").Sends(new ChatScreenSelectModel("auto")),
        };

        foreach (var provider in providers)
        {
            routerItems.Add(new ListItem(
                Key: $"provider:{provider.ProviderId}",
                Title: provider.DisplayName,
                Subtitle: provider.IsConfigured ? (provider.IsLocal ? "Local · Connected" : "Cloud · Connected") : "Unconfigured",
                BrandAsset: provider.BrandAsset,
                TrailingBadge: provider.IsConfigured ? "Ready" : "Off",
                Selected: provider.IsConfigured));

            if (provider.IsConfigured)
            {
                foreach (var model in provider.Models)
                {
                    routerItems.Add(new Button(
                        $"btn:model:{model.ModelId}",
                        model.DisplayName,
                        Variant: string.Equals(s.SelectedModelId, model.ModelId, StringComparison.OrdinalIgnoreCase) ? ButtonVariant.Primary : ButtonVariant.Ghost).Sends(new ChatScreenSelectModel(model.ModelId)));
                }
            }
        }

        var routerLabel = string.Equals(s.SelectedModelId, "auto", StringComparison.OrdinalIgnoreCase)
            ? "Auto · IntoChat"
            : s.SelectedModelId;

        var routerPopover = new Popover(
            "popover:router",
            Anchor: new Button("btn:router-toggle", routerLabel, Variant: ButtonVariant.Ghost, Icon: "sparkles").Sends(new ChatScreenToggleRouter()),
            Content: Layout.VStack(Space.Sm, [.. routerItems]),
            Open: s.RouterPopoverOpen,
            OnDismiss: new Command(".", "chat.screen.toggle-router"));

        return Layout.VStack(
            Space.Sm,
            routerPopover,
            new TextBox("textbox:prompt", "Message Assistant", Placeholder: "Ask anything, drop files, or type @ to attach...").Sends(new ChatScreenSendPrompt()));
    }
}
