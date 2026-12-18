using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Marketplace;

internal static class MarketplaceViewRenderer
{
    public static Node Render(MarketplaceAppState state, ScreenControlKit? controls = null)
    {
        ArgumentNullException.ThrowIfNull(state);

        var skills = DeduplicateByKey(
            (state.Skills ?? [])
                .Where(static s => s is not null && !string.IsNullOrWhiteSpace(s.SkillId))
                .Select(static s => s with { SkillId = SkillIdentityMigration.NormalizeId(s.SkillId) }),
            static s => s.SkillId);
        var skillIdSet = new HashSet<string>(skills.Select(static s => s.SkillId), StringComparer.OrdinalIgnoreCase);
        var microModels = skills.Where(static s => s.CompiledHeadCount > 0).ToArray();
        var capabilitySkills = skills.Where(static s => s.CompiledHeadCount <= 0).ToArray();

        var experiences = DeduplicateByKey(
            (state.Experiences ?? [])
                .Where(static e => e is not null && !string.IsNullOrWhiteSpace(e.ExperienceId))
                .Select(static e => e with { ExperienceId = SkillIdentityMigration.NormalizeId(e.ExperienceId) })
                .Where(e => !skillIdSet.Contains(e.ExperienceId)),
            static e => e.ExperienceId);
        var installedExperiences = state.InstalledExperiences ?? [];
        var apps = DeduplicateByKey(
            (state.Apps ?? []).Where(static a => a is not null && !string.Equals(a.Kind, "connection", StringComparison.OrdinalIgnoreCase)),
            static a => $"{a.Publisher}/{a.Name}");

        var installedMap = new Dictionary<string, InstalledExperienceRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var installed in installedExperiences)
        {
            if (installed is not null && !string.IsNullOrWhiteSpace(installed.ExperienceId))
            {
                installedMap[SkillIdentityMigration.NormalizeId(installed.ExperienceId)] = installed;
            }
        }
        var installedSkillSet = new HashSet<string>(
            (state.InstalledSkillIds ?? []).Select(SkillIdentityMigration.NormalizeId),
            StringComparer.OrdinalIgnoreCase);
        foreach (var expId in installedMap.Keys)
        {
            installedSkillSet.Add(expId);
        }
        var inhibitedSkillSet = new HashSet<string>(
            (state.InhibitedSkillIds ?? []).Select(SkillIdentityMigration.NormalizeId),
            StringComparer.OrdinalIgnoreCase);

        var filteredMicroModels = FilterSkills(microModels, state.SearchQuery, state.Category);
        var filteredCapabilitySkills = FilterSkills(capabilitySkills, state.SearchQuery, state.Category);
        var filteredExperiences = FilterExperiences(experiences, state.SearchQuery, state.Category);
        var filteredApps = FilterApps(apps, state.SearchQuery, state.Category);

        var refreshAction = GhostButton("Refresh", "refresh-cw")
            .Small()
            .Key("marketplace:refresh")
            .Sends(new MarketplaceRefresh())
            .ToNode();

        var banners = new List<Node>();
        if (!string.IsNullOrWhiteSpace(state.Error))
        {
            banners.Add(Banner("Marketplace notice", state.Error!, tone: "error", key: "marketplace:error"));
        }
        else if (!string.IsNullOrWhiteSpace(state.Status))
        {
            banners.Add(Banner("Marketplace", state.Status!, tone: "done", key: "marketplace:status"));
        }

        if (state.ConsentSheet is { } sheet)
        {
            banners.Add(RenderConsentSheet(sheet));
        }

        Node searchNode = controls is { } uiSearch
            ? uiSearch.SearchBox("marketplace:search", "Search skills and apps…", value: state.SearchQuery, onSearch: Sends(new MarketplaceSearch()))
            : SearchField("Search skills and apps…")
                .Key("marketplace:search")
                .NoLabel()
                .Value(state.SearchQuery)
                .SendsOnChange(Sends(new MarketplaceSearch()));

        var skillsTabCount = capabilitySkills.Length + experiences.Length;
        var tabItems = new TabStripItem[]
        {
            new("all", "All"),
            new("experiences", "Skills", Icon: "sparkles", Badge: $"{skillsTabCount}"),
            new("skills", "Micro-Models", Icon: "cpu", Badge: $"{microModels.Length}"),
            new("apps", "Apps", Icon: "layout-grid", Badge: $"{apps.Length}"),
        };

        Node tabsNode = controls is { } uiTabs
            ? uiTabs.Tabs("marketplace:tabs", tabItems, selectedId: state.Tab, onSelect: Sends(new MarketplaceSetTab()))
            : HStack(Space.Xs)[
                TabPill("all", "All", state.Tab),
                TabPill("experiences", $"Skills ({skillsTabCount})", state.Tab),
                TabPill("skills", $"Micro-Models ({microModels.Length})", state.Tab),
                TabPill("apps", $"Apps ({apps.Length})", state.Tab)
            ];

