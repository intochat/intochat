using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Marketplace;

internal static class MarketplaceConsentRenderer
{
    internal static Node RenderConsentSheet(MarketplaceConsentSheet sheet)
    {
        var shortSha = sheet.ApprovedToken.Length > 12 ? sheet.ApprovedToken[..12] + "…" : sheet.ApprovedToken;
        var fields = new List<RecordFieldNode>
        {
            new("Publisher", sheet.Publisher),
            new("Version", $"{sheet.Version} ({shortSha})"),
            new("Capabilities", sheet.RequiredRights.Length == 0 ? "Local workspace only (no external connectors)" : string.Join(", ", sheet.RequiredRights)),
        };

        var additions = BuildAdditionsSummary(sheet);
        if (additions.Length > 0)
        {
            fields.Add(new("Workspace Additions", additions));
        }

        var confirmButton = sheet.Kind switch
        {
            "experience" => PrimaryButton(sheet.IsUpdate ? "Approve & Update Skill" : "Approve & Install Skill", "shield-check")
                .Small().Key("marketplace:consent-confirm-exp").Sends(new MarketplaceConfirmInstallExperience(sheet.TargetId, sheet.ApprovedToken)).ToNode(),
            "app-update" => PrimaryButton("Approve & Update App", "shield-check")
                .Small().Key("marketplace:consent-confirm-app-update").Sends(new MarketplaceUpdateApp(sheet.TargetId, sheet.ApprovedToken)).ToNode(),
            _ => PrimaryButton("Approve & Install App", "shield-check")
                .Small().Key("marketplace:consent-confirm-app").Sends(new MarketplaceInstallApp(sheet.Publisher, sheet.TargetId, sheet.ApprovedToken)).ToNode(),
        };

        return Card(
            sheet.IsUpdate ? $"Review & Update · {sheet.Title}" : $"Review & Install · {sheet.Title}",
            "Verify requested workspace capabilities before installing.")[
            RecordCard("Capability Consent", sheet.Title, fields),
            HStack(Space.Sm)[
                confirmButton,
                GhostButton("Cancel").Small().Key("marketplace:consent-cancel").Sends(new MarketplaceCloseConsent()).ToNode()
            ]
        ];
    }

    private static string BuildAdditionsSummary(MarketplaceConsentSheet sheet)
    {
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

        return string.Join(" · ", additions);
    }

    internal static Node RenderInspector(
        MarketplaceAppState state,
        IReadOnlyDictionary<string, InstalledExperienceRecord> installedMap,
        HashSet<string> installedSkillSet,
        HashSet<string> inhibitedSkillSet,
        ScreenControlKit? controls)
    {
        if (string.Equals(state.SelectedKind, "skill", StringComparison.Ordinal) && state.SelectedSkill is { } skillBundle)
        {
            return BundleDetailRenderer.RenderSkillDetail(skillBundle, state, installedSkillSet, inhibitedSkillSet, controls);
        }

        if (string.Equals(state.SelectedKind, "experience", StringComparison.Ordinal) && state.SelectedExperience is { } expBundle)
        {
            return BundleDetailRenderer.RenderExperienceDetail(expBundle, state, installedMap, controls);
        }

        if (string.Equals(state.SelectedKind, "app", StringComparison.Ordinal) && state.SelectedApp is { } appDetail)
        {
            return BundleDetailRenderer.RenderAppDetail(appDetail);
        }

        return VStack(Space.Md)[
            Lottie(MotionAssets.EmptyBrain, width: 56, height: 56, fallbackIcon: "sparkles", automationName: "Select an item"),
            Empty("Select an item", "Choose a skill or app on the left to review its permissions, quality checks, and sharing options.")
        ];
    }
}
