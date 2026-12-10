using System.Globalization;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Social;
using IntoChat.OS.Modules.Behaviors;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Creator;

/// <summary>
/// Stateless domain collaborator coordinating <see cref="ISkill"/>, <see cref="IBehaviorHost"/>,
/// <see cref="CreatorBehaviorVerifier"/>, and <see cref="IMarketplace"/> packaging for <see cref="CreatorApp"/>.
/// </summary>
internal static class CreatorSkillsDomain
{
    public const string MountConsentKind = "behavior.hot-mount";

    internal sealed record Context(
        IBehaviorHost? BehaviorHost,
        Func<string, ISkill?> Skill,
        IConfirmationRequests? ConfirmationRequests,
        IMarketplace? Marketplace,
        IExperienceStore? ExperienceStore,
        IPosts? Posts,
        Func<bool> IsNonPersonCaller,
        Func<string?> CallerAccount,
        Func<string> BrainIdValue,
        Func<DateTimeOffset> NowUtc,
        ILogger Log);

    public static async Task<CreatorWorkspaceState> SelectBehaviorAsync(
        Context ctx,
        CreatorWorkspaceState state,
        CreatorSelectBehavior request)
    {
        state = await EnsureBehaviorsLoadedAsync(ctx, state);

        var scriptId = Blank(request.ScriptId)
            ?? state.ActiveBehavior?.ScriptId
            ?? CreatorBehaviorCatalog.DefaultRouterId;
        var entry = FindBehavior(state, scriptId);
        if (entry is null)
        {
            return state with { Status = $"Behavior '{scriptId}' was not found." };
        }

        var hydrated = await HydrateFromSkillNeuronAsync(ctx, entry);
        var inspected = await RefreshEntryCapabilitiesAsync(ctx, hydrated);
        return state.UpsertBehavior(inspected).SelectBehavior(inspected.ScriptId);
    }

    public static async Task<CreatorWorkspaceState> NewBehaviorAsync(
        Context ctx,
        CreatorWorkspaceState state,
        CreatorNewBehavior request)
    {
        state = await EnsureBehaviorsLoadedAsync(ctx, state);

        var draft = CreatorBehaviorCatalog.CreateDraft(
            Blank(request.ScriptId),
            Blank(request.ExperienceId),
            state.Behaviors.Length);
        var inspected = await RefreshEntryCapabilitiesAsync(ctx, draft);

        return state.UpsertBehavior(inspected).SelectBehavior(inspected.ScriptId) with
        {
            Status = $"Created draft skill {inspected.ScriptId}",
        };
    }

    public static async Task<CreatorWorkspaceState?> EditBehaviorFeatureAsync(
        Context ctx,
        CreatorWorkspaceState state,
        CreatorEditBehaviorFeature request)
    {
        state = await EnsureBehaviorsLoadedAsync(ctx, state);

        var scriptId = Blank(request.ScriptId) ?? state.ActiveBehavior?.ScriptId;
        if (scriptId is null || FindBehavior(state, scriptId) is not { } entry)
        {
            return null;
        }

        var updated = entry with
        {
            FeatureText = request.Value ?? string.Empty,
            HasUnsavedEdits = true,
        };
        return state.UpsertBehavior(updated) with { Status = $"Edited {updated.FeatureFileName}" };
    }

    public static async Task<CreatorWorkspaceState?> EditBehaviorScriptAsync(
        Context ctx,
        CreatorWorkspaceState state,
        CreatorEditBehaviorScript request)
    {
        state = await EnsureBehaviorsLoadedAsync(ctx, state);

        var scriptId = Blank(request.ScriptId) ?? state.ActiveBehavior?.ScriptId;
        if (scriptId is null || FindBehavior(state, scriptId) is not { } entry)
        {
            return null;
        }

        var nextSource = request.Value ?? string.Empty;
        var caps = await InspectCapabilitiesSafeAsync(ctx, scriptId, nextSource);
        var updated = CreatorBehaviorCatalog.BuildEntry(
            entry.ScriptId,
            entry.DisplayName,
            entry.ExperienceId,
            entry.Origin,
            entry.FeatureText,
            nextSource,
            caps,
            hasUnsavedEdits: true) with
        {
            IsMounted = entry.IsMounted,
            MountStatus = entry.MountStatus,
            MountedSha256 = entry.MountedSha256,
            LastError = entry.LastError,
            ProcessedCount = entry.ProcessedCount,
            Version = entry.Version,
            ConsentedContracts = entry.ConsentedContracts,
            PendingRevision = entry.PendingRevision,
        };

        return state.UpsertBehavior(updated) with
        {
            Status = updated.IsValid
                ? $"AST valid · {updated.ScriptId} ({ShortSha(updated.Sha256)})"
                : $"AST errors in {updated.ScriptId}",
        };
    }