        var catalogItems = new List<ListBoxItem>();
        var seenCompositeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (state.Tab is "all" or "experiences")
        {
            var skillsGroupCount = filteredCapabilitySkills.Length + filteredExperiences.Length;
            foreach (var skill in filteredCapabilitySkills)
            {
                var compositeId = $"marketplace:skill:{skill.SkillId}";
                if (!seenCompositeIds.Add(compositeId))
                {
                    continue;
                }

                var isInstalled = installedSkillSet.Contains(skill.SkillId);
                var isInhibited = inhibitedSkillSet.Contains(skill.SkillId);
                var badgeText = isInhibited ? "Paused" : isInstalled ? "Installed" : $"v{skill.Version}";
                var badgeTone = isInhibited ? "working" : isInstalled ? "done" : "neutral";
                var summary = !string.IsNullOrWhiteSpace(skill.Summary)
                    ? skill.Summary
                    : "Ready-to-use workspace skill.";

                catalogItems.Add(new ListBoxItem(
                    Id: compositeId,
                    Title: skill.Title,
                    Subtitle: summary,
                    Group: $"Skills ({skillsGroupCount})",
                    Icon: ResolveSkillIcon(skill),
                    Badge: badgeText,
                    BadgeTone: badgeTone));
            }

            foreach (var exp in filteredExperiences)
            {
                var compositeId = $"marketplace:exp:{exp.ExperienceId}";
                if (!seenCompositeIds.Add(compositeId))
                {
                    continue;
                }

                var isInstalled = installedMap.TryGetValue(exp.ExperienceId, out var inst);
                var hasUpdate = isInstalled && (!string.Equals(inst!.Sha256, exp.Sha256, StringComparison.OrdinalIgnoreCase)
                    || AppVersions.Compare(exp.Version, inst.Version) > 0);
                var badgeText = hasUpdate ? "Update" : isInstalled ? "Installed" : $"v{exp.Version}";
                var badgeTone = hasUpdate ? "accent" : isInstalled ? "done" : "neutral";
                var summary = !string.IsNullOrWhiteSpace(exp.Summary)
                    ? exp.Summary
                    : "Verified workspace skill.";

                catalogItems.Add(new ListBoxItem(
                    Id: compositeId,
                    Title: exp.Title,
                    Subtitle: summary,
                    Group: $"Skills ({skillsGroupCount})",
                    Icon: ResolveSkillIcon(exp),
                    Badge: badgeText,
                    BadgeTone: badgeTone));
            }
        }

        if (state.Tab is "all" or "skills")
        {
            foreach (var skill in filteredMicroModels)
            {
                var compositeId = $"marketplace:skill:{skill.SkillId}";
                if (!seenCompositeIds.Add(compositeId))
                {
                    continue;
                }

                var isInstalled = installedSkillSet.Contains(skill.SkillId);
                var isInhibited = inhibitedSkillSet.Contains(skill.SkillId);
                var badgeText = isInhibited ? "Paused" : isInstalled ? "Installed" : $"v{skill.Version}";
                var badgeTone = isInhibited ? "working" : isInstalled ? "done" : "accent";
                var summary = !string.IsNullOrWhiteSpace(skill.Summary)
                    ? skill.Summary
                    : $"Instant local capability · {FormatBundleSize(skill.TotalSizeBytes)}";

                catalogItems.Add(new ListBoxItem(
                    Id: compositeId,
                    Title: skill.Title,
                    Subtitle: summary,
                    Group: $"Micro-Models ({filteredMicroModels.Length})",
                    Icon: string.IsNullOrWhiteSpace(skill.Icon) ? "cpu" : skill.Icon,
                    Badge: badgeText,
                    BadgeTone: badgeTone));
            }
        }

        if (state.Tab is "all" or "apps")
        {
            foreach (var app in filteredApps)
            {
                var appId = $"{app.Publisher}/{app.Name}";
                var compositeId = $"marketplace:app:{appId}";
                if (!seenCompositeIds.Add(compositeId))
                {
                    continue;
                }

                var badgeTone = app.UpdateAvailable ? "accent" : app.Installed ? "done" : "neutral";
                var badgeText = app.UpdateAvailable ? "Update" : app.Installed ? "Installed" : null;
                var subtitle = !string.IsNullOrWhiteSpace(app.Description)
                    ? app.Description
                    : (string.IsNullOrWhiteSpace(app.Publisher) ? app.Name : appId);

                catalogItems.Add(new ListBoxItem(
                    Id: compositeId,
                    Title: app.Title,
                    Subtitle: subtitle,
                    Group: $"Apps ({filteredApps.Length})",
                    Icon: ResolveAppIcon(app),
                    Badge: badgeText,
                    BadgeTone: badgeTone));
            }
        }

        var selectedCompositeId = string.Equals(state.SelectedKind, "skill", StringComparison.Ordinal) && !string.IsNullOrEmpty(state.SelectedId)
            ? $"marketplace:skill:{state.SelectedId}"
            : string.Equals(state.SelectedKind, "experience", StringComparison.Ordinal) && !string.IsNullOrEmpty(state.SelectedId)
                ? $"marketplace:exp:{state.SelectedId}"
                : string.Equals(state.SelectedKind, "app", StringComparison.Ordinal) && !string.IsNullOrEmpty(state.SelectedId)
                    ? $"marketplace:app:{state.SelectedId}"
                    : null;

        Node? heroBanner = string.IsNullOrWhiteSpace(state.SearchQuery) && catalogItems.Count > 0
            ? RenderEditorialHeroBanner(catalogItems[0])
            : null;

        Node catalogListNode = catalogItems.Count == 0
            ? VStack(Space.Md)[
                Lottie(MotionAssets.EmptyBrain, width: 52, height: 52, fallbackIcon: "sparkles", automationName: "Empty catalog"),
                Empty(
                    "No Matching Items",
                    string.IsNullOrWhiteSpace(state.SearchQuery)
                        ? "Refresh the catalog to browse skills and workspace apps."
                        : $"Nothing matched '{state.SearchQuery}'.")
            ]
            : controls is { } uiList
                ? uiList.ListView(
                    key: "marketplace:catalog",
                    items: catalogItems,
                    selectedId: selectedCompositeId,
                    showAppIcons: true,
                    automationName: "Marketplace catalog",
                    onSelect: Sends(new MarketplaceSelectCatalogItem()))
                : RenderEditorialCardGrid(catalogItems, selectedCompositeId);

