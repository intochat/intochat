using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Marketplace;

internal static class BundleDetailRenderer
{
    internal static Node RenderSkillDetail(
        SkillBundle bundle,
        MarketplaceAppState state,
        HashSet<string> installedSkillSet,
        HashSet<string> inhibitedSkillSet,
        ScreenControlKit? controls)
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
            ? [DangerButton("Uninstall", "trash-2").Small().Key($"marketplace:uninstall-skill:{m.SkillId}").Sends(new MarketplaceUninstallSkill(m.SkillId)).ToNode()]
            : [];
        var footerStatus = isInstalled
            ? StatusWord(isInhibited ? StatusKind.Working : StatusKind.Done, isInhibited ? "Paused in your workspace" : $"Installed · v{m.Version} · {CatalogAdapters.FormatBundleSize(m.TotalSizeBytes)}")
            : MutedText($"Version {m.Version} · {CatalogAdapters.FormatBundleSize(m.TotalSizeBytes)} · Verified by IntoChat").ToNode();

        var nodes = BuildHeroAndOverview(CatalogAdapters.ResolveCapabilityIcon(m.SkillId, m.Icon), m.Title, m.Publisher, m.Version, pitch, primaryCta, secondary, BuildSkillCapabilities(state, m), footerStatus, state.ShowVerificationDrawer);
        if (state.ShowVerificationDrawer)
        {
            nodes.Add(RenderEvalCertificateCard(bundle, state, isInstalled, isMicroModel, isInhibited));
            AppendBundleSources(nodes, bundle.Scripts, bundle.FeatureFiles, bundle.OwnerRules, state.SelectedFile, controls, useFeatureCodeBlock: true);
        }

