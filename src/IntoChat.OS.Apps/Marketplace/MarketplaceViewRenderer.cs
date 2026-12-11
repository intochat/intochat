using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Marketplace;

internal static class MarketplaceViewRenderer
{
    public static Node Render(MarketplaceAppState state, ScreenControlKit? controls = null)
    {
        ArgumentNullException.ThrowIfNull(state);

        var experiences = state.Experiences ?? [];
        var installedExperiences = state.InstalledExperiences ?? [];
        var apps = (state.Apps ?? []).Where(static a => !string.Equals(a.Kind, "connection", StringComparison.OrdinalIgnoreCase)).ToArray();

        var installedMap = installedExperiences.ToDictionary(static e => e.ExperienceId, StringComparer.OrdinalIgnoreCase);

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

        var tabItems = new TabStripItem[]
        {
            new("all", "All"),
            new("experiences", "Skills", Icon: "sparkles", Badge: $"{experiences.Length}"),
            new("apps", "Apps", Icon: "layout-grid", Badge: $"{apps.Length}"),
        };

        Node tabsNode = controls is { } uiTabs
            ? uiTabs.Tabs("marketplace:tabs", tabItems, selectedId: state.Tab, onSelect: Sends(new MarketplaceSetTab()))
            : HStack(Space.Xs)[
                TabPill("all", "All", state.Tab),
                TabPill("experiences", $"Skills ({experiences.Length})", state.Tab),
                TabPill("apps", $"Apps ({apps.Length})", state.Tab)
            ];

        var catalogItems = new List<ListBoxItem>();
        if (state.Tab is "all" or "experiences")
        {
            foreach (var exp in filteredExperiences)
            {
                var isInstalled = installedMap.TryGetValue(exp.ExperienceId, out var inst);
                var hasUpdate = isInstalled && (!string.Equals(inst!.Sha256, exp.Sha256, StringComparison.OrdinalIgnoreCase)
                    || AppVersions.Compare(exp.Version, inst.Version) > 0);
                var badgeText = hasUpdate ? "Update" : isInstalled ? "Installed" : $"v{exp.Version}";
                var badgeTone = hasUpdate ? "accent" : isInstalled ? "done" : "neutral";
                var summary = !string.IsNullOrWhiteSpace(exp.Summary)
                    ? exp.Summary
                    : $"{exp.ScriptCount} skill(s) · {exp.FeatureCount} test(s)";

                catalogItems.Add(new ListBoxItem(
                    Id: $"marketplace:exp:{exp.ExperienceId}",
                    Title: exp.Title,
                    Subtitle: summary,
                    Group: $"Skills ({filteredExperiences.Length})",
                    Icon: ResolveSkillIcon(exp),
                    Badge: badgeText,
                    BadgeTone: badgeTone));
            }
        }

        if (state.Tab is "all" or "apps")
        {
            foreach (var app in filteredApps)
            {
                var badgeTone = app.UpdateAvailable ? "accent" : app.Installed ? "done" : "neutral";
                var badgeText = app.UpdateAvailable ? "Update" : app.Installed ? "Installed" : null;
                var appId = $"{app.Publisher}/{app.Name}";
                var subtitle = !string.IsNullOrWhiteSpace(app.Description)
                    ? app.Description
                    : (string.IsNullOrWhiteSpace(app.Publisher) ? app.Name : appId);

                catalogItems.Add(new ListBoxItem(
                    Id: $"marketplace:app:{appId}",
                    Title: app.Title,
                    Subtitle: subtitle,
                    Group: $"Apps ({filteredApps.Length})",
                    Icon: ResolveAppIcon(app),
                    Badge: badgeText,
                    BadgeTone: badgeTone));
            }
        }

        var selectedCompositeId = string.Equals(state.SelectedKind, "experience", StringComparison.Ordinal) && !string.IsNullOrEmpty(state.SelectedId)
            ? $"marketplace:exp:{state.SelectedId}"
            : string.Equals(state.SelectedKind, "app", StringComparison.Ordinal) && !string.IsNullOrEmpty(state.SelectedId)
                ? $"marketplace:app:{state.SelectedId}"
                : null;

        Node catalogListNode = catalogItems.Count == 0
            ? Empty(
                "No Matching Items",
                string.IsNullOrWhiteSpace(state.SearchQuery)
                    ? "Refresh the catalog to browse skills and workspace apps."
                    : $"Nothing matched '{state.SearchQuery}'.")
            : controls is { } uiList
                ? uiList.ListView(
                    key: "marketplace:catalog",
                    items: catalogItems,
                    selectedId: selectedCompositeId,
                    showAppIcons: true,
                    automationName: "Marketplace catalog",
                    onSelect: Sends(new MarketplaceSelectCatalogItem()))
                : VStack(Space.Xs, [
                    .. catalogItems.Select(item => NavItem(
                        key: item.Id,
                        label: item.Title,
                        icon: item.Icon ?? "layout-grid",
                        action: item.Id,
                        selected: string.Equals(item.Id, selectedCompositeId, StringComparison.OrdinalIgnoreCase),
                        badge: item.Badge,
                        command: Sends(new MarketplaceSelectCatalogItem(item.Id)),
                        subtitle: item.Subtitle)),
                ]);

        var masterPane = VStack(Space.Md)[
            searchNode,
            tabsNode,
            catalogListNode
        ];

        var detailPane = RenderInspector(state, installedMap, controls);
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

    private static string ResolveAppIcon(GalleryEntry app)
    {
        var name = app.Name.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(name))
        {
            return name;
        }

        return string.IsNullOrWhiteSpace(app.Icon) ? "app-window" : app.Icon;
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
        ScreenControlKit? controls)
    {
        if (string.Equals(state.SelectedKind, "experience", StringComparison.Ordinal) && state.SelectedExperience is { } bundle)
        {
            return RenderExperienceDetail(bundle, state.SelectedFile, installedMap, controls);
        }

        if (string.Equals(state.SelectedKind, "app", StringComparison.Ordinal) && state.SelectedApp is { } appDetail)
        {
            return RenderAppDetail(appDetail);
        }

        return Empty(
            "Select a Skill or App",
            "Choose any item on the left to inspect verified C# code, .feature BDD specs, and capability grants.");
    }

    private static Node RenderExperienceDetail(
        ExperienceBundle bundle,
        string? selectedFile,
        IReadOnlyDictionary<string, InstalledExperienceRecord> installedMap,
        ScreenControlKit? controls)
    {
        var manifest = bundle.Manifest;
        var isInstalled = installedMap.TryGetValue(manifest.ExperienceId, out var installed);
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
            HeaderBar(manifest.Title, $"@{manifest.Publisher} · SHA {ShortSha(bundle.Sha256)}", [.. actions]),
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
                    : HStack(Space.Xs, [
                        .. files.Select(f =>
                        {
                            var isCurrent = string.Equals(f.Key, active.Key, StringComparison.Ordinal);
                            return (isCurrent ? PrimaryButton(f.Label, "code") : GhostButton(f.Label, "code"))
                                .Small()
                                .Key($"marketplace:file:{f.Key}")
                                .Sends(new MarketplaceSelectFile(f.Key))
                                .ToNode();
                        })
                    ]));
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
            HeaderBar(detail.Title, $"@{detail.Publisher}/{detail.App}", [.. actions]),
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

    private static Node TabPill(string id, string label, string active)
        => (string.Equals(id, active, StringComparison.OrdinalIgnoreCase) ? PrimaryButton(label) : GhostButton(label))
            .Small()
            .Key($"marketplace:tab:{id}")
            .Sends(new MarketplaceSetTab(id))
            .ToNode();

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
