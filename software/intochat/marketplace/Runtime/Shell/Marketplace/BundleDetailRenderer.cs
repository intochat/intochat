using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Nodes;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Software.Marketplace.Runtime.Shell.Marketplace;

internal static class BundleDetailRenderer
{
    internal static Node RenderSkillDetail(
        SoftwareSkillPackage bundle,
        MarketplaceAppState state,
        HashSet<string> installedSkillSet,
        HashSet<string> inhibitedSkillSet)
    {
        var m = bundle.Manifest;
        var normId = SkillIdentityMigration.NormalizeId(m.SkillId);
        var isInstalled = installedSkillSet.Contains(normId);
        var isInhibited = inhibitedSkillSet.Contains(normId);
        var isMicroModel = m.CompiledHeadCount > 0;
        var pitch = string.IsNullOrWhiteSpace(m.Summary) ? "Ready-to-use capability for your workspace." : m.Summary;
        var firstScriptId = bundle.Scripts?.FirstOrDefault()?.ScriptId;
        var primaryCta = BuildSkillPrimaryCta(m, bundle.Sha256, isInstalled, isInhibited, isMicroModel, firstScriptId);
        List<Node> secondary = isInstalled
            ? [Kit.Button("Uninstall", new MarketplaceUninstallSkill(m.SkillId), ButtonVariant.DangerSecondary, "trash-2", $"marketplace:uninstall-skill:{m.SkillId}", small: true)]
            : [];
        Node footerStatus = isInstalled
            ? new Badge(isInhibited ? "Paused in your workspace" : $"Installed · v{m.Version} · {CatalogAdapters.FormatBundleSize(m.TotalSizeBytes)}", isInhibited ? "working" : "done") { Word = true }
            : new Text($"Version {m.Version} · {CatalogAdapters.FormatBundleSize(m.TotalSizeBytes)} · Verified by IntoChat") { Tone = "muted" };

        var nodes = BuildHeroAndOverview(CatalogAdapters.ResolveCapabilityIcon(m.SkillId, m.Icon), m.Title, m.Publisher, m.Version, pitch, primaryCta, secondary, BuildSkillCapabilities(state, m), footerStatus, state.ShowVerificationDrawer);
        if (state.ShowVerificationDrawer)
        {
            nodes.Add(RenderEvalCertificateCard(bundle, state, isInstalled, isMicroModel, isInhibited));
            AppendBundleSources(nodes, bundle.Scripts, bundle.FeatureFiles, bundle.OwnerRules, state.SelectedFile);
        }

        return VStack(Space.Md, [.. nodes]);
    }

    internal static Node RenderAppDetail(AppDetail detail)
    {
        var isInstalled = detail.Status is "installed" or "update";
        var pitch = string.IsNullOrWhiteSpace(detail.Description) ? "Workspace app ready to install." : detail.Description;
        var primaryCta = !isInstalled
            ? Kit.Button("Install", new MarketplaceInstallApp(detail.Publisher, detail.App), ButtonVariant.Primary, "download", $"marketplace:install-app:{detail.Publisher}/{detail.App}", small: true)
            : detail.Status == "update" && !string.IsNullOrWhiteSpace(detail.InstalledName)
                ? Kit.Button("Update", new MarketplaceUpdateApp(detail.InstalledName), ButtonVariant.Primary, "arrow-up-circle", $"marketplace:update-app:{detail.InstalledName}", small: true)
                : Kit.Button("Open", new Intent(IntentKind.OpenWindow, $"os://window/open?app={Uri.EscapeDataString(detail.InstalledName ?? detail.App)}"), ButtonVariant.Primary, "external-link", $"marketplace:open-app:{detail.InstalledName ?? detail.App}", small: true);
        List<Node> secondary = isInstalled && !string.IsNullOrWhiteSpace(detail.InstalledName) && !BuiltInSoftware.Roots.Contains(detail.InstalledName)
            ? [Kit.Button("Uninstall", new MarketplaceUninstallApp(detail.InstalledName), ButtonVariant.DangerSecondary, "trash-2", $"marketplace:uninstall-app:{detail.InstalledName}", small: true)]
            : [];
        string[] reqRights = [.. detail.Requires?.Capabilities ?? [], .. detail.Requires?.SemanticTypes ?? [], .. detail.Requires?.Connectors ?? [], .. detail.Requires?.Secrets ?? []];
        Node[] caps = reqRights.Length == 0
            ? [StatusPill(StatusKind.Done, "Runs locally — no extra permissions needed")]
            : [.. reqRights.Select(r => (Node)StatusPill(StatusKind.Done, CatalogAdapters.FormatPermissionLabel(r)))];
        var icon = string.IsNullOrWhiteSpace(detail.App) ? "app-window" : detail.App.Trim().ToLowerInvariant();
        return VStack(
            Space.Md,
            RenderStoreHero(icon, detail.Title, $"by @{detail.Publisher} · v{detail.LatestVersion ?? "1.0.0"}", pitch, primaryCta, secondary, $"{detail.Title} actions"),
            new Card("What it does", $"Capabilities included in {detail.Title}",
            [
                new Text(pitch),
                new ActionRowNode(caps, MaxVisible: 4, OverflowLabel: "Capabilities", AutomationName: "App capabilities"),
                new Text(isInstalled ? $"Installed · v{detail.InstalledVersion ?? detail.LatestVersion ?? "1.0.0"}" : $"Latest version · v{detail.LatestVersion ?? "1.0.0"}") { Tone = "muted" }
            ]));
    }