    public static async Task<CreatorWorkspaceState> ExecuteBehaviorScenariosAsync(
        Context ctx,
        CreatorWorkspaceState state,
        CreatorRunScenarios request)
    {
        state = await EnsureBehaviorsLoadedAsync(ctx, state);

        var target = Blank(request.ScriptId) is { } explicitId
            ? FindBehavior(state, explicitId)
            : state.ActiveBehavior;
        var scriptId = Blank(request.ScriptId)
            ?? target?.ScriptId
            ?? CreatorBehaviorCatalog.DefaultRouterId;
        var featureText = request.FeatureText ?? target?.FeatureText ?? string.Empty;
        var csharpSource = request.CSharpSource ?? target?.CSharpSource ?? string.Empty;

        var capabilities = await InspectCapabilitiesSafeAsync(ctx, scriptId, csharpSource);
        var report = await CreatorBehaviorVerifier.RunAsync(scriptId, featureText, csharpSource, capabilities);

        var nextState = state;
        if (target is not null)
        {
            var refreshedEntry = CreatorBehaviorCatalog.BuildEntry(
                target.ScriptId,
                target.DisplayName,
                target.ExperienceId,
                target.Origin,
                featureText,
                csharpSource,
                capabilities,
                target.HasUnsavedEdits) with
            {
                IsMounted = target.IsMounted,
                MountStatus = target.MountStatus,
                MountedSha256 = target.MountedSha256,
                LastError = target.LastError,
                ProcessedCount = target.ProcessedCount,
                Version = target.Version,
                ConsentedContracts = target.ConsentedContracts,
                PendingRevision = target.PendingRevision,
            };
            nextState = nextState.UpsertBehavior(refreshedEntry);
        }

        var passRate = report.TotalCount > 0 ? (double)report.PassedCount / report.TotalCount : 0.0;
        var status = string.Create(
            CultureInfo.InvariantCulture,
            $"{report.PassedCount}/{report.TotalCount} scenarios passed in {report.ElapsedMs:0.0}ms");

        return nextState with
        {
            LastScenarioRun = report,
            Transcript = report.Summary,
            Inspection = nextState.Inspection with { ScenarioPassRate = passRate },
            Status = status,
        };
    }

    public static async Task<CreatorWorkspaceState> ApproveSkillAsync(
        Context ctx,
        CreatorWorkspaceState state,
        CreatorApproveSkill request)
    {
        state = await EnsureBehaviorsLoadedAsync(ctx, state);

        var scriptId = Blank(request.ScriptId) ?? state.ActiveBehavior?.ScriptId;
        if (scriptId is null)
        {
            return state with { Status = "Select a skill to approve." };
        }

        if (ctx.Skill(scriptId) is { } skill)
        {
            try
            {
                var outcome = await skill.ApprovePending();
                var refreshed = await RefreshBehaviorsAsync(ctx, state);
                return refreshed with
                {
                    PendingMountConsentPlanId = null,
                    PendingMountConsentScriptId = null,
                    Status = outcome.Mounted
                        ? $"Approved & mounted {scriptId} v{outcome.Version} ({ShortSha(outcome.Sha256)})"
                        : (outcome.Diagnostics.Length > 0 ? string.Join("; ", outcome.Diagnostics) : $"Could not approve {scriptId}."),
                };
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                ctx.Log.LogWarning(error, "ISkill.ApprovePending failed for {ScriptId}; falling back to HotMountBehavior.", scriptId);
            }
        }

        return await HotMountBehaviorAsync(ctx, state, new CreatorHotMountBehavior(scriptId));
    }

