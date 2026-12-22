using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Social;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Creator;

internal static partial class CreatorExperienceShareDomain
{
    public static async Task<CreatorWorkspaceState> OpenShareExperienceSheetAsync(
        CreatorServices services, CreatorWorkspaceState state, CreatorOpenShareExperienceSheet request)
    {
        state = await CreatorSkillsDomain.EnsureBehaviorsLoadedAsync(services, state);
        var active = state.ActiveBehavior;
        var publisher = CreatorSkillsDomain.Blank(request.Publisher)
            ?? CreatorSkillsDomain.Blank(services.CallerAccount())
            ?? CreatorSkillsDomain.Blank(services.BrainIdValue())
            ?? "local";
        var expId = CreatorSkillsDomain.Blank(request.ExperienceId) ?? CreatorSkillsDomain.Blank(active?.ExperienceId) ?? "custom-experience";
        var included = state.Behaviors
            .Where(b => string.Equals(b.ExperienceId, expId, StringComparison.Ordinal) || string.Equals(b.ScriptId, active?.ScriptId, StringComparison.Ordinal))
            .Select(static b => b.ScriptId).Distinct(StringComparer.Ordinal).ToArray();
        if (included.Length == 0 && active is not null) { included = [active.ScriptId]; }

        var (rights, signals) = CreatorSkillExecutionDomain.AggregateRightsAndSignals(state, included);
        var sheet = new CreatorShareSheetState(
            IsOpen: true, Step: 1, PublisherHandle: publisher, ExperienceId: expId,
            Title: expId == "ino" ? "Ino Core Experience" : $"Experience · {expId}",
            Description: $"Packaged deterministic Brain behavior experience ({included.Length} script(s) & .feature specs).",
            Version: "1.0.0", IncludedScriptIds: included, RequiredRights: rights, SubscribedSignals: signals);
        return state with { ShareSheet = sheet, Status = $"ShareSheet · {sheet.FullHandle}" };
    }

    public static CreatorWorkspaceState ShareSheetStep(CreatorWorkspaceState state, CreatorShareSheetStep request)
    {
        var sheet = state.ShareSheet;
        var action = CreatorSkillsDomain.Blank(request.Action);
        if (string.Equals(action, "close", StringComparison.OrdinalIgnoreCase))
        {
            return state with { ShareSheet = sheet with { IsOpen = false, Error = null }, Status = "Closed ShareSheet" };
        }
        if (action is not null && action.StartsWith("toggle:", StringComparison.Ordinal))
        {
            return ToggleIncludedScript(state, sheet, action["toggle:".Length..].Trim());
        }
        var nextStep = action?.ToLowerInvariant() switch
        {
            "next" => Math.Clamp(sheet.Step + 1, 1, 3),
            "back" => Math.Clamp(sheet.Step - 1, 1, 3),
            _ when request.Step is >= 1 and <= 3 => request.Step,
            _ => sheet.Step,
        };
        var (rights, signals) = CreatorSkillExecutionDomain.AggregateRightsAndSignals(state, sheet.IncludedScriptIds);
        return state with
        {
            ShareSheet = sheet with { IsOpen = true, Step = nextStep, RequiredRights = rights, SubscribedSignals = signals, Error = null },
            Status = $"ShareSheet · Step {nextStep} / 3",
        };
    }

    public static CreatorWorkspaceState? EditShareField(CreatorWorkspaceState state, CreatorEditShareField request)
    {
        if (CreatorSkillsDomain.Blank(request.Field) is not { } field) { return null; }
        var value = request.Value ?? string.Empty;
        var sheet = state.ShareSheet;
        var next = field.ToLowerInvariant() switch
        {
            "publisher" => sheet with { PublisherHandle = value.Trim() },
            "experience-id" or "experience" => sheet with { ExperienceId = value.Trim() },
            "title" => sheet with { Title = value },
            "description" => sheet with { Description = value },
            "version" => sheet with { Version = value.Trim() },
            _ => sheet,
        };
        return state with { ShareSheet = next with { Error = null } };
    }