    private static List<Node> BuildHeroAndOverview(
        string icon, string title, string publisher, string version, string pitch, Node primaryCta,
        IReadOnlyList<Node> secondary, IReadOnlyList<Node> capabilities, Node footerStatus, bool drawerOpen)
        =>
        [
            RenderStoreHero(icon, title, $"by @{publisher} · v{version}", pitch, primaryCta, secondary, $"{title} actions"),
            new Card("What it does", $"Capabilities included in {title}",
            [
                new Text(pitch),
                new ActionRowNode(capabilities, MaxVisible: 4, OverflowLabel: "Capabilities", AutomationName: "What it does capabilities"),
                footerStatus
            ]),
            Kit.Button(drawerOpen ? "Hide Developer Details & Source" : "Developer Details & Source", new MarketplaceToggleVerificationDrawer(), ButtonVariant.Ghost, drawerOpen ? "chevron-up" : "chevron-down", "marketplace:toggle-verification-drawer", small: true),
        ];

    private static Node BuildSkillPrimaryCta(SoftwareSkillManifest m, string sha, bool installed, bool inhibited, bool micro, string? scriptId)
        => !installed
            ? Kit.Button("Install", new MarketplaceInstallSkill(m.SkillId, sha), ButtonVariant.Primary, "download", $"marketplace:install-skill:{m.SkillId}", small: true)
            : !micro && !string.IsNullOrWhiteSpace(scriptId)
                ? Kit.Button("Open", new Intent(IntentKind.OpenWindow, $"os://window/open?app=creator&input={Uri.EscapeDataString(scriptId)}"), ButtonVariant.Primary, "external-link", "marketplace:open-in-creator", small: true)
                : Kit.Button(inhibited ? "Paused" : "Installed", new MarketplaceRefresh(), ButtonVariant.Primary, inhibited ? "pause-circle" : "check", $"marketplace:installed-skill:{m.SkillId}", small: true);

    private static Node[] BuildSkillCapabilities(MarketplaceAppState state, SoftwareSkillManifest m)
    {
        var reqs = m.RequiredEntityContracts ?? [];
        if (reqs.Length == 0)
        {
            return [StatusPill(StatusKind.Done, "Runs locally — no extra permissions needed")];
        }

        var bound = new HashSet<string>(state.BoundEntities ?? [], StringComparer.OrdinalIgnoreCase);
        var missing = new HashSet<string>(state.MissingEntities ?? [], StringComparer.OrdinalIgnoreCase);
        return [.. reqs.Select(c =>
        {
            var ok = bound.Contains(c) && !missing.Contains(c);
            var label = CatalogAdapters.FormatPermissionLabel(c);
            return (Node)StatusPill(ok ? StatusKind.Done : StatusKind.Error, ok ? $"Connected · {label}" : $"Needs access · {label}");
        })];
    }