    public static async Task<CreatorWorkspaceState> HotMountBehaviorAsync(
        Context ctx,
        CreatorWorkspaceState state,
        CreatorHotMountBehavior request)
    {
        state = await EnsureBehaviorsLoadedAsync(ctx, state);

        var scriptId = Blank(request.ScriptId) ?? state.ActiveBehavior?.ScriptId;
        if (scriptId is null || FindBehavior(state, scriptId) is not { } entry)
        {
            return state with { Status = "Select a behavior script to hot-mount." };
        }

        var experienceId = Blank(request.ExperienceId) ?? entry.ExperienceId;
        var capabilities = await InspectCapabilitiesSafeAsync(ctx, entry.ScriptId, entry.CSharpSource);
        var inspectedEntry = CreatorBehaviorCatalog.BuildEntry(
            entry.ScriptId,
            entry.DisplayName,
            experienceId,
            entry.Origin,
            entry.FeatureText,
            entry.CSharpSource,
            capabilities,
            entry.HasUnsavedEdits) with
        {
            IsMounted = entry.IsMounted,
            MountStatus = entry.MountStatus,
            MountedSha256 = entry.MountedSha256,
            LastError = entry.LastError,
            ProcessedCount = entry.ProcessedCount,
            Version = entry.Version,
            ConsentedContracts = entry.ConsentedContracts,
            PendingRevision = entry.PendingRevision,
        };

        if (!capabilities.IsValid)
        {
            var errorSummary = capabilities.ValidationErrors.Length > 0
                ? capabilities.ValidationErrors[0]
                : "Compilation or AST check failed.";
            return state.UpsertBehavior(inspectedEntry) with
            {
                Status = $"Cannot mount {entry.ScriptId}: {errorSummary}",
            };
        }

        if (ctx.IsNonPersonCaller())
        {
            var planId = $"hot-mount:{entry.ScriptId}:{ShortSha(capabilities.Sha256)}";
            var rightsSummary = capabilities.ScopedContracts.Length > 0
                ? string.Join(", ", capabilities.ScopedContracts)
                : "(no scoped contracts)";
            var signalsSummary = capabilities.SubscribedSignals.Length > 0
                ? string.Join(", ", capabilities.SubscribedSignals)
                : "(no signal subscriptions)";

            if (ctx.ConfirmationRequests is { } requests)
            {
                try
                {
                    var plan = new ConfirmationPlan(
                        Id: planId,
                        Action: ConfirmationAction.Other,
                        Destructive: false,
                        Title: $"Hot-Mount behavior '{entry.ScriptId}'?",
                        Body: $"SHA-256: {capabilities.Sha256}\nContracts: {rightsSummary}\nSignals: {signalsSummary}",
                        ApproveLabel: "Hot-Mount",
                        DenyLabel: "Cancel",
                        TargetLabel: entry.ScriptId)
                    {
                        RequiresPerson = true,
                        Kind = MountConsentKind,
                        Subject = entry.ScriptId,
                    };
                    _ = await requests.Request(plan);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    ctx.Log.LogWarning(error, "Optional confirmation request skipped for {ScriptId}.", entry.ScriptId);
                }
            }

            return state.UpsertBehavior(inspectedEntry) with
            {
                PendingMountConsentPlanId = planId,
                PendingMountConsentScriptId = entry.ScriptId,
                Status = $"Owner consent required to hot-mount {entry.ScriptId} ({ShortSha(capabilities.Sha256)}).",
            };
        }

        if (ctx.BehaviorHost is not { } host)
        {
            return state.UpsertBehavior(inspectedEntry) with
            {
                Status = $"Behavior host unavailable in this brain for {entry.ScriptId}.",
            };
        }

        try
        {
            int nextVersion = entry.Version;
            if (ctx.Skill(entry.ScriptId) is { } skill)
            {
                try
                {
                    var outcome = await skill.Evolve(new SkillEvolutionRequest(
                        CSharpSource: entry.CSharpSource,
                        FeatureText: null,
                        Title: entry.DisplayName,
                        AutoMountWhenVerified: true));
                    if (outcome.Mounted)
                    {
                        nextVersion = Math.Max(1, outcome.Version);
                    }
                }
                catch (Exception skillError) when (skillError is not OperationCanceledException)
                {
                    ctx.Log.LogWarning(skillError, "Optional ISkill.Evolve sync skipped during HotMountBehavior for {ScriptId}.", entry.ScriptId);
                }
            }

            var mountResult = await host.Mount(entry.ScriptId, entry.CSharpSource, capabilities.Sha256, experienceId);
            if (!mountResult.Succeeded || mountResult.Manifest is null)
            {
                var err = mountResult.Errors.Length > 0 ? string.Join("; ", mountResult.Errors) : "Mount failed.";
                return state.UpsertBehavior(inspectedEntry with { LastError = err }) with
                {
                    Status = $"Hot-mount failed for {entry.ScriptId}: {err}",
                };
            }

            var manifest = mountResult.Manifest;
            var mountedEntry = inspectedEntry with
            {
                IsMounted = true,
                MountStatus = manifest.Status,
                MountedSha256 = manifest.Sha256,
                LastError = manifest.LastError,
                ProcessedCount = manifest.ProcessedCount,
                HasUnsavedEdits = false,
                Version = nextVersion,
                PendingRevision = null,
            };

            return state.UpsertBehavior(mountedEntry) with
            {
                PendingMountConsentPlanId = null,
                PendingMountConsentScriptId = null,
                Status = $"Mounted {manifest.ScriptId} ({ShortSha(manifest.Sha256)})",
            };
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ctx.Log.LogDebug(error, "Hot-mount failed for {ScriptId}.", entry.ScriptId);
            return state.UpsertBehavior(inspectedEntry with { LastError = error.Message }) with
            {
                Status = $"Hot-mount failed for {entry.ScriptId}: {error.Message}",
            };
        }
    }

