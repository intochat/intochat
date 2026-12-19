using System.Globalization;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Creator;

internal static class CreatorViewSidebar
{
    public static Node Render(
        CreatorWorkspaceState state,
        BrainTopology topology,
        Approval[] approvals,
        CreatorSynapseDefinition[]? synapses,
        DeployedSource[]? deployedUnits,
        bool isSkillsStudio,
        CreatorView.Children? controls)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(approvals);

        var children = new List<Node>
        {
            HStack(Space.Sm)[SectionHeader("Skills"), FlexSpacer(), GhostButton("New", Icons.Plus).Key("behavior-new").Small().Sends(new CreatorNewBehavior())],
            BuildSearchBox(state, controls),
        };
        AddSkillSections(children, state, isSkillsStudio);
        if (isSkillsStudio)
        {
            if (approvals.Length > 0)
            {
                children.Add(StatusWord(StatusKind.NeedsYou, string.Create(CultureInfo.InvariantCulture, $"{approvals.Length} Approval(s)")));
            }
            return new Column([.. children]) { Gap = Space.Sm, Padding = Space.Sm };
        }
        AddTopologySections(children, state, topology, approvals, synapses, deployedUnits);
        return new Column([.. children]) { Gap = Space.Sm, Padding = Space.Sm };
    }

    private static Node BuildSearchBox(CreatorWorkspaceState state, CreatorView.Children? controls)
        => controls?.SearchBox is { } searchBox
            ? searchBox("creator-skill-search", new SearchBoxProps("Filter skills…", state.SkillSearchQuery, AutomationName: "Filter skills", OnSearch: Sends(new CreatorSearchSkills())))
            : SearchField("Filter skills…").Key("creator:skill-search").NoLabel().Value(state.SkillSearchQuery).SendsOnChange(Sends(new CreatorSearchSkills()));

    private static void AddSkillSections(List<Node> children, CreatorWorkspaceState state, bool isSkillsStudio)
    {
        var query = state.SkillSearchQuery?.Trim() ?? string.Empty;
        var behaviors = (state.Behaviors.Length > 0 ? state.Behaviors : CreatorBehaviorCatalog.BuiltInBehaviors())
            .DistinctBy(static b => b.ScriptId, StringComparer.Ordinal)
            .Where(b => query.Length == 0 || b.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || b.ScriptId.Contains(query, StringComparison.OrdinalIgnoreCase) || b.ExperienceId.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Take(32).ToArray();

        AddBehaviorGroup(children, "Needs Approval", behaviors.Where(static b => b.NeedsAttention), state, isSkillsStudio);
        AddBehaviorGroup(children, "Active Skills", behaviors.Where(static b => !b.NeedsAttention && !b.IsSystemSkill), state, isSkillsStudio);
        AddBehaviorGroup(children, "Built-in (@ino)", behaviors.Where(static b => !b.NeedsAttention && b.IsSystemSkill), state, isSkillsStudio);

        if (behaviors.Length == 0)
        {
            children.Add(Empty(
                "No Matching Skills",
                query.Length > 0 ? $"Nothing in your workspace matched '{query}'." : "Author your first reactive C# skill with a paired BDD .feature spec.",
                Button("New Skill", Icons.Plus).Key("behavior-new-empty").Small().Sends(new CreatorNewBehavior()).ToButton()));
        }
    }

    private static void AddBehaviorGroup(
        List<Node> children, string header, IEnumerable<CreatorBehaviorEntry> group, CreatorWorkspaceState state, bool isSkillsStudio)
    {
        var items = group.ToArray();
        if (items.Length == 0) { return; }
        children.Add(SectionHeader(header));
        foreach (var b in items) { children.Add(RenderSkillNavItem(state, b, isSkillsStudio)); }
    }

    private static void AddTopologySections(
        List<Node> children, CreatorWorkspaceState state, BrainTopology topology, Approval[] approvals,
        CreatorSynapseDefinition[]? synapses, DeployedSource[]? deployedUnits)
    {
        var mountedScriptIds = new HashSet<string>(
            (state.Behaviors.Length > 0 ? state.Behaviors : CreatorBehaviorCatalog.BuiltInBehaviors()).Select(static b => b.ScriptId),
            StringComparer.Ordinal);
        AddHeldCursors(children, state, topology, mountedScriptIds);
        AddGraphAndControls(children, state, topology);
        AddUnitsSection(children, state, topology, deployedUnits, mountedScriptIds);
        AddSynapsesSection(children, state, synapses);
        if (approvals.Length > 0 || !string.IsNullOrWhiteSpace(state.Status))
        {
            children.Add(HStack(Space.Sm)[
                StatusWord(approvals.Length > 0 ? StatusKind.NeedsYou : (state.IsReplayActive ? StatusKind.Working : StatusKind.Idle),
                    approvals.Length > 0 ? $"{approvals.Length} Approval(s)" : (state.IsReplayActive ? "Replay" : "Live")),
                MutedText(state.Status)
            ]);
        }
    }

    private static void AddHeldCursors(List<Node> children, CreatorWorkspaceState state, BrainTopology topology, HashSet<string> mountedScriptIds)
    {
        var scriptNodes = topology.Nodes.Where(n => n.Role == BrainGraph.Script && !IsInternalOrMountedScriptNode(n.Label, mountedScriptIds)).Take(12).ToArray();
        if (scriptNodes.Length == 0) { return; }
        children.Add(SectionHeader("Held Cursors"));
        foreach (var script in scriptNodes)
        {
            var isSelected = state.Selected is { Kind: Selection.Node } sel && sel.Id == script.Id;
            children.Add(NavItem($"script:{script.Id}", script.Label, "terminal", BrainGraph.NodeKey(script.Id),
                isSelected, $"{script.Cursor}/{script.Head}", Sends(new CreatorSelect(BrainGraph.NodeKey(script.Id))), subtitle: script.Subtitle));
        }
    }

    private static void AddGraphAndControls(List<Node> children, CreatorWorkspaceState state, BrainTopology topology)
    {
        var controlNodes = topology.Nodes.Where(n => n.Role == BrainGraph.Control).Take(12).ToArray();
        if (topology.RelateGraph is null && controlNodes.Length == 0) { return; }
        children.Add(SectionHeader("Graph & Controls"));
        if (topology.RelateGraph is { } relate)
        {
            var relateBadge = relate.IsAvailable ? $"{relate.NodeCount}N · {relate.RelationshipCount}R" : "offline";
            children.Add(NavItem("relate:db", "RelateDB", "database", BrainGraph.NodeKey("relate.db"),
                state.Selected is { Kind: Selection.Node } sel && sel.Id == "relate.db", relateBadge, Sends(new CreatorSelect(BrainGraph.NodeKey("relate.db")))));
        }
        foreach (var ctrl in controlNodes)
        {
            var isSelected = state.Selected is { Kind: Selection.Node } sel && sel.Id == ctrl.Id;
            children.Add(NavItem($"control:{ctrl.Id}", ctrl.Label, "sliders", BrainGraph.NodeKey(ctrl.Id),
                isSelected, "control", Sends(new CreatorSelect(BrainGraph.NodeKey(ctrl.Id)))));
        }
    }

    private static void AddUnitsSection(
        List<Node> children, CreatorWorkspaceState state, BrainTopology topology, DeployedSource[]? deployedUnits, HashSet<string> mountedScriptIds)
    {
        var unitNodes = topology.Nodes.Where(n => n.Role == BrainGraph.Unit).Take(12).ToArray();
        var knownAliases = new HashSet<string>(unitNodes.Select(n => BrainGraph.AliasOf(n.Id) ?? n.Id), StringComparer.Ordinal);
        var extraDeployed = (deployedUnits ?? []).Select(u => (Unit: u, Alias: u.Aliases.FirstOrDefault() ?? u.SourceKey))
            .Where(x => !string.IsNullOrWhiteSpace(x.Alias) && !mountedScriptIds.Contains(x.Alias) && knownAliases.Add(x.Alias)).Take(12).ToArray();
        if (unitNodes.Length == 0 && extraDeployed.Length == 0) { return; }
        children.Add(SectionHeader("Units"));
        foreach (var node in unitNodes)
        {
            var alias = BrainGraph.AliasOf(node.Id) ?? node.Id;
            children.Add(NavItem($"unit:{node.Id}", alias, "cpu", BrainGraph.NodeKey(node.Id),
                state.Selected is { Kind: Selection.Node } sel && sel.Id == node.Id, command: Sends(new CreatorSelect(BrainGraph.NodeKey(node.Id))), subtitle: node.Id));
        }
        foreach (var (deployed, alias) in extraDeployed)
        {
            var synKey = $"{Selection.SynapsePrefix}{alias}";
            var isSelected = state.Selected is { Kind: Selection.Node } sel
                && (string.Equals(sel.Id, synKey, StringComparison.Ordinal) || string.Equals(sel.Id, $"{Selection.SynapsePrefix}reaction:{alias}", StringComparison.Ordinal));
            children.Add(NavItem($"unit:{alias}", alias, "cpu", synKey, isSelected, deployed.Status.ToString(), Sends(new CreatorSelect(synKey))));
        }
    }

    private static void AddSynapsesSection(List<Node> children, CreatorWorkspaceState state, CreatorSynapseDefinition[]? synapses)
    {
        var items = (synapses ?? []).OrderBy(static s => s.Name, StringComparer.Ordinal).Take(8).ToArray();
        if (items.Length == 0) { return; }
        children.Add(SectionHeader("Synapses"));
        foreach (var synapse in items)
        {
            var synTarget = $"{Selection.SynapsePrefix}{synapse.Id}";
            var isSelected = state.Selected is { Kind: Selection.Node } sel
                && (string.Equals(sel.Id, synTarget, StringComparison.Ordinal) || string.Equals(BrainGraph.AliasOf(sel.Id), synapse.Name, StringComparison.Ordinal));
            var badge = synapse.LastRun ?? (synapse.Runs > 0 ? string.Create(CultureInfo.InvariantCulture, $"{synapse.Runs}x") : null);
            children.Add(NavItem($"synapse:{synapse.Id}", $"{synapse.Name} · {synapse.Form}", CreatorViewCanvas.IconForSynapseForm(synapse.Form),
                synTarget, isSelected, badge, Sends(new CreatorSelect(synTarget)), synapse.Description));
        }
    }

    private static Node RenderSkillNavItem(CreatorWorkspaceState state, CreatorBehaviorEntry b, bool isSkillsStudio)
    {
        var isSelected = isSkillsStudio && string.Equals(state.ActiveBehavior?.ScriptId, b.ScriptId, StringComparison.Ordinal);
        var badge = b.PendingRevision is not null ? "Approve"
            : b.IsMounted ? (b.MountStatus == BehaviorMountStatus.Faulted ? "Error" : string.Create(CultureInfo.InvariantCulture, $"v{Math.Max(1, b.Version)}")) : "Draft";
        var icon = b.PendingRevision is not null || b.MountStatus == BehaviorMountStatus.Faulted ? "shield-alert"
            : b.IsSystemSkill ? "sparkles" : (b.IsMounted ? "zap" : "file-code");
        var shortLabel = b.IsSystemSkill && string.Equals(b.DisplayName, b.ScriptId, StringComparison.OrdinalIgnoreCase)
            ? b.ScriptId["ino/".Length..] : b.DisplayName;
        var subtitle = b.SubscribedSignals.Length > 0 ? HumanizeSignalSubtitle(b.SubscribedSignals[0]) : b.ScriptId;
        return NavItem($"behavior:{b.ScriptId}", shortLabel, icon, $"behavior:{b.ScriptId}", isSelected, badge, Sends(new CreatorSelectBehavior(b.ScriptId)), subtitle);
    }

    public static string HumanizeSignalSubtitle(string signalAlias)
    {
        if (string.IsNullOrWhiteSpace(signalAlias)) { return "Manual trigger"; }
        var dot = signalAlias.LastIndexOf('.');
        var tail = dot >= 0 && dot + 1 < signalAlias.Length ? signalAlias[(dot + 1)..] : signalAlias;
        return $"When {tail.Replace('-', ' ').Replace('_', ' ')}";
    }

    private static bool IsInternalOrMountedScriptNode(string label, HashSet<string> mountedScriptIds)
    {
        if (string.IsNullOrWhiteSpace(label)) { return true; }
        var normalized = IScriptCursor.Name(label.StartsWith("script/", StringComparison.Ordinal) ? label["script/".Length..] : label);
        var hashIdx = normalized.IndexOf('#', StringComparison.Ordinal);
        if (hashIdx > 0) { normalized = normalized[..hashIdx]; }
        return mountedScriptIds.Contains(label) || mountedScriptIds.Contains(normalized) || normalized.StartsWith("ino.", StringComparison.Ordinal);
    }
}
