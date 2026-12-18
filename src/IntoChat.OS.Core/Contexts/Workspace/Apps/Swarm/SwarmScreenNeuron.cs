/*
# Swarm
Role: Operator
Shipped: true
Operations: select-tab, scrub, refresh

Live Warm Paper Swarm Orchestration monitor (`app.swarm`) with Overview, Board, Members, Live Activity Strip, and spatial `Seq` replay Hive Graph.
*/
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Swarm;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Modules.Workspace.Apps.Swarm;

[Signal("swarm.ui.select-tab")] public sealed record SwarmSelectTab(string Tab) : Signal;
[Signal("swarm.ui.scrub")] public sealed record SwarmScrubSeq(long Seq) : Signal;
[Signal("swarm.ui.refresh")] public sealed record SwarmRefresh : Signal;

public sealed record SwarmScreenState(
    string SwarmId = ISwarmBoard.DefaultKey, string ActiveTab = "overview", long ReplaySeq = 0,
    SwarmGoal? Goal = null, SwarmMember[]? Members = null, SwarmPost[]? Board = null, WorkSnapshot[]? Works = null, long HeadSeq = 0)
{
    public SwarmScreenState() : this(SwarmId: ISwarmBoard.DefaultKey) { }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(SwarmScreenState))]
[JsonSerializable(typeof(SwarmSelectTab))]
[JsonSerializable(typeof(SwarmScrubSeq))]
[JsonSerializable(typeof(SwarmRefresh))]
internal sealed partial class SwarmScreenJsonContext : JsonSerializerContext;

[Neuron("app.swarm")]
[Screen("app.swarm", Title = "Swarm", Icon = "git-branch", Category = "Orchestration")]
public sealed class SwarmScreenNeuron : AggregateScreen<SwarmScreenState>
{
    public const string AppName = "swarm";

    static SwarmScreenNeuron() => RuntimeProtocol.Register(SwarmScreenJsonContext.Default);

    public static AppBundle Bundle => AppBundle.FromScreen<SwarmScreenNeuron>(
        AppName,
        "1.0.0",
        description: "Live Warm Paper Swarm Orchestration monitor with Overview, Board, Members, Live Activity Strip, and spatial Seq replay Hive Graph.",
        operations:
        [
            new("select-tab", "Switch between overview, board, members, and graph tabs."),
            new("scrub", "Deterministically replay swarm graph and member state at a historical Seq."),
            new("refresh", "Refresh swarm board and IWork state."),
        ]);