    public static async Task<CreatorWorkspaceState?> UnmountBehaviorAsync(
        Context ctx,
        CreatorWorkspaceState state,
        CreatorUnmountBehavior request)
    {
        state = await EnsureBehaviorsLoadedAsync(ctx, state);

        var scriptId = Blank(request.ScriptId) ?? state.ActiveBehavior?.ScriptId;
        if (scriptId is null)
        {
            return null;
        }

        if (ctx.BehaviorHost is not { } host)
        {
            return state with { Status = $"Behavior host unavailable to unmount {scriptId}." };
        }

        try
        {
            var removed = await host.Unmount(scriptId);
            if (FindBehavior(state, scriptId) is { } entry)
            {
                return state.UpsertBehavior(entry with
                {
                    IsMounted = false,
                    MountStatus = null,
                    MountedSha256 = null,
                    LastError = null,
                }) with
                {
                    Status = removed ? $"Unmounted {scriptId}" : $"{scriptId} was not mounted.",
                };
            }

            return state with { Status = removed ? $"Unmounted {scriptId}" : $"{scriptId} was not mounted." };
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            DigitalBrain.Log.Swallow.LogSwallowed(global::Microsoft.Extensions.Logging.Abstractions.NullLogger<CreatorApp>.Instance, error, "unmounting behavior script");
            return state with { Status = $"Could not unmount {scriptId}: {error.Message}" };
        }
    }

    public static async Task<CreatorWorkspaceState> OpenShareExperienceSheetAsync(
        Context ctx,
        CreatorWorkspaceState state,
        CreatorOpenShareExperienceSheet request)
    {
        state = await EnsureBehaviorsLoadedAsync(ctx, state);

        var active = state.ActiveBehavior;
        var publisher = Blank(request.Publisher)
            ?? Blank(ctx.CallerAccount())
            ?? Blank(ctx.BrainIdValue())
            ?? "local";
        var expId = Blank(request.ExperienceId)
            ?? Blank(active?.ExperienceId)
            ?? "custom-experience";

        var included = state.Behaviors
            .Where(b => string.Equals(b.ExperienceId, expId, StringComparison.Ordinal)
                || string.Equals(b.ScriptId, active?.ScriptId, StringComparison.Ordinal))
            .Select(static b => b.ScriptId)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (included.Length == 0 && active is not null)
        {
            included = [active.ScriptId];
        }

        var (rights, signals) = AggregateRightsAndSignals(state, included);
        var title = expId == "ino" ? "Ino Core Experience" : $"Experience · {expId}";

        var sheet = new CreatorShareSheetState(
            IsOpen: true,
            Step: 1,
            PublisherHandle: publisher,
            ExperienceId: expId,
            Title: title,
            Description: $"Packaged deterministic Brain behavior experience ({included.Length} script(s) & .feature specs).",
            Version: "1.0.0",
            IncludedScriptIds: included,
            RequiredRights: rights,
            SubscribedSignals: signals);

        return state with
        {
            ShareSheet = sheet,
            Status = $"ShareSheet · {sheet.FullHandle}",
        };
    }

    public static CreatorWorkspaceState ShareSheetStep(CreatorWorkspaceState state, CreatorShareSheetStep request)
    {
        var sheet = state.ShareSheet;
        var action = Blank(request.Action);

        if (string.Equals(action, "close", StringComparison.OrdinalIgnoreCase))
        {
            return state with { ShareSheet = sheet with { IsOpen = false, Error = null }, Status = "Closed ShareSheet" };
        }

        if (action is not null && action.StartsWith("toggle:", StringComparison.Ordinal))
        {
            var toggleId = action["toggle:".Length..].Trim();
            var list = new HashSet<string>(sheet.IncludedScriptIds, StringComparer.Ordinal);
            if (!list.Remove(toggleId) && toggleId.Length > 0)
            {
                list.Add(toggleId);
            }
            var nextIncluded = list.Order(StringComparer.Ordinal).ToArray();
            var (rights, signals) = AggregateRightsAndSignals(state, nextIncluded);
            return state with
            {
                ShareSheet = sheet with
                {
                    IsOpen = true,
                    IncludedScriptIds = nextIncluded,
                    RequiredRights = rights,
                    SubscribedSignals = signals,
                    Error = null,
                },
            };
        }

        var nextStep = action?.ToLowerInvariant() switch
        {
            "next" => Math.Clamp(sheet.Step + 1, 1, 3),
            "back" => Math.Clamp(sheet.Step - 1, 1, 3),
            _ when request.Step is >= 1 and <= 3 => request.Step,
            _ => sheet.Step,
        };

        var (aggRights, aggSignals) = AggregateRightsAndSignals(state, sheet.IncludedScriptIds);
        return state with
        {
            ShareSheet = sheet with
            {
                IsOpen = true,
                Step = nextStep,
                RequiredRights = aggRights,
                SubscribedSignals = aggSignals,
                Error = null,
            },
            Status = $"ShareSheet · Step {nextStep} / 3",
        };
    }