    public static async Task<CreatorWorkspaceState> PublishExperienceBundleAsync(
        CreatorServices services, CreatorWorkspaceState state, CreatorPublishExperienceBundle request)
    {
        state = await CreatorSkillsDomain.EnsureBehaviorsLoadedAsync(services, state);
        var sheet = state.ShareSheet;
        var handle = CreatorSkillsDomain.Blank(request.Handle) ?? sheet.FullHandle;
        var slash = handle.IndexOf('/', StringComparison.Ordinal);
        var publisher = slash > 0 ? handle[..slash] : sheet.PublisherHandle;
        var experienceId = slash > 0 && slash + 1 < handle.Length ? handle[(slash + 1)..] : handle;
        var title = CreatorSkillsDomain.Blank(request.Title) ?? CreatorSkillsDomain.Blank(sheet.Title) ?? experienceId;
        var description = CreatorSkillsDomain.Blank(request.Description) ?? sheet.Description;
        var version = CreatorSkillsDomain.Blank(request.Version) ?? (string.IsNullOrWhiteSpace(sheet.Version) ? "1.0.0" : sheet.Version);
        var scriptIds = ResolveIncludedScriptIds(request, sheet, state);
        var selected = scriptIds.Select(id => CreatorSkillsDomain.FindBehavior(state, id)).OfType<CreatorBehaviorEntry>().ToArray();
        if (selected.Length == 0)
        {
            return state with
            {
                ShareSheet = sheet with { IsOpen = true, Error = "Select at least one behavior script before publishing." },
                Status = "Experience packaging failed: no scripts selected.",
            };
        }

        var (rights, signals) = CreatorSkillExecutionDomain.AggregateRightsAndSignals(state, [.. selected.Select(static e => e.ScriptId)]);
        var bundle = CreatorBehaviorCatalog.BuildSkillBundle(publisher, experienceId, version, title, description, selected, rights, services.NowUtc());
        return await FinalizePublishAsync(services, state, sheet, handle, publisher, experienceId, title, description, version, selected, rights, signals, bundle);
    }

    private static string[] ResolveIncludedScriptIds(
        CreatorPublishExperienceBundle request, CreatorShareSheetState sheet, CreatorWorkspaceState state)
    {
        if (request.ScriptIds is { Length: > 0 } explicitIds) { return explicitIds; }
        if (sheet.IncludedScriptIds.Length > 0) { return sheet.IncludedScriptIds; }
        return state.ActiveBehavior is { } ab ? [ab.ScriptId] : [];
    }

    private static async Task<CreatorWorkspaceState> FinalizePublishAsync(
        CreatorServices services, CreatorWorkspaceState state, CreatorShareSheetState sheet,
        string handle, string publisher, string experienceId, string title, string description, string version,
        CreatorBehaviorEntry[] selected, string[] rights, string[] signals, SkillBundle bundle)
    {
        var manifestSummary = BuildManifestSummary(handle, version, bundle.Sha256, selected, rights, signals);
        var files = BuildSharedFiles(selected, manifestSummary);
        if (await TryUpsertMarketplaceAsync(services, state, sheet, handle, bundle) is { } mktError) { return mktError; }
        var (postId, postError) = await TryPublishPostAsync(services, state, sheet, handle, experienceId, title, description, manifestSummary, files);
        if (postError is not null) { return postError; }
        return state with
        {
            ShareSheet = sheet with
            {
                IsOpen = true,
                Step = 3,
                PublisherHandle = publisher,
                ExperienceId = experienceId,
                Title = title,
                Description = description,
                Version = version,
                IncludedScriptIds = [.. selected.Select(static e => e.ScriptId)],
                RequiredRights = rights,
                SubscribedSignals = signals,
                PublishedDigest = bundle.Sha256,
                PublishedPostId = postId,
                Error = null,
            },
            Status = $"Published Experience {handle} ({CreatorSkillsDomain.ShortSha(bundle.Sha256)})",
        };
    }