        return VStack(Space.Md, [.. nodes]);
    }

    internal static Node RenderExperienceDetail(
        ExperienceBundle bundle,
        MarketplaceAppState state,
        IReadOnlyDictionary<string, InstalledExperienceRecord> installedMap,
        ScreenControlKit? controls)
    {
        var m = bundle.Manifest;
        var isInstalled = installedMap.TryGetValue(SkillIdentityMigration.NormalizeId(m.ExperienceId), out var installed);
        var hasUpdate = isInstalled && (!string.Equals(installed!.Sha256, bundle.Sha256, StringComparison.OrdinalIgnoreCase) || AppVersions.Compare(m.Version, installed.Version) > 0);
        var pitch = string.IsNullOrWhiteSpace(m.Summary) ? "Verified workspace skill ready to install." : m.Summary;
        var firstScriptId = installed?.MountedScripts.FirstOrDefault() ?? bundle.Scripts.FirstOrDefault()?.ScriptId;
        var primaryCta = BuildExperiencePrimaryCta(m, bundle.Sha256, isInstalled, hasUpdate, firstScriptId);
        List<Node> secondary = isInstalled
            ? [DangerButton("Uninstall", "trash-2").Small().Key($"marketplace:uninstall-exp:{m.ExperienceId}").Sends(new MarketplaceUninstallExperience(m.ExperienceId)).ToNode()]
            : [];
        Node[] caps = bundle.RequiredContracts.Length == 0
            ? [StatusChip(StatusKind.Done, "Runs locally — no extra permissions needed")]
            : [.. bundle.RequiredContracts.Select(c => (Node)StatusChip(StatusKind.Done, CatalogAdapters.FormatPermissionLabel(c)))];
        var footerStatus = StatusWord(
            hasUpdate ? StatusKind.NeedsYou : isInstalled ? StatusKind.Done : StatusKind.Idle,
            hasUpdate ? "Update available" : isInstalled ? $"Installed · v{installed!.Version}" : $"v{m.Version} · by @{m.Publisher}");

        var nodes = BuildHeroAndOverview(CatalogAdapters.ResolveCapabilityIcon(m.ExperienceId, m.Icon), m.Title, m.Publisher, m.Version, pitch, primaryCta, secondary, caps, footerStatus, state.ShowVerificationDrawer);
        if (state.ShowVerificationDrawer)
        {
            AppendBundleSources(nodes, bundle.Scripts, bundle.FeatureFiles, bundle.OwnerRules, state.SelectedFile, controls, useFeatureCodeBlock: false);
        }

        return VStack(Space.Md, [.. nodes]);
    }

    internal static Node RenderAppDetail(AppDetail detail)
    {
        var isInstalled = detail.Status is "installed" or "update";
        var pitch = string.IsNullOrWhiteSpace(detail.Description) ? "Workspace app ready to install." : detail.Description;
        var primaryCta = !isInstalled
            ? PrimaryButton("Install", "download").Small().Key($"marketplace:install-app:{detail.Publisher}/{detail.App}").Sends(new MarketplaceInstallApp(detail.Publisher, detail.App)).ToNode()
            : detail.Status == "update" && !string.IsNullOrWhiteSpace(detail.InstalledName)
                ? PrimaryButton("Update", "arrow-up-circle").Small().Key($"marketplace:update-app:{detail.InstalledName}").Sends(new MarketplaceUpdateApp(detail.InstalledName)).ToNode()
                : PrimaryButton("Open", "external-link").Small().Key($"marketplace:open-app:{detail.InstalledName ?? detail.App}").WithIntent(IntentKind.OpenWindow, $"os://window/open?app={Uri.EscapeDataString(detail.InstalledName ?? detail.App)}").ToNode();
        List<Node> secondary = isInstalled && !string.IsNullOrWhiteSpace(detail.InstalledName) && !ShippedApps.Roots.Contains(detail.InstalledName)
            ? [DangerButton("Uninstall", "trash-2").Small().Key($"marketplace:uninstall-app:{detail.InstalledName}").Sends(new MarketplaceUninstallApp(detail.InstalledName)).ToNode()]
            : [];
        string[] reqRights = [.. detail.Requires?.Capabilities ?? [], .. detail.Requires?.SemanticTypes ?? [], .. detail.Requires?.Connectors ?? [], .. detail.Requires?.Secrets ?? []];
        Node[] caps = reqRights.Length == 0
            ? [StatusChip(StatusKind.Done, "Runs locally — no extra permissions needed")]
            : [.. reqRights.Select(r => (Node)StatusChip(StatusKind.Done, CatalogAdapters.FormatPermissionLabel(r)))];
        var icon = string.IsNullOrWhiteSpace(detail.App) ? "app-window" : detail.App.Trim().ToLowerInvariant();
        return VStack(Space.Md)[
            RenderStoreHero(icon, detail.Title, $"by @{detail.Publisher} · v{detail.LatestVersion ?? "1.0.0"}", pitch, primaryCta, secondary, $"{detail.Title} actions"),
            Card("What it does", $"Capabilities included in {detail.Title}")[
                Text(pitch),
                OverflowSafeActionRow(caps, maxVisible: 4, overflowLabel: "Capabilities", automationName: "App capabilities"),
                MutedText(isInstalled ? $"Installed · v{detail.InstalledVersion ?? detail.LatestVersion ?? "1.0.0"}" : $"Latest version · v{detail.LatestVersion ?? "1.0.0"}")
            ]
        ];
    }

    private static List<Node> BuildHeroAndOverview(
        string icon, string title, string publisher, string version, string pitch, Node primaryCta,
        IReadOnlyList<Node> secondary, IReadOnlyList<Node> capabilities, Node footerStatus, bool drawerOpen)
        =>
        [
            RenderStoreHero(icon, title, $"by @{publisher} · v{version}", pitch, primaryCta, secondary, $"{title} actions"),
            Card("What it does", $"Capabilities included in {title}")[
                Text(pitch),
                OverflowSafeActionRow(capabilities, maxVisible: 4, overflowLabel: "Capabilities", automationName: "What it does capabilities"),
                footerStatus
            ],
            GhostButton(drawerOpen ? "Hide Developer Details & Source" : "Developer Details & Source", drawerOpen ? "chevron-up" : "chevron-down")
                .Small().Key("marketplace:toggle-verification-drawer").Sends(new MarketplaceToggleVerificationDrawer()).ToNode(),
        ];

    private static Node BuildSkillPrimaryCta(SkillManifest m, string sha, bool installed, bool inhibited, bool micro, string? scriptId)
        => !installed
            ? PrimaryButton("Install", "download").Small().Key($"marketplace:install-skill:{m.SkillId}").Sends(new MarketplaceInstallSkill(m.SkillId, sha)).ToNode()
            : !micro && !string.IsNullOrWhiteSpace(scriptId)
                ? PrimaryButton("Open", "external-link").Small().Key("marketplace:open-in-creator").WithIntent(IntentKind.OpenWindow, $"os://window/open?app=creator&input={Uri.EscapeDataString(scriptId)}").ToNode()
                : PrimaryButton(inhibited ? "Paused" : "Installed", inhibited ? "pause-circle" : "check").Small().Key($"marketplace:installed-skill:{m.SkillId}").Sends(new MarketplaceRefresh()).ToNode();

    private static Node BuildExperiencePrimaryCta(ExperienceManifest m, string sha, bool installed, bool hasUpdate, string? scriptId)
        => !installed
            ? PrimaryButton("Install", "download").Small().Key($"marketplace:install-exp:{m.ExperienceId}").Sends(new MarketplaceOpenExperienceConsent(m.ExperienceId, sha)).ToNode()
            : hasUpdate
                ? PrimaryButton("Update", "arrow-up-circle").Small().Key($"marketplace:update-exp:{m.ExperienceId}").Sends(new MarketplaceOpenExperienceConsent(m.ExperienceId, sha)).ToNode()
                : !string.IsNullOrWhiteSpace(scriptId)
                    ? PrimaryButton("Open", "external-link").Small().Key("marketplace:open-in-creator").WithIntent(IntentKind.OpenWindow, $"os://window/open?app=creator&input={Uri.EscapeDataString(scriptId)}").ToNode()
                    : PrimaryButton("Installed", "check").Small().Key($"marketplace:installed-exp:{m.ExperienceId}").Sends(new MarketplaceRefresh()).ToNode();

    private static Node[] BuildSkillCapabilities(MarketplaceAppState state, SkillManifest m)
    {
        var reqs = m.RequiredEntityContracts ?? [];
        if (reqs.Length == 0)
        {
            return [StatusChip(StatusKind.Done, "Runs locally — no extra permissions needed")];
        }

        var bound = new HashSet<string>(state.BoundEntities ?? [], StringComparer.OrdinalIgnoreCase);
        var missing = new HashSet<string>(state.MissingEntities ?? [], StringComparer.OrdinalIgnoreCase);
        return [.. reqs.Select(c =>
        {
            var ok = bound.Contains(c) && !missing.Contains(c);
            var label = CatalogAdapters.FormatPermissionLabel(c);
            return (Node)StatusChip(ok ? StatusKind.Done : StatusKind.Error, ok ? $"Connected · {label}" : $"Needs access · {label}");
        })];
    }

    private static Node RenderEvalCertificateCard(SkillBundle bundle, MarketplaceAppState state, bool isInstalled, bool isMicroModel, bool isInhibited)
    {
        var m = bundle.Manifest;
        var cert = bundle.EvalCertificate;
        var sharedCount = state.SharedSkillCards?.Count(c => string.Equals(c.SkillId, m.SkillId, StringComparison.OrdinalIgnoreCase)) ?? 0;
        var devActions = new List<Node>();
        if (isInstalled && isMicroModel && !isInhibited)
        {
            devActions.Add(GhostButton("Pause (-1.0f)", "pause-circle").Small().Key($"marketplace:inhibit-skill:{m.SkillId}").Sends(new MarketplaceInhibitSkill(m.SkillId)).ToNode());
        }

        devActions.Add(GhostButton("Share via Mesh", "share-2").Small().Key($"marketplace:share-skill:{m.SkillId}").Sends(new MarketplaceShareSkill(m.SkillId, state.ShareTargetPeerId)).ToNode());
        devActions.Add(GhostButton("Publish Skill", "upload").Small().Key("marketplace:publish-skill").Sends(new MarketplacePublishSkill(m.SkillId, m.Version)).ToNode());
        return Card("EvalCertificate & :7443 Mesh", "Cryptographic verification, quality metrics, and peer-to-peer Mesh distribution.")[
            RecordCard("EvalCertificate", m.Title,
            [
                new("SHA-256", CatalogAdapters.ShortSha(bundle.Sha256)),
                new("Held-out Pass@1", $"{cert.HeldOutPassAt1:P0} (baseline {cert.BaselinePassAt1:P0})"),
                new("Calibration ECE", $"{cert.ExpectedCalibrationError:F3}"),
                new("Quality Checks", $"{cert.BddPassedCount}/{cert.BddTotalCount} passed"),
                new(":7443 Mesh", sharedCount > 0 ? $"Shared with {sharedCount} peer(s)" : "Ready to share over :7443 Mesh"),
            ]),
            OverflowSafeActionRow(devActions, maxVisible: 3, overflowLabel: "Developer", automationName: "Developer actions")
        ];
    }

    private static void AppendBundleSources(
        List<Node> nodes, IReadOnlyList<ExperienceBehaviorScript>? scripts, IReadOnlyList<ExperienceFeatureFile>? features,
        ExperienceOwnerRule[]? rules, string? selectedFile, ScreenControlKit? controls, bool useFeatureCodeBlock)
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
            if (files.Count > 1) { nodes.Add(RenderFileTabs(files, active.Key, controls)); }
            nodes.Add(useFeatureCodeBlock
                ? CodeFeatureBlock(active.Label, active.Content, language: active.Language, showLineNumbers: true, allowCopy: true, maxHeight: 420, automationName: active.Label)
                : CodeBlock(active.Label, active.Content, language: active.Language, maxHeight: 480));
        }

        if (rules is { Length: > 0 })
        {
            nodes.Add(Table("Standing Rules", ["Subject", "Rule", "Importance"], [.. rules.Select(static r => (IReadOnlyList<string>)[r.Subject, r.RuleText, $"{r.Importance}"])]));
        }
    }

    private static Node RenderFileTabs(List<(string Key, string Label, string Content, string Language)> files, string activeKey, ScreenControlKit? controls)
    {
        if (controls is { } uiTabs)
        {
            return uiTabs.Tabs("marketplace:files", [.. files.Select(f => new TabStripItem(f.Key, f.Label, Icon: f.Language == "csharp" ? "code" : Icons.FileText))], selectedId: activeKey, onSelect: Sends(new MarketplaceSelectFile()));
        }

        return OverflowSafeActionRow(
            [.. files.Select(f => (string.Equals(f.Key, activeKey, StringComparison.Ordinal) ? PrimaryButton(f.Label, "code") : GhostButton(f.Label, "code")).Small().Key($"marketplace:file:{f.Key}").Sends(new MarketplaceSelectFile(f.Key)).ToNode())],
            maxVisible: 4, overflowLabel: "Files", automationName: "Skill files");
    }

    private static Surface RenderStoreHero(string icon, string title, string subtitle, string pitch, Node primaryCta, IReadOnlyList<Node> secondaryActions, string automationName)
    {
        var actionRow = new List<Node> { primaryCta };
        actionRow.AddRange(secondaryActions);
        var headerRow = HStack(Space.Md)[
            Lottie(MotionAssets.SkillMastery, width: 44, height: 44, loop: false, autoplay: false, fallbackIcon: string.IsNullOrWhiteSpace(icon) ? "sparkles" : icon, automationName: $"{title} icon"),
            VStack(Space.Xs)[new Heading(title, 3, subtitle), Text(pitch)],
            FlexSpacer(),
            OverflowSafeActionRow(actionRow, maxVisible: 2, overflowLabel: "More", alignment: "end", automationName: automationName)
        ];
        return new Surface([headerRow], SurfaceKind.Subtle, Padding: 14);
    }
}