    private static Node RenderEvalCertificateCard(SoftwareSkillPackage bundle, MarketplaceAppState state, bool isInstalled, bool isMicroModel, bool isInhibited)
    {
        var m = bundle.Manifest;
        var cert = bundle.EvalCertificate;
        var sharedCount = 0;
        var devActions = new List<Node>();
        if (isInstalled && isMicroModel && !isInhibited)
        {
            devActions.Add(Kit.Button("Pause (-1.0f)", new MarketplaceInhibitSkill(m.SkillId), ButtonVariant.Ghost, "pause-circle", $"marketplace:inhibit-skill:{m.SkillId}", small: true));
        }

        devActions.Add(Kit.Button("Share via Mesh", new MarketplaceShareSkill(m.SkillId, state.ShareTargetPeerId), ButtonVariant.Ghost, "share-2", $"marketplace:share-skill:{m.SkillId}", small: true));
        devActions.Add(Kit.Button("Publish Skill", new MarketplacePublishSkill(m.SkillId, m.Version), ButtonVariant.Ghost, "upload", "marketplace:publish-skill", small: true));
        return new Card("EvalCertificate & :7443 Mesh", "Cryptographic verification, quality metrics, and peer-to-peer Mesh distribution.",
        [
            new DataTable($"EvalCertificate · {m.Title}", ["Metric", "Value"],
            [
                ["SHA-256", CatalogAdapters.ShortSha(bundle.Sha256)],
                ["Held-out Pass@1", $"{cert.HeldOutPassAt1:P0} (baseline {cert.BaselinePassAt1:P0})"],
                ["Calibration ECE", $"{cert.ExpectedCalibrationError:F3}"],
                ["Quality Checks", $"{cert.BddPassedCount}/{cert.BddTotalCount} passed"],
                [":7443 Mesh", sharedCount > 0 ? $"Shared with {sharedCount} peer(s)" : "Ready to share over :7443 Mesh"],
            ]),
            new ActionRowNode(devActions, MaxVisible: 3, OverflowLabel: "Developer", AutomationName: "Developer actions")
        ]);
    }

    private static void AppendBundleSources(
        List<Node> nodes, IReadOnlyList<SoftwareBehaviorScript>? scripts, IReadOnlyList<SoftwareFeatureFile>? features,
        SoftwareOwnerRule[]? rules, string? selectedFile)
    {
        var files = new List<(string Key, string Label, string Content, string Language)>();
        foreach (var s in scripts ?? [])
        {
            var shortName = s.ScriptId.Contains('/', StringComparison.Ordinal) ? s.ScriptId[(s.ScriptId.LastIndexOf('/') + 1)..] : s.ScriptId;
            files.Add(($"cs:{s.ScriptId}", $"{shortName}.cs", s.Source, "csharp"));
        }
        foreach (var f in features ?? [])
        {
            files.Add(($"feature:{f.Path}", f.Path, f.Content, "gherkin"));
        }

        if (files.Count > 0)
        {
            var active = files.FirstOrDefault(f => string.Equals(f.Key, selectedFile, StringComparison.Ordinal));
            if (string.IsNullOrEmpty(active.Key)) { active = files[0]; }
            if (files.Count > 1) { nodes.Add(RenderFileTabs(files, active.Key)); }
            nodes.Add(new CodeBlockNode(active.Content, active.Language, active.Label, ShowLineNumbers: true, AllowCopy: true, MaxHeight: 420, AutomationName: active.Label));
        }

        if (rules is { Length: > 0 })
        {
            nodes.Add(new DataTable("Standing Rules", ["Subject", "Rule", "Importance"], [.. rules.Select(static r => (IReadOnlyList<string>)[r.Subject, r.RuleText, $"{r.Importance}"])]));
        }
    }

    private static Node RenderFileTabs(List<(string Key, string Label, string Content, string Language)> files, string activeKey)
        => new Tabs(
            "marketplace:files",
            activeKey,
            [.. files.Select(f => new TabStripItem(f.Key, f.Label, Icon: f.Language == "csharp" ? "code" : Icons.FileText))],
            Sends(new MarketplaceSelectFile()));

    private static Surface RenderStoreHero(string icon, string title, string subtitle, string pitch, Node primaryCta, IReadOnlyList<Node> secondaryActions, string automationName)
    {
        var actionRow = new List<Node> { primaryCta };
        actionRow.AddRange(secondaryActions);
        var headerRow = HStack(
            Space.Md,
            new LottieNode(MotionAssets.SkillMastery, Width: 44, Height: 44, Loop: false, Autoplay: false, FallbackIcon: string.IsNullOrWhiteSpace(icon) ? "sparkles" : icon, AutomationName: $"{title} icon"),
            VStack(Space.Xs, new Heading(title, 3, subtitle), new Text(pitch)),
            new Spacer(0),
            new ActionRowNode(actionRow, MaxVisible: 2, OverflowLabel: "More", Alignment: "end", AutomationName: automationName));
        return new Surface([headerRow], SurfaceKind.Subtle, Padding: 14);
    }
}