    public new SwarmScreenState State => base.State;
    protected override string Title => "Swarm";

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken).ConfigureAwait(true);
        await Show(await HydrateAsync(State with { SwarmId = string.IsNullOrWhiteSpace(Id.Key) ? ISwarmBoard.DefaultKey : Id.Key }, cancellationToken).ConfigureAwait(true)).ConfigureAwait(true);
    }

    [On] public Task SelectTab(SwarmSelectTab req) => Show(State with { ActiveTab = NormalizeTab(req.Tab) });
    [On] public Task Scrub(SwarmScrubSeq req) => Show(State with { ReplaySeq = req.Seq <= 0 || req.Seq >= State.HeadSeq ? 0 : req.Seq });
    [On] public async Task Refresh(SwarmRefresh _) => await Show(await HydrateAsync(State, CancellationToken.None).ConfigureAwait(true)).ConfigureAwait(true);
    [On] public async Task OnBoardPosted(SwarmBoardPosted _) => await Show(await HydrateAsync(State, CancellationToken.None).ConfigureAwait(true)).ConfigureAwait(true);
    [On] public async Task OnMemberChanged(SwarmMemberChanged _) => await Show(await HydrateAsync(State, CancellationToken.None).ConfigureAwait(true)).ConfigureAwait(true);
    [On] public async Task OnWorkChanged(WorkChanged _) => await Show(await HydrateAsync(State, CancellationToken.None).ConfigureAwait(true)).ConfigureAwait(true);

    internal static (long EffectiveSeq, SwarmPost[] Posts, SwarmMember[] Members, (string From, string To, long Seq)[] Edges) Replay(SwarmScreenState s)
    {
        var board = s.Board ?? [];
        var effectiveSeq = s.ReplaySeq > 0 && s.ReplaySeq < s.HeadSeq ? s.ReplaySeq : s.HeadSeq;
        var posts = board.Where(p => p.Seq <= effectiveSeq).ToArray();
        var edges = posts.SelectMany(p => p.Mentions.Select(m => (p.Author, m, p.Seq))).ToArray();
        if (s.ReplaySeq <= 0 || s.ReplaySeq >= s.HeadSeq) { return (effectiveSeq, posts, s.Members ?? [], edges); }

        var replayed = (s.Members ?? []).Select(m =>
        {
            var last = posts.LastOrDefault(p => string.Equals(p.Author, m.Name, StringComparison.OrdinalIgnoreCase));
            var mentioned = posts.Any(p => p.Mentions.Any(x => string.Equals(x, m.Name, StringComparison.OrdinalIgnoreCase) || string.Equals(x, "all", StringComparison.OrdinalIgnoreCase)));
            var st = last is not null && last.Body.Contains("[done]", StringComparison.OrdinalIgnoreCase) ? "done"
                : last is not null || mentioned ? "working" : "waiting";
            return m with { State = st, LastSeq = last?.Seq ?? 0 };
        }).ToArray();
        return (effectiveSeq, posts, replayed, edges);
    }

    protected override Node Render(SwarmScreenState s)
    {
        var (effectiveSeq, posts, members, edges) = Replay(s);
        var works = s.Works ?? [];
        var isReplaying = s.ReplaySeq > 0 && s.ReplaySeq < s.HeadSeq;
        var hasActiveWork = works.Any(static w => !w.IsCompleted)
            || members.Any(static m => string.Equals(m.State, "working", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(m.CurrentWorkId));
        var (statusKind, statusLabel) = isReplaying ? (StatusKind.NeedsYou, $"Replay #{effectiveSeq}")
            : hasActiveWork ? (StatusKind.Working, "Live") : (StatusKind.Idle, "Idle");

        var toolbar = AdaptiveToolbar(
            "Swarm",
            subtitle: isReplaying ? $"Replay #{effectiveSeq} of #{s.HeadSeq}" : s.Goal?.Title,
            actions:
            [
                StatusPill(statusKind, statusLabel),
                TabPill("Overview", "overview", s.ActiveTab),
                TabPill("Board", "board", s.ActiveTab),
                TabPill("Members", "members", s.ActiveTab),
                TabPill("Hive Graph", "graph", s.ActiveTab),
                GhostButton("Refresh", "refresh-cw").Key("swarm:refresh").Small().Sends(new SwarmRefresh()).ToNode(),
            ],
            maxVisibleActions: 6,
            automationName: "Swarm toolbar");

        var content = s.ActiveTab switch
        {
            "board" => BuildBoardTab(posts),
            "members" => BuildMembersTab(members),
            "graph" => BuildGraphTab(s, effectiveSeq, members, edges),
            _ => BuildOverviewTab(s, works, members),
        };
        return AppShell("swarm-shell", sidebar: null, toolbar: toolbar, body: content);
    }

    private async Task<SwarmScreenState> HydrateAsync(SwarmScreenState current, CancellationToken ct)
    {
        var snap = await Brain.Get<ISwarmBoard>(current.SwarmId).Snapshot(ct).ConfigureAwait(true);
        var works = await Brain.Get<IWork>().List(ct).ConfigureAwait(true);
        return current with { Goal = snap.Goal, Members = snap.Members, Board = snap.Board, HeadSeq = snap.HeadSeq, Works = works };
    }

    private static Node TabPill(string label, string id, string active)
        => (string.Equals(id, active, StringComparison.Ordinal)
            ? PrimaryButton(label).Key($"swarm:tab:{id}").Small().Sends(new SwarmSelectTab(id))
            : GhostButton(label).Key($"swarm:tab:{id}").Small().Sends(new SwarmSelectTab(id))).ToNode();

    private static Node BuildOverviewTab(SwarmScreenState s, WorkSnapshot[] works, SwarmMember[] members)
    {
        if (s.Goal is null && works.Length == 0 && members.Length == 0)
        {
            return Empty("No active swarm runs", "Ask Ino to orchestrate a multi-step task to see live agents, tool calls, and the Hive Graph here.");
        }

        var activeMembers = members.Where(static m => string.Equals(m.State, "working", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(m.CurrentWorkId)).ToArray();
        var worksById = works.ToDictionary(static w => w.WorkId, StringComparer.OrdinalIgnoreCase);
        var sections = new List<Node>();
        if (activeMembers.Length > 0)
        {
            Node[] pills = activeMembers.Select(m =>
            {
                var label = m.CurrentWorkId is { Length: > 0 } wid && worksById.TryGetValue(wid, out var w) ? w.Title : m.CurrentWorkId ?? m.Role;
                return HStack(Space.Xs)[StatusPill(PhaseKind(m.State), m.Name), MutedText(label)].ToNode();
            }).ToArray();
            sections.Add(new Row(pills) { Gap = Space.Md });
        }

        var done = works.Count(static w => w.IsCompleted);
        var subtitle = works.Length > 0 ? $"{done} of {works.Length} complete" + (members.Length > 0 ? $" · {members.Length} agents" : "") : $"{members.Length} agents";
        Node[] workRows = works.Length > 0
            ? works.Select(w => HStack(Space.Sm)[StatusPill(PhaseKind(w.Phase), w.Phase), Text(w.Title), MutedText($"{w.Done}/{w.Total}").Tabular()].ToNode()).ToArray()
            : [MutedText("Waiting for work items.").ToNode()];
        sections.Add(Card(s.Goal?.Title ?? "Active Work", subtitle).Style(OsMixStyles.Card())[new Column(workRows) { Gap = Space.Xs }]);
        return new Column([.. sections]) { Gap = Space.Md };
    }

    private static Node BuildBoardTab(SwarmPost[] posts)
    {
        if (posts.Length == 0) { return Empty("Board is quiet", "Posts and @mentions will appear here as agents collaborate."); }
        Node[] cards = posts.Select(p =>
        {
            Node[] pills =
            [
                .. p.Mentions.Select(m => StatusPill(StatusKind.Working, $"@{m}")),
                .. p.Body.Contains("[done]", StringComparison.OrdinalIgnoreCase) ? new Node[] { StatusPill(StatusKind.Done, "done") } : [],
            ];
            return Card($"#{p.Seq} · {p.Author}", p.Kind).Style(OsMixStyles.Card())[
                VStack(Space.Xs)[Text(p.Body), new Row(pills) { Gap = Space.Xs }]
            ].ToNode();
        }).ToArray();
        return new Column(cards) { Gap = Space.Xs };
    }

    private static Node BuildMembersTab(SwarmMember[] members)
    {
        if (members.Length == 0) { return Empty("No members", "Add workers to see their live roster state."); }
        Node[] cards = members.Select(m => Card(m.Name, $"{m.Role} · {m.Model}").Style(OsMixStyles.Card())[
            HStack(Space.Sm)[StatusPill(PhaseKind(m.State), m.State), MutedText($"#{m.LastSeq}").Tabular(), m.CurrentWorkId is { Length: > 0 } wid ? MutedText(wid).ToNode() : null]
        ].ToNode()).ToArray();
        return new Column(cards) { Gap = Space.Xs };
    }

    private static Node BuildGraphTab(SwarmScreenState s, long effectiveSeq, SwarmMember[] members, (string From, string To, long Seq)[] edges)
    {
        if (members.Length == 0 && edges.Length == 0 && s.HeadSeq == 0)
        {
            return Empty("Hive Graph is empty", "Agent handoffs and @mention edges will appear here as a swarm runs.");
        }
        var prevSeq = Math.Max(1, effectiveSeq - 1);
        var nextSeq = effectiveSeq >= s.HeadSeq ? 0 : effectiveSeq + 1;
        var scrubber = HStack(Space.Xs)[
            GhostButton("Step -1").Key("swarm:scrub:prev").Small().Sends(new SwarmScrubSeq(prevSeq)).ToNode(),
            Text(string.Create(CultureInfo.InvariantCulture, $"Seq #{effectiveSeq} / #{s.HeadSeq}")).Tabular(),
            GhostButton("Step +1").Key("swarm:scrub:next").Small().Sends(new SwarmScrubSeq(nextSeq)).ToNode(),
            PrimaryButton("Live").Key("swarm:scrub:live").Small().Sends(new SwarmScrubSeq(0)).ToNode()
        ];

        Node[] nodeCards = members.Select(m => Card(m.Name, $"{m.Role} · #{m.LastSeq}").Style(OsMixStyles.Card())[
            HStack(Space.Xs)[StatusPill(PhaseKind(m.State), m.State), m.CurrentWorkId is { Length: > 0 } wid ? MutedText(wid).ToNode() : MutedText(m.Model).ToNode()]
        ].ToNode()).ToArray();

        Node[] edgeRows = edges.Length == 0
            ? [MutedText("No directed mention or work edges at this sequence.").ToNode()]
            : edges.Select(e => HStack(Space.Xs)[StatusPill(StatusKind.Working, $"#{e.Seq}"), Text($"{e.From} to @{e.To}")].ToNode()).ToArray();

        return VStack(Space.Sm)[
            scrubber,
            Card("Hive Graph", $"{members.Length} nodes · {edges.Length} directed edges").Style(OsMixStyles.Card())[
                VStack(Space.Sm)[new Row(nodeCards) { Gap = Space.Sm }, new Column(edgeRows) { Gap = Space.Xs }]
            ]
        ];
    }

    private static StatusKind PhaseKind(string phase) => phase.ToLowerInvariant() switch
    {
        "done" or "completed" => StatusKind.Done,
        "working" or "running" => StatusKind.Working,
        "blocked" => StatusKind.NeedsYou,
        "failed" => StatusKind.Error,
        _ => StatusKind.Idle,
    };

    private static string NormalizeTab(string? tab) => tab?.Trim().ToLowerInvariant() switch
    {
        "board" => "board",
        "members" => "members",
        "graph" => "graph",
        _ => "overview",
    };
}
