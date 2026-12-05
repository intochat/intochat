using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Marketplace;

internal static class MarketplaceViewRenderer
{
    public static Node Render(MarketplaceAppState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var experiences = state.Experiences ?? [];
        var installedExperiences = state.InstalledExperiences ?? [];
        var apps = (state.Apps ?? []).Where(static a => !string.Equals(a.Kind, "connection", StringComparison.OrdinalIgnoreCase)).ToArray();

        var installedMap = installedExperiences.ToDictionary(static e => e.ExperienceId, StringComparer.OrdinalIgnoreCase);

        var filteredExperiences = FilterExperiences(experiences, state.SearchQuery, state.Category);
        var filteredApps = FilterApps(apps, state.SearchQuery, state.Category);

        var categories = experiences
            .Select(static e => e.Category)
            .Concat(apps.Select(AppCategory))
            .Where(static c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static c => c, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var headerActions = new List<Node>
        {
            GhostButton("Refresh", "refresh-cw")
                .Small()
                .Key("marketplace:refresh")
                .Sends(new MarketplaceRefresh())
                .ToNode(),
        };

        var topSection = new List<Node>
        {
            HeaderBar("Marketplace", "Browse SHA-verified Experiences, behavior scripts, BDD specs, and workspace apps.", [.. headerActions]),
        };

        if (!string.IsNullOrWhiteSpace(state.Error))
        {
            topSection.Add(Banner("Marketplace notice", state.Error!, tone: "error", key: "marketplace:error"));
        }
        else if (!string.IsNullOrWhiteSpace(state.Status))
        {
            topSection.Add(Banner("Marketplace", state.Status!, tone: "done", key: "marketplace:status"));
        }

        if (state.ConsentSheet is { } sheet)
        {
            topSection.Add(RenderConsentSheet(sheet));
        }

        var filterBar = VStack(Space.Sm)[
            SearchField("Search experiences, behavior scripts, or apps…")
                .Key("marketplace:search")
                .NoLabel()
                .Value(state.SearchQuery)
                .SendsOnChange(Sends(new MarketplaceSearch())),
            HStack(Space.Xs)[
                TabPill("all", "All", state.Tab),
                TabPill("experiences", $"Experiences ({experiences.Length})", state.Tab),
                TabPill("apps", $"Apps ({apps.Length})", state.Tab)
            ],
            HStack(Space.Xs, [
                CategoryPill("all", "All Categories", state.Category),
                .. categories.Select(cat => CategoryPill(cat, cat, state.Category))
            ])
        ];

        var listItems = new List<Node>();
        if (state.Tab is "all" or "experiences")
        {
            var expRows = new List<Node>();
            if (filteredExperiences.Length == 0)
            {
                expRows.Add(MutedText("No matching Experiences found.").ToNode());
            }
            else
            {
                foreach (var exp in filteredExperiences)
                {
                    var isInstalled = installedMap.TryGetValue(exp.ExperienceId, out var inst);
                    var hasUpdate = isInstalled && (!string.Equals(inst!.Sha256, exp.Sha256, StringComparison.OrdinalIgnoreCase)
                        || AppVersions.Compare(exp.Version, inst.Version) > 0);
                    var badgeText = hasUpdate ? "Update" : isInstalled ? "Installed" : $"v{exp.Version}";
                    var badgeKind = hasUpdate ? StatusKind.NeedsYou : isInstalled ? StatusKind.Done : StatusKind.Idle;
                    var selected = string.Equals(state.SelectedKind, "experience", StringComparison.Ordinal)
                        && string.Equals(state.SelectedId, exp.ExperienceId, StringComparison.OrdinalIgnoreCase);

                    expRows.Add(SettingRow(
                        $"marketplace:exp:{exp.ExperienceId}",
                        exp.Title,
                        $"{exp.ExperienceId} · {exp.ScriptCount} script(s) · {exp.FeatureCount} spec(s)",
                        control: HStack(Space.Xs)[
                            StatusPill(badgeKind, badgeText),
                            (selected ? PrimaryButton("Inspect") : Button("Inspect"))
                                .Small()
                                .Key($"marketplace:inspect-exp:{exp.ExperienceId}")
                                .Sends(new MarketplaceSelectExperience(exp.ExperienceId))
                                .ToButton()
                        ]));
                }
            }

            listItems.Add(SettingsSection("experiences", "Experiences", expRows,
                trailing: Text($"{filteredExperiences.Length}").Muted().Tabular().ToNode()));
        }

        if (state.Tab is "all" or "apps")
        {
            var appRows = new List<Node>();
            if (filteredApps.Length == 0)
            {
                appRows.Add(MutedText("No matching apps found.").ToNode());
            }
            else
            {
                foreach (var app in filteredApps)
                {
                    var badgeKind = app.UpdateAvailable ? StatusKind.NeedsYou : app.Installed ? StatusKind.Done : StatusKind.Idle;
                    var badgeText = app.UpdateAvailable ? "Update" : app.Installed ? "Installed" : app.Group;
                    var appId = $"{app.Publisher}/{app.Name}";
                    var selected = string.Equals(state.SelectedKind, "app", StringComparison.Ordinal)
                        && string.Equals(state.SelectedId, appId, StringComparison.OrdinalIgnoreCase);

                    appRows.Add(SettingRow(
                        $"marketplace:app:{appId}",
                        app.Title,
                        string.IsNullOrWhiteSpace(app.Publisher) ? app.Name : $"{app.Publisher}/{app.Name}",
                        control: HStack(Space.Xs)[
                            StatusPill(badgeKind, badgeText),
                            (selected ? PrimaryButton("Inspect") : Button("Inspect"))
                                .Small()
                                .Key($"marketplace:inspect-app:{appId}")
                                .Sends(new MarketplaceSelectApp(app.Publisher, app.Name))
                                .ToButton()
                        ]));
                }
            }

            listItems.Add(SettingsSection("apps", "Apps", appRows,
                trailing: Text($"{filteredApps.Length}").Muted().Tabular().ToNode()));
        }

        var leftPane = VStack(Space.Md, [
            filterBar,
            .. listItems
        ]);

        var rightPane = RenderInspector(state, installedMap);

        return VStack(Space.Md, [
            .. topSection,
            Split(leftPane, rightPane, leadingExtent: 360)
        ]);
    }

    private static Node RenderConsentSheet(MarketplaceConsentSheet sheet)
    {
        var shortSha = sheet.ApprovedToken.Length > 12 ? sheet.ApprovedToken[..12] + "…" : sheet.ApprovedToken;
        var fields = new List<RecordFieldNode>
        {
            new("Publisher", sheet.Publisher),
            new("Version", $"{sheet.Version} ({shortSha})"),
            new("It works through", sheet.RequiredRights.Length == 0 ? "Local workspace only (no external connectors)" : string.Join(", ", sheet.RequiredRights)),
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
            additions.Add($"{sheet.OwnerRuleCount} Ino rule(s)");
        }
        if (additions.Count > 0)
        {
            fields.Add(new("What it adds to Ino & Contacts", string.Join(" · ", additions)));
        }

        Node confirmButton = sheet.Kind switch
        {
            "experience" => PrimaryButton(sheet.IsUpdate ? "Approve & Update Experience" : "Approve & Install Experience", "shield-check")
                .Small()
                .Key("marketplace:consent-confirm-exp")
                .Sends(new MarketplaceConfirmInstallExperience(sheet.TargetId, sheet.ApprovedToken))
                .ToButton(),
            "app-update" => PrimaryButton("Approve & Update App", "shield-check")
                .Small()
                .Key("marketplace:consent-confirm-app-update")
                .Sends(new MarketplaceUpdateApp(sheet.TargetId, sheet.ApprovedToken))
                .ToButton(),
            _ => PrimaryButton("Approve & Install App", "shield-check")
                .Small()
                .Key("marketplace:consent-confirm-app")
                .Sends(new MarketplaceInstallApp(sheet.Publisher, sheet.TargetId, sheet.ApprovedToken))
                .ToButton(),
        };

        return Card(
            sheet.IsUpdate ? $"Review & Update · {sheet.Title}" : $"Review & Install · {sheet.Title}",
            "Review what this package works through and adds to Ino & Contacts before installing.")[
            RecordCard("Allow Sheet", sheet.Title, fields),
            HStack(Space.Sm)[
                confirmButton,
                GhostButton("Cancel")
                    .Small()
                    .Key("marketplace:consent-cancel")
                    .Sends(new MarketplaceCloseConsent())
                    .ToButton()
            ]
        ];
    }

    private static Node RenderInspector(
        MarketplaceAppState state,
        IReadOnlyDictionary<string, InstalledExperienceRecord> installedMap)
    {
        if (string.Equals(state.SelectedKind, "experience", StringComparison.Ordinal) && state.SelectedExperience is { } bundle)
        {
            return RenderExperienceDetail(bundle, installedMap);
        }

        if (string.Equals(state.SelectedKind, "app", StringComparison.Ordinal) && state.SelectedApp is { } appDetail)
        {
            return RenderAppDetail(appDetail);
        }

        return Empty(
            "Select an Experience or App",
            "Inspect English .feature BDD specs, C# Behavior Scripts, and required Twin rights before installing.");
    }

    private static Node RenderExperienceDetail(
        ExperienceBundle bundle,
        IReadOnlyDictionary<string, InstalledExperienceRecord> installedMap)
    {
        var manifest = bundle.Manifest;
        var isInstalled = installedMap.TryGetValue(manifest.ExperienceId, out var installed);
        var hasUpdate = isInstalled && (!string.Equals(installed!.Sha256, bundle.Sha256, StringComparison.OrdinalIgnoreCase)
            || AppVersions.Compare(manifest.Version, installed.Version) > 0);

        var actions = new List<Node>();
        if (!isInstalled)
        {
            actions.Add(PrimaryButton("Install Experience", "download")
                .Small()
                .Key($"marketplace:install-exp:{manifest.ExperienceId}")
                .Sends(new MarketplaceOpenExperienceConsent(manifest.ExperienceId, bundle.Sha256))
                .ToButton());
        }
        else
        {
            if (hasUpdate)
            {
                actions.Add(PrimaryButton("Update Experience", "arrow-up-circle")
                    .Small()
                    .Key($"marketplace:update-exp:{manifest.ExperienceId}")
                    .Sends(new MarketplaceOpenExperienceConsent(manifest.ExperienceId, bundle.Sha256))
                    .ToButton());
            }

            actions.Add(DangerButton("Uninstall", "trash-2")
                .Small()
                .Key($"marketplace:uninstall-exp:{manifest.ExperienceId}")
                .Sends(new MarketplaceUninstallExperience(manifest.ExperienceId))
                .ToButton());
        }

        var nodes = new List<Node>
        {
            HeaderBar(manifest.Title, $"{manifest.ExperienceId} · v{manifest.Version} · {manifest.Category}", [.. actions]),
            Text(string.IsNullOrWhiteSpace(manifest.Summary) ? "No summary provided." : manifest.Summary),
            RecordCard(
                "Bundle Manifest",
                manifest.Title,
                [
                    new("Experience ID", manifest.ExperienceId),
                    new("Publisher", manifest.Publisher),
                    new("SHA-256", bundle.Sha256),
                    new("Status", hasUpdate ? "Update available" : isInstalled ? $"Installed (v{installed!.Version})" : "Not installed"),
                    new("Twin Contracts", bundle.RequiredContracts.Length == 0 ? "None" : string.Join(", ", bundle.RequiredContracts)),
                    new("Screens", bundle.ScreenAppKeys.Length == 0 ? "None" : string.Join(", ", bundle.ScreenAppKeys)),
                ]),
        };

        if (bundle.FeatureFiles.Length > 0)
        {
            nodes.Add(Divider("BDD Specifications (.feature)"));
            foreach (var feature in bundle.FeatureFiles)
            {
                nodes.Add(CodeBlock(feature.Path, feature.Content, language: "gherkin", maxHeight: 240));
            }
        }

        if (bundle.Scripts.Length > 0)
        {
            nodes.Add(Divider("C# Behavior Scripts"));
            foreach (var script in bundle.Scripts)
            {
                nodes.Add(CodeBlock(script.ScriptId, script.Source, language: "csharp", maxHeight: 280));
            }
        }

        if (bundle.OwnerRules.Length > 0)
        {
            nodes.Add(Divider($"Seed OwnerRules (scope: experience:{manifest.ExperienceId})"));
            nodes.Add(Table(
                "OwnerRules",
                ["Subject", "Rule", "Importance"],
                [.. bundle.OwnerRules.Select(static r => (IReadOnlyList<string>)[r.Subject, r.RuleText, $"{r.Importance}"])]));
        }

        return VStack(Space.Md, [.. nodes]);
    }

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
                .ToButton());
        }
        else
        {
            if (detail.Status == "update" && !string.IsNullOrWhiteSpace(detail.InstalledName))
            {
                actions.Add(PrimaryButton("Update App", "arrow-up-circle")
                    .Small()
                    .Key($"marketplace:update-app:{detail.InstalledName}")
                    .Sends(new MarketplaceUpdateApp(detail.InstalledName))
                    .ToButton());
            }

            if (!string.IsNullOrWhiteSpace(detail.InstalledName) && !ShippedApps.Roots.Contains(detail.InstalledName))
            {
                actions.Add(DangerButton("Uninstall", "trash-2")
                    .Small()
                    .Key($"marketplace:uninstall-app:{detail.InstalledName}")
                    .Sends(new MarketplaceUninstallApp(detail.InstalledName))
                    .ToButton());
            }
        }

        var reqRights = new List<string>();
        reqRights.AddRange(detail.Requires?.Capabilities ?? []);
        reqRights.AddRange(detail.Requires?.SemanticTypes ?? []);
        reqRights.AddRange(detail.Requires?.Connectors ?? []);
        reqRights.AddRange(detail.Requires?.Secrets ?? []);

        return VStack(Space.Md)[
            HeaderBar(detail.Title, $"{detail.Publisher}/{detail.App} · {detail.Status}", [.. actions]),
            Text(string.IsNullOrWhiteSpace(detail.Description) ? "No description provided." : detail.Description),
            RecordCard(
                "App Details",
                detail.Title,
                [
                    new("Publisher", detail.Publisher),
                    new("Latest Version", detail.LatestVersion ?? "—"),
                    new("Installed Version", detail.InstalledVersion ?? "Not installed"),
                    new("Required Rights", reqRights.Count == 0 ? "None" : string.Join(", ", reqRights)),
                    new("Slots", detail.Slots.Length == 0 ? "None" : string.Join(", ", detail.Slots.Select(static s => $"{s.Name} ({s.Binds})"))),
                ])
        ];
    }

    private static Node TabPill(string id, string label, string active)
        => (string.Equals(id, active, StringComparison.OrdinalIgnoreCase) ? PrimaryButton(label) : Button(label))
            .Small()
            .Key($"marketplace:tab:{id}")
            .Style(OsMixStyles.FilterPill(string.Equals(id, active, StringComparison.OrdinalIgnoreCase)))
            .Sends(new MarketplaceSetTab(id))
            .ToNode();

    private static Node CategoryPill(string id, string label, string active)
        => (string.Equals(id, active, StringComparison.OrdinalIgnoreCase) ? PrimaryButton(label) : GhostButton(label))
            .Small()
            .Key($"marketplace:cat:{id}")
            .Sends(new MarketplaceSetCategory(id))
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
