using static IntoChat.UI.Kit;

namespace IntoChat.Apps.Marketplace;

internal static class MarketplaceConsentRenderer
{
    internal static Node RenderConsentSheet(MarketplaceConsentSheet sheet)
    {
        var shortSha = sheet.ApprovedToken.Length > 12 ? sheet.ApprovedToken[..12] + "…" : sheet.ApprovedToken;
        var rows = new List<IReadOnlyList<string>>
        {
            new[] { "Publisher", sheet.Publisher },
            new[] { "Version", $"{sheet.Version} ({shortSha})" },
            new[] { "Capabilities", sheet.RequiredRights.Length == 0 ? "Local workspace only (no external connectors)" : string.Join(", ", sheet.RequiredRights) },
        };

        var additions = BuildAdditionsSummary(sheet);
        if (additions.Length > 0)
        {
            rows.Add(["Workspace Additions", additions]);
        }

        var confirmButton = sheet.Kind switch
        {
            "experience" => Kit.Button(sheet.IsUpdate ? "Approve & Update Skill" : "Approve & Install Skill", new MarketplaceConfirmInstallExperience(sheet.TargetId, sheet.ApprovedToken), ButtonVariant.Primary, "shield-check", "marketplace:consent-confirm-exp", small: true),
            "app-update" => Kit.Button("Approve & Update App", new MarketplaceUpdateApp(sheet.TargetId, sheet.ApprovedToken), ButtonVariant.Primary, "shield-check", "marketplace:consent-confirm-app-update", small: true),
            _ => Kit.Button("Approve & Install App", new MarketplaceInstallApp(sheet.Publisher, sheet.TargetId, sheet.ApprovedToken), ButtonVariant.Primary, "shield-check", "marketplace:consent-confirm-app", small: true),
        };

        return new Card(
            sheet.IsUpdate ? $"Review & Update · {sheet.Title}" : $"Review & Install · {sheet.Title}",
            "Verify requested workspace capabilities before installing.",
            [
                new DataTable($"Capability Consent · {sheet.Title}", ["Field", "Value"], rows),
                HStack(
                    Space.Sm,
                    confirmButton,
                    Kit.Button("Cancel", new MarketplaceCloseConsent(), ButtonVariant.Ghost, key: "marketplace:consent-cancel", small: true))
            ]);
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
        HashSet<string> inhibitedSkillSet)
    {
        if (string.Equals(state.SelectedKind, "skill", StringComparison.Ordinal) && state.SelectedSkill is { } skillBundle)
        {
            return BundleDetailRenderer.RenderSkillDetail(skillBundle, state, installedSkillSet, inhibitedSkillSet);
        }

        if (string.Equals(state.SelectedKind, "experience", StringComparison.Ordinal) && state.SelectedExperience is { } expBundle)
        {
            return BundleDetailRenderer.RenderExperienceDetail(expBundle, state, installedMap);
        }

        if (string.Equals(state.SelectedKind, "app", StringComparison.Ordinal) && state.SelectedApp is { } appDetail)
        {
            return BundleDetailRenderer.RenderAppDetail(appDetail);
        }

        return VStack(
            Space.Md,
            new LottieNode(MotionAssets.EmptyBrain, Width: 56, Height: 56, FallbackIcon: "sparkles", AutomationName: "Select an item"),
            new EmptyStateNode("Select an item", "Choose a skill or app on the left to review its permissions, quality checks, and sharing options."));
    }
}
