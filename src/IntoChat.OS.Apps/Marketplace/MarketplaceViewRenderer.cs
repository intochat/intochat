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
            HeaderBar("Marketplace", "Browse and install skills and apps for your workspace.", [.. headerActions]),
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
            SearchField("Search skills and apps…")
                .Key("marketplace:search")
                .NoLabel()
                .Value(state.SearchQuery)
                .SendsOnChange(Sends(new MarketplaceSearch())),
            HStack(Space.Xs)[
                TabPill("all", "All", state.Tab),
                TabPill("experiences", $"Skills ({experiences.Length})", state.Tab),
                TabPill("apps", $"Apps ({apps.Length})", state.Tab)
            ]
        ];

        var listItems = new List<Node>();
        if (state.Tab is "all" or "experiences")
        {
            var expRows = new List<Node>();
            if (filteredExperiences.Length == 0)
            {
                expRows.Add(MutedText("No matching skills found.").ToNode());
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
                        $"{exp.ExperienceId} · {exp.ScriptCount} skill(s) · {exp.FeatureCount} test(s)",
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

            listItems.Add(SettingsSection("experiences", "Skills", expRows,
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
            "experience" => PrimaryButton(sheet.IsUpdate ? "Approve & Update Skill" : "Approve & Install Skill", "shield-check")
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
            return RenderExperienceDetail(bundle, state.SelectedFile, installedMap);
        }

        if (string.Equals(state.SelectedKind, "app", StringComparison.Ordinal) && state.SelectedApp is { } appDetail)
        {
            return RenderAppDetail(appDetail);
        }

        return Empty(
            "Select a Skill or App",
            "Inspect C# skill code, .feature BDD tests, and required Twin contracts before installing.");
    }

    private static Node RenderExperienceDetail(
        ExperienceBundle bundle,
        string? selectedFile,
        IReadOnlyDictionary<string, InstalledExperienceRecord> installedMap)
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
                .ToButton());
        }
        else
        {
            if (hasUpdate)
            {
                actions.Add(PrimaryButton("Update Skill", "arrow-up-circle")
                    .Small()
                    .Key($"marketplace:update-exp:{manifest.ExperienceId}")
                    .Sends(new MarketplaceOpenExperienceConsent(manifest.ExperienceId, bundle.Sha256))
                    .ToButton());
            }

            var firstScriptId = installed!.MountedScripts.FirstOrDefault() ?? bundle.Scripts.FirstOrDefault()?.ScriptId;
            if (!string.IsNullOrWhiteSpace(firstScriptId))
            {
                actions.Add(new Button("marketplace:open-in-creator", "Edit in Creator ↗", Intent: AppSignals.OpenApp("creator", firstScriptId))
                {
                    Small = true,
                    Icon = "code",
                    Style = OsMixStyles.LinkAction(),
                });
            }

            actions.Add(DangerButton("Uninstall", "trash-2")
                .Small()
                .Key($"marketplace:uninstall-exp:{manifest.ExperienceId}")
                .Sends(new MarketplaceUninstallExperience(manifest.ExperienceId))
                .ToButton());
        }

        var statusKind = hasUpdate ? StatusKind.NeedsYou : isInstalled ? StatusKind.Done : StatusKind.Idle;
        var statusLabel = hasUpdate ? "Update available" : isInstalled ? $"Installed · v{installed!.Version}" : $"v{manifest.Version} · By @{manifest.Publisher}";
        var contractsSummary = bundle.RequiredContracts.Length == 0
            ? "Local workspace only"
            : string.Join(", ", bundle.RequiredContracts);

        var nodes = new List<Node>
        {
            HeaderBar(manifest.Title, $"{manifest.ExperienceId} · SHA {ShortSha(bundle.Sha256)}", [.. actions]),
            HStack(Space.Sm)[
                StatusWord(statusKind, statusLabel),
                MutedText($"Twin Rights: {contractsSummary}")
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
                nodes.Add(HStack(Space.Xs, [
                    .. files.Select(f =>
                    {
                        var isCurrent = string.Equals(f.Key, active.Key, StringComparison.Ordinal);
                        return (Node)GhostButton(f.Label, f.Language == "csharp" ? "code" : Icons.FileText)
                            .Small()
                            .Key($"marketplace:file:{f.Key}")
                            .Style(OsMixStyles.FilterPill(isCurrent))
                            .Sends(new MarketplaceSelectFile(f.Key));
                    })
                ]));
            }

            nodes.Add(CodeBlock(active.Label, active.Content, language: active.Language, maxHeight: 460));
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