        var masterPane = heroBanner is not null
            ? VStack(Space.Md)[
                searchNode,
                tabsNode,
                heroBanner,
                catalogListNode
            ]
            : VStack(Space.Md)[
                searchNode,
                tabsNode,
                catalogListNode
            ];

        var detailPane = RenderInspector(state, installedMap, installedSkillSet, inhibitedSkillSet, controls);
        Node? bannerStack = banners.Count switch
        {
            0 => null,
            1 => banners[0],
            _ => VStack(Space.Sm, [.. banners]),
        };

        return MasterDetail(
            key: "marketplace-shell",
            title: "Marketplace",
            subtitle: "Verified skills and workspace apps for your brain.",
            master: masterPane,
            detail: detailPane,
            headerActions: refreshAction,
            banner: bannerStack,
            masterWidth: 348);
    }

    private static Node RenderEditorialHeroBanner(ListBoxItem featured)
    {
        var ctaLabel = string.Equals(featured.Badge, "Installed", StringComparison.OrdinalIgnoreCase)
            ? "Open"
            : string.Equals(featured.Badge, "Update", StringComparison.OrdinalIgnoreCase)
                ? "Update"
                : "Get";

        return Card(
            featured.Title,
            string.IsNullOrWhiteSpace(featured.Subtitle) ? "Featured in Marketplace." : featured.Subtitle)[
            HStack(Space.Sm)[
                MutedText("Featured"),
                FlexSpacer(),
                PrimaryButton(ctaLabel)
                    .Small()
                    .Key($"marketplace:hero-cta:{featured.Id}")
                    .Sends(new MarketplaceSelectCatalogItem(featured.Id))
                    .ToNode()
            ]
        ];
    }

    private static Node RenderEditorialCardGrid(IReadOnlyList<ListBoxItem> items, string? selectedCompositeId)
    {
        var cards = items.Select(item =>
        {
            var isSelected = string.Equals(item.Id, selectedCompositeId, StringComparison.OrdinalIgnoreCase);
            var ctaLabel = string.Equals(item.Badge, "Installed", StringComparison.OrdinalIgnoreCase)
                ? "Open"
                : string.Equals(item.Badge, "Update", StringComparison.OrdinalIgnoreCase)
                    ? "Update"
                    : "Get";

            return (Node)Card(item.Title, item.Subtitle ?? string.Empty)[
                NavItem(
                    key: item.Id,
                    label: item.Title,
                    icon: item.Icon ?? "layout-grid",
                    action: item.Id,
                    selected: isSelected,
                    badge: item.Badge,
                    command: Sends(new MarketplaceSelectCatalogItem(item.Id)),
                    subtitle: item.Subtitle),
                HStack(Space.Sm)[
                    FlexSpacer(),
                    PrimaryButton(ctaLabel)
                        .Small()
                        .Key($"marketplace:card-cta:{item.Id}")
                        .Sends(new MarketplaceSelectCatalogItem(item.Id))
                        .ToNode()
                ]
            ];
        }).ToArray();

        return Grid(2, Space.Sm, cards);
    }

    private static T[] DeduplicateByKey<T>(IEnumerable<T>? source, Func<T, string?> keySelector)
    {
        if (source is null)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<T>();
        foreach (var item in source)
        {
            if (item is null)
            {
                continue;
            }

            var rawKey = keySelector(item);
            if (!string.IsNullOrWhiteSpace(rawKey) && seen.Add(rawKey.Trim()))
            {
                result.Add(item);
            }
        }

        return [.. result];
    }

    private static string ResolveAppIcon(GalleryEntry app)
    {
        var name = app.Name.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(name))
        {
            return name;
        }

        return string.IsNullOrWhiteSpace(app.Icon) ? "app-window" : app.Icon;
    }

    private static string ResolveSkillIcon(SkillManifest skill)
    {
        if (skill.SkillId.Contains("creative-studio", StringComparison.OrdinalIgnoreCase))
        {
            return "artcraft:artcraft";
        }
        if (skill.SkillId.Contains("aspire", StringComparison.OrdinalIgnoreCase))
        {
            return "brand:aspire";
        }

        return string.IsNullOrWhiteSpace(skill.Icon) ? "sparkles" : skill.Icon;
    }

    private static string ResolveSkillIcon(ExperienceManifest exp)
    {
        if (exp.ExperienceId.Contains("creative-studio", StringComparison.OrdinalIgnoreCase))
        {
            return "artcraft:artcraft";
        }
        if (exp.ExperienceId.Contains("aspire", StringComparison.OrdinalIgnoreCase))
        {
            return "brand:aspire";
        }

        return string.IsNullOrWhiteSpace(exp.Icon) ? "sparkles" : exp.Icon;
    }

    private static Node RenderConsentSheet(MarketplaceConsentSheet sheet)
    {
        var shortSha = sheet.ApprovedToken.Length > 12 ? sheet.ApprovedToken[..12] + "…" : sheet.ApprovedToken;
        var fields = new List<RecordFieldNode>
        {
            new("Publisher", sheet.Publisher),
            new("Version", $"{sheet.Version} ({shortSha})"),
            new("Capabilities", sheet.RequiredRights.Length == 0 ? "Local workspace only (no external connectors)" : string.Join(", ", sheet.RequiredRights)),
        };
        var additions = new List<string>();
        if (sheet.ScreenKeys.Length > 0)
        {
            additions.Add($"{sheet.ScreenKeys.Length} window(s): {string.Join(", ", sheet.ScreenKeys)}");
        }
        if (sheet.ScriptIds.Length > 0)
        {
            additions.Add($"{sheet.ScriptIds.Length} background skill(s)");
        }
        if (sheet.OwnerRuleCount > 0)
        {
            additions.Add($"{sheet.OwnerRuleCount} standing rule(s)");
        }
        if (additions.Count > 0)
        {
            fields.Add(new("Workspace Additions", string.Join(" · ", additions)));
        }

        var confirmButton = sheet.Kind switch
        {
            "experience" => PrimaryButton(sheet.IsUpdate ? "Approve & Update Skill" : "Approve & Install Skill", "shield-check")
                .Small()
                .Key("marketplace:consent-confirm-exp")
                .Sends(new MarketplaceConfirmInstallExperience(sheet.TargetId, sheet.ApprovedToken))
                .ToNode(),
            "app-update" => PrimaryButton("Approve & Update App", "shield-check")
                .Small()
                .Key("marketplace:consent-confirm-app-update")
                .Sends(new MarketplaceUpdateApp(sheet.TargetId, sheet.ApprovedToken))
                .ToNode(),
            _ => PrimaryButton("Approve & Install App", "shield-check")
                .Small()
                .Key("marketplace:consent-confirm-app")
                .Sends(new MarketplaceInstallApp(sheet.Publisher, sheet.TargetId, sheet.ApprovedToken))
                .ToNode(),
        };

        var cancelBtn = GhostButton("Cancel")
            .Small()
            .Key("marketplace:consent-cancel")
            .Sends(new MarketplaceCloseConsent())
            .ToNode();

        return Card(
            sheet.IsUpdate ? $"Review & Update · {sheet.Title}" : $"Review & Install · {sheet.Title}",
            "Verify requested workspace capabilities before installing.")[
            RecordCard("Capability Consent", sheet.Title, fields),
            HStack(Space.Sm)[
                confirmButton,
                cancelBtn
            ]
        ];
    }

    private static Node RenderInspector(
        MarketplaceAppState state,
        IReadOnlyDictionary<string, InstalledExperienceRecord> installedMap,
        HashSet<string> installedSkillSet,
        HashSet<string> inhibitedSkillSet,
        ScreenControlKit? controls)
    {
        if (string.Equals(state.SelectedKind, "skill", StringComparison.Ordinal) && state.SelectedSkill is { } skillBundle)
        {
            return RenderSkillDetail(skillBundle, state, installedSkillSet, inhibitedSkillSet, controls);
        }

        if (string.Equals(state.SelectedKind, "experience", StringComparison.Ordinal) && state.SelectedExperience is { } bundle)
        {
            return RenderExperienceDetail(bundle, state.SelectedFile, installedMap, controls);
        }

        if (string.Equals(state.SelectedKind, "app", StringComparison.Ordinal) && state.SelectedApp is { } appDetail)
        {
            return RenderAppDetail(appDetail);
        }

        return VStack(Space.Md)[
            Lottie(MotionAssets.EmptyBrain, width: 56, height: 56, fallbackIcon: "sparkles", automationName: "Select an item"),
            Empty(
                "Select an item",
                "Choose a skill or app on the left to review its permissions, quality checks, and sharing options.")
        ];
    }

    private static Node RenderSkillDetail(
        SkillBundle bundle,
        MarketplaceAppState state,
        HashSet<string> installedSkillSet,
        HashSet<string> inhibitedSkillSet,
        ScreenControlKit? controls)
    {
        var manifest = bundle.Manifest;
        var cert = bundle.EvalCertificate;
        var normalizedSkillId = SkillIdentityMigration.NormalizeId(manifest.SkillId);
        var isInstalled = installedSkillSet.Contains(normalizedSkillId);
        var isInhibited = inhibitedSkillSet.Contains(normalizedSkillId);

        var isMicroModel = manifest.CompiledHeadCount > 0;
        var actions = new List<Node>();
        if (!isInstalled)
        {
            actions.Add(PrimaryButton(isMicroModel ? "Install Micro-Model" : "Install Skill", "download")
                .Small()
                .Key($"marketplace:install-skill:{manifest.SkillId}")
                .Sends(new MarketplaceInstallSkill(manifest.SkillId, bundle.Sha256))
                .ToNode());
        }
        else
        {
            actions.Add(DangerButton("Uninstall", "trash-2")
                .Small()
                .Key($"marketplace:uninstall-skill:{manifest.SkillId}")
                .Sends(new MarketplaceUninstallSkill(manifest.SkillId))
                .ToNode());

            if (isMicroModel && !isInhibited)
            {
                actions.Add(GhostButton("Inhibit (-1.0f)", "pause-circle")
                    .Small()
                    .Key($"marketplace:inhibit-skill:{manifest.SkillId}")
                    .Sends(new MarketplaceInhibitSkill(manifest.SkillId))
                    .ToNode());
            }

            var firstScriptId = bundle.Scripts?.FirstOrDefault()?.ScriptId;
            if (!isMicroModel && !string.IsNullOrWhiteSpace(firstScriptId))
            {
                actions.Add(GhostButton("Edit in Creator ↗", "code")
                    .Small()
                    .Key("marketplace:open-in-creator")
                    .WithIntent(IntentKind.OpenWindow, $"os://window/open?app=creator&input={Uri.EscapeDataString(firstScriptId)}")
                    .ToNode());
            }
        }

        actions.Add(GhostButton("Share via Mesh", "share-2")
            .Small()
            .Key($"marketplace:share-skill:{manifest.SkillId}")
            .Sends(new MarketplaceShareSkill(manifest.SkillId, state.ShareTargetPeerId))
            .ToNode());

        actions.Add(GhostButton("Publish Skill", "upload")
            .Small()
            .Key("marketplace:publish-skill")
            .Sends(new MarketplacePublishSkill(manifest.SkillId, manifest.Version))
            .ToNode());

        var statusKind = isInhibited ? StatusKind.Working : isInstalled ? StatusKind.Done : StatusKind.Idle;
        var statusLabel = isInhibited
            ? "Inhibited (-1.0f)"
            : isInstalled
                ? (isMicroModel ? $"Mastered · v{manifest.Version}" : $"Installed · v{manifest.Version}")
                : $"Ready · v{manifest.Version}";
        var masteryState = isInhibited ? "inhibited" : isInstalled ? "mastered" : "pending";
        var masteryBadgeLabel = isInhibited ? "Inhibited (-1.0f)" : isInstalled ? "Mastered" : "Ready";
        var passGainPp = (cert.HeldOutPassAt1 - cert.BaselinePassAt1) * 100.0;
        var sizeLabel = FormatBundleSize(manifest.TotalSizeBytes);

        var certMetrics = Grid(4, Space.Sm)[
            MetricTile(
                "skill-pass1",
                "marketplace",
                "Pass@1",
                $"{cert.HeldOutPassAt1:P0}",
                delta: $"+{passGainPp:0}pp",
                deltaTone: cert.HeldOutPassAt1 >= 0.80 ? "done" : "working",
                statusLabel: $"ECE {cert.ExpectedCalibrationError:F3}",
                statusTone: cert.ExpectedCalibrationError <= 0.08 ? "done" : "accent"),
            MetricTile(
                "skill-offload",
                "marketplace",
                "Speed",
                $"{cert.OffloadRatio:P0}",
                delta: isMicroModel ? $"{bundle.CompiledHeads.Length} capability(s)" : $"{bundle.Scripts?.Length ?? 0} tool(s)",
                deltaTone: "done",
                statusLabel: isMicroModel ? "Instant local" : "Sandboxed",
                statusTone: "done"),
            MetricTile(
                "skill-bdd",
                "marketplace",
                "Quality Checks",
                $"{cert.BddPassedCount}/{cert.BddTotalCount}",
                delta: cert.FoilFalsePositives == 0 ? "All checks passed" : $"{cert.FoilFalsePositives} warning(s)",
                deltaTone: cert.FoilFalsePositives == 0 ? "done" : "error",
                statusLabel: cert.BddTotalCount > 0 && cert.BddPassedCount == cert.BddTotalCount ? "Verified" : "Pending",
                statusTone: cert.BddTotalCount > 0 && cert.BddPassedCount == cert.BddTotalCount ? "done" : "working"),
            MetricTile(
                "skill-size",
                "marketplace",
                "Size",
                sizeLabel,
                delta: $"{manifest.ZettelCount} note(s)",
                deltaTone: "neutral",
                statusLabel: $"{manifest.RuleCount} rule(s)",
                statusTone: "neutral")
        ];

        var boundSet = new HashSet<string>(state.BoundEntities ?? [], StringComparer.OrdinalIgnoreCase);
        var missingSet = new HashSet<string>(state.MissingEntities ?? [], StringComparer.OrdinalIgnoreCase);
        var requiredContracts = manifest.RequiredEntityContracts ?? [];

        Node entityRow = requiredContracts.Length == 0
            ? StatusWord(StatusKind.Done, "Runs locally · No extra permissions needed")
            : OverflowSafeActionRow(
                [
                    .. requiredContracts.Select(contract =>
                    {
                        var isBound = boundSet.Contains(contract) && !missingSet.Contains(contract);
                        var friendly = FormatPermissionLabel(contract);
                        return (Node)StatusWord(
                            isBound ? StatusKind.Done : StatusKind.Error,
                            isBound ? $"Connected · {friendly}" : $"Needs access · {friendly}");
                    }),
                ],
                maxVisible: 4,
                overflowLabel: "Permissions",
                automationName: "Required permissions");

        var permissionsCard = Card(
            "Permissions",
            "What this item can access in your workspace.")[entityRow];

        var drawerToggle = GhostButton(
                state.ShowVerificationDrawer ? "Hide EvalCertificate & :7443 Mesh" : "EvalCertificate & :7443 Mesh details",
                state.ShowVerificationDrawer ? "chevron-up" : "chevron-down")
            .Small()
            .Key("marketplace:toggle-verification-drawer")
            .Sends(new MarketplaceToggleVerificationDrawer())
            .ToNode();

        var sharedCount = state.SharedSkillCards?.Count(c =>
            string.Equals(c.SkillId, manifest.SkillId, StringComparison.OrdinalIgnoreCase)) ?? 0;
        var verificationDrawer = state.ShowVerificationDrawer
            ? Card(
                "EvalCertificate & :7443 Mesh",
                "Cryptographic verification and peer-to-peer Mesh distribution.")[
                RecordCard(
                    "EvalCertificate",
                    manifest.Title,
                    [
                        new("SHA-256", ShortSha(bundle.Sha256)),
                        new("Held-out Pass@1", $"{cert.HeldOutPassAt1:P0} (baseline {cert.BaselinePassAt1:P0})"),
                        new("Calibration ECE", $"{cert.ExpectedCalibrationError:F3}"),
                        new("Quality Checks", $"{cert.BddPassedCount}/{cert.BddTotalCount} passed"),
                        new(":7443 Mesh", sharedCount > 0 ? $"Shared with {sharedCount} peer(s)" : "Ready to share over :7443 Mesh"),
                    ])
            ]
            : null;

        var metricsSummary = isMicroModel
            ? $"{bundle.CompiledHeads.Length} capability(s) · {manifest.ZettelCount} note(s) · {manifest.RuleCount} rule(s)"
            : $"{bundle.Scripts?.Length ?? 0} tool(s) · {bundle.FeatureFiles?.Length ?? 0} check(s)"
                + (manifest.ScreenAppKeys is { Length: > 0 } keys ? $" · Screen(s): {string.Join(", ", keys)}" : string.Empty);

        var nodes = new List<Node>
        {
            RenderDetailHeader(
                manifest.Title,
                $"@{manifest.Publisher} · SHA {ShortSha(bundle.Sha256)}",
                actions,
                $"{manifest.Title} actions"),
            VStack(Space.Xs)[
                HStack(Space.Sm)[
                    Lottie(
                        MotionAssets.SkillMastery,
                        width: 36,
                        height: 36,
                        loop: isInstalled && !isInhibited,
                        autoplay: true,
                        fallbackIcon: "sparkles",
                        automationName: $"{manifest.Title} mastery animation"),
                    MasteryBadge(
                        masteryBadgeLabel,
                        passRate: cert.HeldOutPassAt1,
                        ece: cert.ExpectedCalibrationError,
                        state: masteryState,
                        bddPassed: cert.BddPassedCount,
                        bddTotal: cert.BddTotalCount,
                        automationName: $"{manifest.Title} mastery badge")
                ],
                HStack(Space.Sm)[
                    StatusWord(statusKind, statusLabel),
                    MutedText(metricsSummary)
                ]
            ],
            certMetrics,
            permissionsCard,
            drawerToggle,
            Text(string.IsNullOrWhiteSpace(manifest.Summary) ? "No summary provided." : manifest.Summary),
        };
        if (verificationDrawer is not null)
        {
            nodes.Insert(nodes.Count - 1, verificationDrawer);
        }

        var files = new List<(string Key, string Label, string Content, string Language)>();
        foreach (var script in bundle.Scripts ?? [])
        {
            var shortName = script.ScriptId.Contains('/', StringComparison.Ordinal)
                ? script.ScriptId[(script.ScriptId.LastIndexOf('/') + 1)..]
                : script.ScriptId;
            files.Add(($"cs:{script.ScriptId}", $"{shortName}.cs", script.Source, "csharp"));
        }

        foreach (var feature in bundle.FeatureFiles ?? [])
        {
            files.Add(($"feature:{feature.Path}", feature.Path, feature.Content, "gherkin"));
        }

        if (files.Count > 0)
        {
            var active = files.FirstOrDefault(f => string.Equals(f.Key, state.SelectedFile, StringComparison.Ordinal));
            if (string.IsNullOrEmpty(active.Key))
            {
                active = files[0];
            }

            if (files.Count > 1)
            {
                var fileTabs = files
                    .Select(f => new TabStripItem(f.Key, f.Label, Icon: f.Language == "csharp" ? "code" : Icons.FileText))
                    .ToArray();
                nodes.Add(controls is { } uiFileTabs
                    ? uiFileTabs.Tabs("marketplace:files", fileTabs, selectedId: active.Key, onSelect: Sends(new MarketplaceSelectFile()))
                    : OverflowSafeActionRow(
                        [
                            .. files.Select(f =>
                            {
                                var isCurrent = string.Equals(f.Key, active.Key, StringComparison.Ordinal);
                                return (isCurrent ? PrimaryButton(f.Label, "code") : GhostButton(f.Label, "code"))
                                    .Small()
                                    .Key($"marketplace:file:{f.Key}")
                                    .Sends(new MarketplaceSelectFile(f.Key))
                                    .ToNode();
                            })
                        ],
                        maxVisible: 4,
                        overflowLabel: "Files",
                        automationName: "Skill files"));
            }

            nodes.Add(CodeFeatureBlock(
                active.Label,
                active.Content,
                language: active.Language,
                showLineNumbers: true,
                allowCopy: true,
                maxHeight: 420,
                automationName: active.Label));
        }

        if (bundle.OwnerRules is { Length: > 0 } ownerRules)
        {
            nodes.Add(Table(
                "Standing Rules",
                ["Subject", "Rule", "Importance"],
                [.. ownerRules.Select(static r => (IReadOnlyList<string>)[r.Subject, r.RuleText, $"{r.Importance}"])]));
        }

        return VStack(Space.Md, [.. nodes]);
    }

    private static string FormatBundleSize(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 KiB";
        }

        return bytes >= 1024L * 1024L
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024.0):F2} MB")
            : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{bytes / 1024.0:F1} KiB");
    }

    private static Node RenderExperienceDetail(
        ExperienceBundle bundle,
        string? selectedFile,
        IReadOnlyDictionary<string, InstalledExperienceRecord> installedMap,
        ScreenControlKit? controls)
    {
        var manifest = bundle.Manifest;
        var normalizedExperienceId = SkillIdentityMigration.NormalizeId(manifest.ExperienceId);
        var isInstalled = installedMap.TryGetValue(normalizedExperienceId, out var installed);
        var hasUpdate = isInstalled && (!string.Equals(installed!.Sha256, bundle.Sha256, StringComparison.OrdinalIgnoreCase)
            || AppVersions.Compare(manifest.Version, installed.Version) > 0);

        var actions = new List<Node>();
        if (!isInstalled)
        {
            actions.Add(PrimaryButton("Install Skill", "download")
                .Small()
                .Key($"marketplace:install-exp:{manifest.ExperienceId}")
                .Sends(new MarketplaceOpenExperienceConsent(manifest.ExperienceId, bundle.Sha256))
                .ToNode());
        }
        else
        {
            if (hasUpdate)
            {
                actions.Add(PrimaryButton("Update Skill", "arrow-up-circle")
                    .Small()
                    .Key($"marketplace:update-exp:{manifest.ExperienceId}")
                    .Sends(new MarketplaceOpenExperienceConsent(manifest.ExperienceId, bundle.Sha256))
                    .ToNode());
            }

            var firstScriptId = installed!.MountedScripts.FirstOrDefault() ?? bundle.Scripts.FirstOrDefault()?.ScriptId;
            if (!string.IsNullOrWhiteSpace(firstScriptId))
            {
                actions.Add(GhostButton("Edit in Creator ↗", "code")
                    .Small()
                    .Key("marketplace:open-in-creator")
                    .WithIntent(IntentKind.OpenWindow, $"os://window/open?app=creator&input={Uri.EscapeDataString(firstScriptId)}")
                    .ToNode());
            }

            actions.Add(DangerButton("Uninstall", "trash-2")
                .Small()
                .Key($"marketplace:uninstall-exp:{manifest.ExperienceId}")
                .Sends(new MarketplaceUninstallExperience(manifest.ExperienceId))
                .ToNode());
        }

        var statusKind = hasUpdate ? StatusKind.NeedsYou : isInstalled ? StatusKind.Done : StatusKind.Idle;
        var statusLabel = hasUpdate ? "Update available" : isInstalled ? $"Installed · v{installed!.Version}" : $"v{manifest.Version} · @{manifest.Publisher}";
        var contractsSummary = bundle.RequiredContracts.Length == 0
            ? "Local workspace only"
            : string.Join(", ", bundle.RequiredContracts);

        var nodes = new List<Node>
        {
            RenderDetailHeader(
                manifest.Title,
                $"@{manifest.Publisher} · SHA {ShortSha(bundle.Sha256)}",
                actions,
                $"{manifest.Title} actions"),
            HStack(Space.Sm)[
                StatusWord(statusKind, statusLabel),
                MutedText($"Capabilities: {contractsSummary}")
            ],
            Text(string.IsNullOrWhiteSpace(manifest.Summary) ? "No summary provided." : manifest.Summary),
        };

        var files = new List<(string Key, string Label, string Content, string Language)>();
        foreach (var script in bundle.Scripts)
        {
            var shortName = script.ScriptId.Contains('/', StringComparison.Ordinal)
                ? script.ScriptId[(script.ScriptId.LastIndexOf('/') + 1)..]
                : script.ScriptId;
            files.Add(($"cs:{script.ScriptId}", $"{shortName}.cs", script.Source, "csharp"));
        }
        foreach (var feature in bundle.FeatureFiles)
        {
            files.Add(($"feature:{feature.Path}", feature.Path, feature.Content, "gherkin"));
        }

        if (files.Count > 0)
        {
            var active = files.FirstOrDefault(f => string.Equals(f.Key, selectedFile, StringComparison.Ordinal));
            if (string.IsNullOrEmpty(active.Key))
            {
                active = files[0];
            }

            if (files.Count > 1)
            {
                var fileTabs = files
                    .Select(f => new TabStripItem(f.Key, f.Label, Icon: f.Language == "csharp" ? "code" : Icons.FileText))
                    .ToArray();
                nodes.Add(controls is { } uiFileTabs
                    ? uiFileTabs.Tabs("marketplace:files", fileTabs, selectedId: active.Key, onSelect: Sends(new MarketplaceSelectFile()))
                    : OverflowSafeActionRow(
                        [
                            .. files.Select(f =>
                            {
                                var isCurrent = string.Equals(f.Key, active.Key, StringComparison.Ordinal);
                                return (isCurrent ? PrimaryButton(f.Label, "code") : GhostButton(f.Label, "code"))
                                    .Small()
                                    .Key($"marketplace:file:{f.Key}")
                                    .Sends(new MarketplaceSelectFile(f.Key))
                                    .ToNode();
                            })
                        ],
                        maxVisible: 4,
                        overflowLabel: "Files",
                        automationName: "Experience files"));
            }

            nodes.Add(CodeBlock(active.Label, active.Content, language: active.Language, maxHeight: 480));
        }

        if (bundle.OwnerRules.Length > 0)
        {
            nodes.Add(Table(
                "Standing Rules",
                ["Subject", "Rule", "Importance"],
                [.. bundle.OwnerRules.Select(static r => (IReadOnlyList<string>)[r.Subject, r.RuleText, $"{r.Importance}"])]));
        }

        return VStack(Space.Md, [.. nodes]);
    }

    private static string ShortSha(string? sha)
        => string.IsNullOrWhiteSpace(sha) ? "none" : (sha.Length <= 12 ? sha : sha[..12]);

    private static Node RenderAppDetail(AppDetail detail)
    {
        var actions = new List<Node>();
        var isInstalled = detail.Status is "installed" or "update";
        if (!isInstalled)
        {
            actions.Add(PrimaryButton("Install App", "download")
                .Small()
                .Key($"marketplace:install-app:{detail.Publisher}/{detail.App}")
                .Sends(new MarketplaceInstallApp(detail.Publisher, detail.App))
                .ToNode());
        }
        else
        {
            if (detail.Status == "update" && !string.IsNullOrWhiteSpace(detail.InstalledName))
            {
                actions.Add(PrimaryButton("Update App", "arrow-up-circle")
                    .Small()
                    .Key($"marketplace:update-app:{detail.InstalledName}")
                    .Sends(new MarketplaceUpdateApp(detail.InstalledName))
                    .ToNode());
            }

            if (!string.IsNullOrWhiteSpace(detail.InstalledName) && !ShippedApps.Roots.Contains(detail.InstalledName))
            {
                actions.Add(DangerButton("Uninstall", "trash-2")
                    .Small()
                    .Key($"marketplace:uninstall-app:{detail.InstalledName}")
                    .Sends(new MarketplaceUninstallApp(detail.InstalledName))
                    .ToNode());
            }
        }

        var reqRights = new List<string>();
        reqRights.AddRange(detail.Requires?.Capabilities ?? []);
        reqRights.AddRange(detail.Requires?.SemanticTypes ?? []);
        reqRights.AddRange(detail.Requires?.Connectors ?? []);
        reqRights.AddRange(detail.Requires?.Secrets ?? []);

        return VStack(Space.Md)[
            RenderDetailHeader(
                detail.Title,
                $"@{detail.Publisher}/{detail.App}",
                actions,
                $"{detail.Title} actions"),
            Text(string.IsNullOrWhiteSpace(detail.Description) ? "No description provided." : detail.Description),
            RecordCard(
                "Package Manifest",
                detail.Title,
                [
                    new("Publisher", detail.Publisher),
                    new("Latest Version", detail.LatestVersion ?? "—"),
                    new("Installed Version", detail.InstalledVersion ?? "Not installed"),
                    new("Capabilities", reqRights.Count == 0 ? "Local workspace only" : string.Join(", ", reqRights)),
                    new("Slots", detail.Slots.Length == 0 ? "None" : string.Join(", ", detail.Slots.Select(static s => $"{s.Name} ({s.Binds})"))),
                ])
        ];
    }

    private static Surface RenderDetailHeader(
        string title,
        string? subtitle,
        IReadOnlyList<Node> actions,
        string automationName)
    {
        var items = new List<Node>();
        if (!string.IsNullOrWhiteSpace(title) || !string.IsNullOrWhiteSpace(subtitle))
        {
            items.Add(new Heading(title, 4, subtitle));
        }

        if (actions.Count > 0)
        {
            items.Add(OverflowSafeActionRow(
                actions,
                maxVisible: 2,
                overflowLabel: "More",
                alignment: "start",
                automationName: automationName));
        }

        return new Surface([new Column(items) { Gap = Space.Sm }], SurfaceKind.Subtle, Padding: 10);
    }

    private static Node TabPill(string id, string label, string active)
        => (string.Equals(id, active, StringComparison.OrdinalIgnoreCase) ? PrimaryButton(label) : GhostButton(label))
            .Small()
            .Key($"marketplace:tab:{id}")
            .Sends(new MarketplaceSetTab(id))
            .ToNode();

    private static string FormatPermissionLabel(string contract) => contract.Trim().ToLowerInvariant() switch
    {
        "entity.docs.official" => $"Official docs ({contract})",
        "entity.vcs" => $"Source code & Git ({contract})",
        "entity.canvas.raster" => $"ArtCraft canvas ({contract})",
        "files.read" => $"Read files ({contract})",
        "files.write" => $"Edit files ({contract})",
        "rooms.edit" => $"Edit shared rooms ({contract})",
        _ => contract,
    };

    private static string AppCategory(GalleryEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Kind))
        {
            return string.Empty;
        }

        return string.Equals(entry.Kind, "app", StringComparison.OrdinalIgnoreCase)
            ? "Apps"
            : entry.Kind.Trim();
    }

    private static SkillManifest[] FilterSkills(SkillManifest[] all, string query, string category)
    {
        var q = query?.Trim() ?? string.Empty;
        var allCategories = string.IsNullOrWhiteSpace(category)
            || string.Equals(category, "all", StringComparison.OrdinalIgnoreCase);
        return
        [
            .. all.Where(s =>
                (allCategories || string.Equals(s.Category, category, StringComparison.OrdinalIgnoreCase))
                && (q.Length == 0
                    || s.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || s.Summary.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || s.SkillId.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || s.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || s.Category.Contains(q, StringComparison.OrdinalIgnoreCase))),
        ];
    }

    private static ExperienceManifest[] FilterExperiences(ExperienceManifest[] all, string query, string category)
    {
        var q = query?.Trim() ?? string.Empty;
        var allCategories = string.IsNullOrWhiteSpace(category)
            || string.Equals(category, "all", StringComparison.OrdinalIgnoreCase);
        return
        [
            .. all.Where(e =>
                (allCategories || string.Equals(e.Category, category, StringComparison.OrdinalIgnoreCase))
                && (q.Length == 0
                    || e.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || e.Summary.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || e.ExperienceId.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || e.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || e.Category.Contains(q, StringComparison.OrdinalIgnoreCase))),
        ];
    }

    private static GalleryEntry[] FilterApps(GalleryEntry[] all, string query, string category)
    {
        var q = query?.Trim() ?? string.Empty;
        var allCategories = string.IsNullOrWhiteSpace(category)
            || string.Equals(category, "all", StringComparison.OrdinalIgnoreCase);
        return
        [
            .. all.Where(a =>
                (allCategories
                    || string.Equals(AppCategory(a), category, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(a.Kind, category, StringComparison.OrdinalIgnoreCase))
                && (q.Length == 0
                    || a.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || a.Description.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || a.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || a.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase))),
        ];
    }
}