    public static CreatorWorkspaceState? EditShareField(CreatorWorkspaceState state, CreatorEditShareField request)
    {
        if (Blank(request.Field) is not { } field)
        {
            return null;
        }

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
        Context ctx,
        CreatorWorkspaceState state,
        CreatorPublishExperienceBundle request)
    {
        state = await EnsureBehaviorsLoadedAsync(ctx, state);

        var sheet = state.ShareSheet;
        var handle = Blank(request.Handle) ?? sheet.FullHandle;
        var slash = handle.IndexOf('/', StringComparison.Ordinal);
        var publisher = slash > 0 ? handle[..slash] : sheet.PublisherHandle;
        var experienceId = slash > 0 && slash + 1 < handle.Length ? handle[(slash + 1)..] : handle;
        var title = Blank(request.Title) ?? Blank(sheet.Title) ?? experienceId;
        var description = Blank(request.Description) ?? sheet.Description;
        var version = Blank(request.Version) ?? (string.IsNullOrWhiteSpace(sheet.Version) ? "1.0.0" : sheet.Version);
        var scriptIds = request.ScriptIds is { Length: > 0 } explicitIds
            ? explicitIds
            : (sheet.IncludedScriptIds.Length > 0
                ? sheet.IncludedScriptIds
                : (state.ActiveBehavior is { } ab ? [ab.ScriptId] : []));

        var selectedEntries = scriptIds
            .Select(id => FindBehavior(state, id))
            .OfType<CreatorBehaviorEntry>()
            .ToArray();
        if (selectedEntries.Length == 0)
        {
            return state with
            {
                ShareSheet = sheet with { IsOpen = true, Error = "Select at least one behavior script before publishing." },
                Status = "Experience packaging failed: no scripts selected.",
            };
        }

        var (rights, signals) = AggregateRightsAndSignals(state, [.. selectedEntries.Select(static e => e.ScriptId)]);
        var expBundle = CreatorBehaviorCatalog.BuildExperienceBundle(
            publisher,
            experienceId,
            version,
            title,
            description,
            selectedEntries,
            rights,
            ctx.NowUtc());
        var digest = expBundle.Sha256;

        var files = new List<SharedSourceFile>(selectedEntries.Length * 2 + 1);
        foreach (var entry in selectedEntries.OrderBy(static e => e.ScriptId, StringComparer.Ordinal))
        {
            files.Add(new SharedSourceFile(entry.FeatureFileName, entry.FeatureText));
            files.Add(new SharedSourceFile(entry.FileName, entry.CSharpSource));
        }

        var manifestSummary = string.Join(
            '\n',
            $"Experience: {handle} v{version}",
            $"Digest: {digest}",
            $"Scripts: {string.Join(", ", selectedEntries.Select(static e => e.ScriptId))}",
            $"Twin Rights: {(rights.Length > 0 ? string.Join(", ", rights) : "None")}",
            $"Signals: {(signals.Length > 0 ? string.Join(", ", signals) : "None")}");
        files.Add(new SharedSourceFile("EXPERIENCE.txt", manifestSummary));

        if (ctx.Marketplace is { } marketplace)
        {
            try
            {
                await marketplace.UpsertExperience(expBundle);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                ctx.Log.LogWarning(error, "Marketplace experience upsert failed for {Handle}.", handle);
                return state with
                {
                    ShareSheet = sheet with { IsOpen = true, Step = 3, Error = error.Message },
                    Status = $"Could not publish {handle}: {error.Message}",
                };
            }
        }

        var postId = $"exp-{experienceId}";
        if (ctx.Posts is { } posts)
        {
            try
            {
                var summaryText = $"{description}\n\n{manifestSummary}";
                postId = await posts.Publish(new PostDraft(
                    summaryText,
                    [],
                    new AppDefinitionShare(handle, title, [.. files]),
                    Id: postId,
                    Title: title,
                    Audience: new Audience.Only([]),
                    CreatedAt: ctx.NowUtc()));
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                ctx.Log.LogWarning(error, "Post publish failed while packaging experience {Handle}.", handle);
                return state with
                {
                    ShareSheet = sheet with { IsOpen = true, Step = 3, Error = error.Message },
                    Status = $"Could not publish {handle}: {error.Message}",
                };
            }
        }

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
                IncludedScriptIds = [.. selectedEntries.Select(static e => e.ScriptId)],
                RequiredRights = rights,
                SubscribedSignals = signals,
                PublishedDigest = digest,
                PublishedPostId = postId,
                Error = null,
            },
            Status = $"Published Experience {handle} ({ShortSha(digest)})",
        };
    }

    public static async Task<CreatorWorkspaceState> SetSidebarTabAsync(
        Context ctx,
        CreatorWorkspaceState state,
        CreatorSetSidebarTab request)
    {
        var next = state.SetSidebarTab(request.Tab);
        next = await RefreshMarketplaceSkillsAsync(ctx, next);
        if (next.SidebarTab == "marketplace"
            && next.SelectedMarketplaceSkill is null
            && next.MarketplaceSkills.FirstOrDefault() is { } first)
        {
            next = await SelectMarketplaceSkillAsync(ctx, next, new CreatorSelectMarketplaceSkill(first.ExperienceId));
        }

        return next;
    }

    public static CreatorWorkspaceState SearchSkills(CreatorWorkspaceState state, CreatorSearchSkills request)
        => state with { SkillSearchQuery = request.Value?.Trim() ?? string.Empty };

    public static async Task<CreatorWorkspaceState> SelectMarketplaceSkillAsync(
        Context ctx,
        CreatorWorkspaceState state,
        CreatorSelectMarketplaceSkill request)
    {
        var expId = Blank(request.ExperienceId);
        if (expId is null)
        {
            return state;
        }

        ExperienceBundle? bundle = null;
        if (ctx.Marketplace is { } marketplace)
        {
            try
            {
                bundle = await marketplace.ReadExperience(expId);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                ctx.Log.LogWarning(error, "Could not read Marketplace skill '{ExperienceId}'.", expId);
            }
        }

        if (bundle is null)
        {
            return state.SetSidebarTab("marketplace") with
            {
                SelectedMarketplaceSkillId = expId,
                SelectedMarketplaceSkill = null,
                PendingMarketplaceConsentId = null,
                Status = $"Skill '{expId}' was not found in Marketplace.",
            };
        }

        return state.SetSidebarTab("marketplace") with
        {
            SelectedMarketplaceSkillId = bundle.Manifest.ExperienceId,
            SelectedMarketplaceSkill = bundle,
            PendingMarketplaceConsentId = null,
            Status = $"Marketplace · {bundle.Manifest.Title}",
        };
    }

    public static async Task<CreatorWorkspaceState> InstallMarketplaceSkillAsync(
        Context ctx,
        CreatorWorkspaceState state,
        CreatorInstallMarketplaceSkill request)
    {
        var expId = Blank(request.ExperienceId) ?? state.SelectedMarketplaceSkill?.Manifest.ExperienceId;
        if (expId is null)
        {
            return state with { Status = "Select a Marketplace skill to install." };
        }

        if (string.Equals(request.ApprovedSha256, "cancel", StringComparison.OrdinalIgnoreCase))
        {
            return state with { PendingMarketplaceConsentId = null, Status = "Cancelled installation." };
        }

        var current = state;
        if (current.SelectedMarketplaceSkill is not { } bundle
            || !string.Equals(bundle.Manifest.ExperienceId, expId, StringComparison.OrdinalIgnoreCase))
        {
            current = await SelectMarketplaceSkillAsync(ctx, current, new CreatorSelectMarketplaceSkill(expId));
            bundle = current.SelectedMarketplaceSkill;
        }

        if (bundle is null)
        {
            return current;
        }

        var approvedSha = Blank(request.ApprovedSha256);
        if (approvedSha is null)
        {
            return current with
            {
                PendingMarketplaceConsentId = bundle.Manifest.ExperienceId,
                Status = $"Review & approve '{bundle.Manifest.Title}' before installing.",
            };
        }

        if (ctx.ExperienceStore is not { } store)
        {
            return current with { Status = "Skill store is unavailable in this brain." };
        }

        try
        {
            var outcome = await store.InstallBundle(bundle, approvedSha);
            if (!outcome.Ok)
            {
                return current with
                {
                    PendingMarketplaceConsentId = null,
                    Status = outcome.Message ?? $"Could not install '{expId}'.",
                };
            }

            var refreshed = await RefreshBehaviorsAsync(ctx, current with { PendingMarketplaceConsentId = null });
            var firstMounted = outcome.MountedScripts?.FirstOrDefault()
                ?? bundle.Scripts.FirstOrDefault()?.ScriptId;
            if (!string.IsNullOrWhiteSpace(firstMounted) && FindBehavior(refreshed, firstMounted) is not null)
            {
                refreshed = await SelectBehaviorAsync(ctx, refreshed, new CreatorSelectBehavior(firstMounted));
            }

            return refreshed with
            {
                Status = $"Installed skill '{bundle.Manifest.Title}' ({outcome.MountedScripts?.Length ?? 0} mounted)",
            };
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ctx.Log.LogWarning(error, "Marketplace skill install failed for '{ExperienceId}'.", expId);
            return current with
            {
                PendingMarketplaceConsentId = null,
                Status = $"Could not install '{expId}': {error.Message}",
            };
        }
    }

    public static async Task<CreatorWorkspaceState> UninstallMarketplaceSkillAsync(
        Context ctx,
        CreatorWorkspaceState state,
        CreatorUninstallMarketplaceSkill request)
    {
        var expId = Blank(request.ExperienceId) ?? state.SelectedMarketplaceSkill?.Manifest.ExperienceId;
        if (expId is null)
        {
            return state;
        }

        if (ctx.ExperienceStore is not { } store)
        {
            return state with { Status = "Skill store is unavailable in this brain." };
        }

        try
        {
            var removed = await store.UninstallExperience(expId);
            var refreshed = await RefreshBehaviorsAsync(ctx, state with { PendingMarketplaceConsentId = null });
            return refreshed with
            {
                Status = removed ? $"Uninstalled '{expId}'." : $"'{expId}' was not installed.",
            };
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ctx.Log.LogWarning(error, "Marketplace skill uninstall failed for '{ExperienceId}'.", expId);
            return state with { Status = $"Could not uninstall '{expId}': {error.Message}" };
        }
    }

    public static async Task<CreatorWorkspaceState> RefreshBehaviorsAsync(Context ctx, CreatorWorkspaceState state)
    {
        BehaviorScriptManifest[] mounted = [];
        if (ctx.BehaviorHost is { } host)
        {
            try
            {
                mounted = await host.ListMounted();
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                ctx.Log.LogWarning(error, "Optional IBehaviorHost.ListMounted skipped.");
            }
        }

        var merged = CreatorBehaviorCatalog.MergeCatalog(state.Behaviors, mounted);
        var activeId = state.SelectedBehaviorId;
        if (string.IsNullOrWhiteSpace(activeId)
            || !merged.Any(b => string.Equals(b.ScriptId, activeId, StringComparison.Ordinal)))
        {
            activeId = merged.FirstOrDefault()?.ScriptId;
        }

        if (activeId is not null && Array.Find(merged, b => string.Equals(b.ScriptId, activeId, StringComparison.Ordinal)) is { } activeEntry)
        {
            var hydrated = await HydrateFromSkillNeuronAsync(ctx, activeEntry);
            var inspected = await RefreshEntryCapabilitiesAsync(ctx, hydrated);
            for (var i = 0; i < merged.Length; i++)
            {
                if (string.Equals(merged[i].ScriptId, inspected.ScriptId, StringComparison.Ordinal))
                {
                    merged[i] = inspected;
                    break;
                }
            }
        }

        var next = state with
        {
            Behaviors = merged,
            SelectedBehaviorId = activeId,
            Status = state.Status,
        };

        return await RefreshMarketplaceSkillsAsync(ctx, next);
    }

    public static async Task<CreatorWorkspaceState> RefreshMarketplaceSkillsAsync(Context ctx, CreatorWorkspaceState state)
    {
        ExperienceManifest[] marketplaceSkills = state.MarketplaceSkills;
        InstalledExperienceRecord[] installedSkills = state.InstalledMarketplaceSkills;

        if (ctx.Marketplace is { } marketplace)
        {
            try
            {
                marketplaceSkills = await marketplace.ListExperiences();
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                ctx.Log.LogWarning(error, "Optional IMarketplace.ListExperiences skipped.");
            }
        }

        if (ctx.ExperienceStore is { } store)
        {
            try
            {
                installedSkills = await store.ListInstalled();
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                ctx.Log.LogWarning(error, "Optional IExperienceStore.ListInstalled skipped.");
            }
        }

        return state with
        {
            MarketplaceSkills = marketplaceSkills,
            InstalledMarketplaceSkills = installedSkills,
        };
    }

    public static CreatorBehaviorEntry? FindBehavior(CreatorWorkspaceState state, string scriptId)
        => Array.Find(state.Behaviors, b => string.Equals(b.ScriptId, scriptId, StringComparison.Ordinal));

    private static async Task<CreatorWorkspaceState> EnsureBehaviorsLoadedAsync(Context ctx, CreatorWorkspaceState state)
        => state.Behaviors.Length == 0 ? await RefreshBehaviorsAsync(ctx, state) : state;

    private static async Task<CreatorBehaviorEntry> HydrateFromSkillNeuronAsync(Context ctx, CreatorBehaviorEntry entry)
    {
        if (entry.HasUnsavedEdits || ctx.Skill(entry.ScriptId) is not { } skill)
        {
            return entry;
        }

        try
        {
            var snap = await skill.Read();
            if (snap.Version <= 0 && snap.PendingRevision is null)
            {
                return entry;
            }

            return entry with
            {
                DisplayName = string.IsNullOrWhiteSpace(snap.Title) ? entry.DisplayName : snap.Title,
                CSharpSource = !string.IsNullOrWhiteSpace(snap.CSharpSource)
                    ? snap.CSharpSource
                    : (snap.PendingRevision?.CSharpSource ?? entry.CSharpSource),
                FeatureText = !string.IsNullOrWhiteSpace(snap.FeatureText)
                    ? snap.FeatureText
                    : (snap.PendingRevision?.FeatureText is { Length: > 0 } pf ? pf : entry.FeatureText),
                Version = Math.Max(1, snap.Version),
                ConsentedContracts = snap.ConsentedContracts,
                PendingRevision = snap.PendingRevision,
            };
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ctx.Log.LogWarning(error, "Optional ISkill.Read skipped for {ScriptId}.", entry.ScriptId);
            return entry;
        }
    }

    private static async Task<CreatorBehaviorEntry> RefreshEntryCapabilitiesAsync(Context ctx, CreatorBehaviorEntry entry)
    {
        var caps = await InspectCapabilitiesSafeAsync(ctx, entry.ScriptId, entry.CSharpSource);
        return CreatorBehaviorCatalog.BuildEntry(
            entry.ScriptId,
            entry.DisplayName,
            entry.ExperienceId,
            entry.Origin,
            entry.FeatureText,
            entry.CSharpSource,
            caps,
            entry.HasUnsavedEdits) with
        {
            IsMounted = entry.IsMounted,
            MountStatus = entry.MountStatus,
            MountedSha256 = entry.MountedSha256,
            LastError = entry.LastError,
            ProcessedCount = entry.ProcessedCount,
            Version = entry.Version,
            ConsentedContracts = entry.ConsentedContracts,
            PendingRevision = entry.PendingRevision,
        };
    }

    private static async Task<BehaviorCapabilities> InspectCapabilitiesSafeAsync(Context ctx, string scriptId, string csharpSource)
    {
        if (ctx.BehaviorHost is { } host)
        {
            try
            {
                return await host.InspectCapabilities(scriptId, csharpSource);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                ctx.Log.LogWarning(error, "IBehaviorHost.InspectCapabilities failed for {ScriptId}; using structural fallback.", scriptId);
            }
        }

        var summary = CreatorStateSpaceInspector.AnalyzeBehaviorSource(scriptId, csharpSource);
        var sha = CreatorBehaviorCatalog.ComputeSha256(csharpSource ?? string.Empty);
        var isValid = !string.IsNullOrWhiteSpace(csharpSource);
        return new BehaviorCapabilities(
            scriptId,
            sha,
            [.. summary.Capabilities],
            [.. summary.Triggers],
            [],
            isValid,
            isValid ? [] : ["Behavior script source cannot be empty."]);
    }

    private static (string[] Rights, string[] Signals) AggregateRightsAndSignals(CreatorWorkspaceState state, string[] scriptIds)
    {
        var set = new HashSet<string>(scriptIds, StringComparer.Ordinal);
        var entries = state.Behaviors.Where(b => set.Contains(b.ScriptId)).ToArray();
        var rights = entries.SelectMany(static e => e.ScopedContracts).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var signals = entries.SelectMany(static e => e.SubscribedSignals).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        return (rights, signals);
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string ShortSha(string sha)
        => string.IsNullOrEmpty(sha) ? "none" : (sha.Length <= 8 ? sha : sha[..8]);
}