    private static CreatorWorkspaceState ToggleIncludedScript(CreatorWorkspaceState state, CreatorShareSheetState sheet, string toggleId)
    {
        var set = new HashSet<string>(sheet.IncludedScriptIds, StringComparer.Ordinal);
        if (!set.Remove(toggleId) && toggleId.Length > 0) { set.Add(toggleId); }
        var nextIncluded = set.Order(StringComparer.Ordinal).ToArray();
        var (rights, signals) = CreatorSkillExecutionDomain.AggregateRightsAndSignals(state, nextIncluded);
        return state with
        {
            ShareSheet = sheet with { IsOpen = true, IncludedScriptIds = nextIncluded, RequiredRights = rights, SubscribedSignals = signals, Error = null },
        };
    }

    private static List<SharedSourceFile> BuildSharedFiles(CreatorBehaviorEntry[] selected, string manifestSummary)
    {
        var files = new List<SharedSourceFile>((selected.Length * 2) + 1);
        foreach (var entry in selected.OrderBy(static e => e.ScriptId, StringComparer.Ordinal))
        {
            files.Add(new SharedSourceFile(entry.FeatureFileName, entry.FeatureText));
            files.Add(new SharedSourceFile(entry.FileName, entry.CSharpSource));
        }
        files.Add(new SharedSourceFile("EXPERIENCE.txt", manifestSummary));
        return files;
    }

    private static string BuildManifestSummary(
        string handle, string version, string digest, CreatorBehaviorEntry[] selected, string[] rights, string[] signals)
        => string.Join('\n',
            $"Skill: {handle} v{version}",
            $"Digest: {digest}",
            $"Scripts: {string.Join(", ", selected.Select(static e => e.ScriptId))}",
            $"Twin Rights: {(rights.Length > 0 ? string.Join(", ", rights) : "None")}",
            $"Signals: {(signals.Length > 0 ? string.Join(", ", signals) : "None")}");

    private static async Task<CreatorWorkspaceState?> TryUpsertMarketplaceAsync(
        CreatorServices services, CreatorWorkspaceState state, CreatorShareSheetState sheet, string handle, SkillBundle bundle)
    {
        if (services.Marketplace is not { } marketplace) { return null; }
        try { await marketplace.UpsertSkill(bundle); return null; }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Marketplace_experience_upsert_failed(services.Log, error, handle);
            return state with { ShareSheet = sheet with { IsOpen = true, Step = 3, Error = error.Message }, Status = $"Could not publish {handle}: {error.Message}" };
        }
    }

    private static async Task<(string PostId, CreatorWorkspaceState? Error)> TryPublishPostAsync(
        CreatorServices services, CreatorWorkspaceState state, CreatorShareSheetState sheet, string handle,
        string experienceId, string title, string description, string manifestSummary, List<SharedSourceFile> files)
    {
        var postId = $"exp-{experienceId}";
        if (services.Posts is not { } posts) { return (postId, null); }
        try
        {
            var publishedId = await posts.Publish(new PostDraft(
                $"{description}\n\n{manifestSummary}", [], new AppDefinitionShare(handle, title, [.. files]),
                Id: postId, Title: title, Audience: new Audience.Only([]), CreatedAt: services.NowUtc()));
            return (publishedId, null);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Post_publish_failed_while_packaging_(services.Log, error, handle);
            return (postId, state with { ShareSheet = sheet with { IsOpen = true, Step = 3, Error = error.Message }, Status = $"Could not publish {handle}: {error.Message}" });
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Marketplace experience upsert failed for {handle}.")]
    private static partial void Warn_Marketplace_experience_upsert_failed(ILogger logger, Exception exception, string handle);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Post publish failed while packaging experience {handle}.")]
    private static partial void Warn_Post_publish_failed_while_packaging_(ILogger logger, Exception exception, string handle);
}
