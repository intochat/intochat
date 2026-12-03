using System.Globalization;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Social;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Creator;

public sealed partial class CreatorApp
{
    private const string MountConsentKind = "behavior.hot-mount";

    [On]
    public async Task SelectBehavior(CreatorSelectBehavior request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureBehaviorsLoadedAsync();

        var scriptId = Blank(request.ScriptId)
            ?? State.ActiveBehavior?.ScriptId
            ?? CreatorBehaviorCatalog.DefaultRouterId;
        var entry = FindBehavior(scriptId);
        if (entry is null)
        {
            await Show(State with { Status = $"Behavior '{scriptId}' was not found." });
            return;
        }

        var inspected = await RefreshEntryCapabilitiesAsync(entry);
        await Show(State.UpsertBehavior(inspected).SelectBehavior(inspected.ScriptId));
    }

    [On]
    public async Task NewBehavior(CreatorNewBehavior request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureBehaviorsLoadedAsync();

        var draft = CreatorBehaviorCatalog.CreateDraft(
            Blank(request.ScriptId),
            Blank(request.ExperienceId),
            State.Behaviors.Length);
        var inspected = await RefreshEntryCapabilitiesAsync(draft);

        await Show(State.UpsertBehavior(inspected).SelectBehavior(inspected.ScriptId) with
        {
            Status = $"Created draft behavior {inspected.ScriptId}",
        });
    }

    [On]
    public async Task EditBehaviorFeature(CreatorEditBehaviorFeature request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureBehaviorsLoadedAsync();

        var scriptId = Blank(request.ScriptId) ?? State.ActiveBehavior?.ScriptId;
        if (scriptId is null || FindBehavior(scriptId) is not { } entry)
        {
            return;
        }

        var updated = entry with
        {
            FeatureText = request.Value ?? string.Empty,
            HasUnsavedEdits = true,
        };
        await Show(State.UpsertBehavior(updated) with { Status = $"Edited {updated.FeatureFileName}" });
    }

    [On]
    public async Task EditBehaviorScript(CreatorEditBehaviorScript request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureBehaviorsLoadedAsync();

        var scriptId = Blank(request.ScriptId) ?? State.ActiveBehavior?.ScriptId;
        if (scriptId is null || FindBehavior(scriptId) is not { } entry)
        {
            return;
        }

        var nextSource = request.Value ?? string.Empty;
        var caps = await InspectCapabilitiesSafeAsync(scriptId, nextSource);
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
        };

        await Show(State.UpsertBehavior(updated) with
        {
            Status = updated.IsValid
                ? $"AST valid · {updated.ScriptId} ({ShortSha(updated.Sha256)})"
                : $"AST errors in {updated.ScriptId}",
        });
    }

    [On]
    public async Task ToggleScriptEditor(CreatorToggleScriptEditor request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var nextShow = request.Show ?? !State.ShowScriptEditor;
        await Show(State with { ShowScriptEditor = nextShow });
    }

    [On]
    public async Task ExecuteBehaviorScenarios(CreatorRunScenarios request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureBehaviorsLoadedAsync();

        var target = Blank(request.ScriptId) is { } explicitId
            ? FindBehavior(explicitId)
            : State.ActiveBehavior;
        var scriptId = Blank(request.ScriptId)
            ?? target?.ScriptId
            ?? CreatorBehaviorCatalog.DefaultRouterId;
        var featureText = request.FeatureText ?? target?.FeatureText ?? string.Empty;
        var csharpSource = request.CSharpSource ?? target?.CSharpSource ?? string.Empty;

        var capabilities = await InspectCapabilitiesSafeAsync(scriptId, csharpSource);
        var report = CreatorScenarioRunner.RunDeterministic(scriptId, featureText, csharpSource, capabilities);

        var nextState = State;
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
            };
            nextState = nextState.UpsertBehavior(refreshedEntry);
        }

        var passRate = report.TotalCount > 0 ? (double)report.PassedCount / report.TotalCount : 0.0;
        var status = string.Create(
            CultureInfo.InvariantCulture,
            $"{report.PassedCount}/{report.TotalCount} scenarios passed in {report.ElapsedMs:0.0}ms");

        await Show(nextState with
        {
            LastScenarioRun = report,
            Transcript = report.Summary,
            Inspection = nextState.Inspection with { ScenarioPassRate = passRate },
            Status = status,
        });
    }

    [On]
    public async Task HotMountBehavior(CreatorHotMountBehavior request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureBehaviorsLoadedAsync();

        var scriptId = Blank(request.ScriptId) ?? State.ActiveBehavior?.ScriptId;
        if (scriptId is null || FindBehavior(scriptId) is not { } entry)
        {
            await Show(State with { Status = "Select a behavior script to hot-mount." });
            return;
        }

        var experienceId = Blank(request.ExperienceId) ?? entry.ExperienceId;
        var capabilities = await InspectCapabilitiesSafeAsync(entry.ScriptId, entry.CSharpSource);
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
        };

        if (!capabilities.IsValid)
        {
            var errorSummary = capabilities.ValidationErrors.Length > 0
                ? capabilities.ValidationErrors[0]
                : "Compilation or AST check failed.";
            await Show(State.UpsertBehavior(inspectedEntry) with
            {
                Status = $"Cannot mount {entry.ScriptId}: {errorSummary}",
            });
            return;
        }

        // Non-person callers (Agent / App / delegated) must request [PersonOnly] owner capability consent first.
        if (IsNonPersonCaller())
        {
            var planId = $"hot-mount:{entry.ScriptId}:{ShortSha(capabilities.Sha256)}";
            var rightsSummary = capabilities.ScopedContracts.Length > 0
                ? string.Join(", ", capabilities.ScopedContracts)
                : "(no scoped contracts)";
            var signalsSummary = capabilities.SubscribedSignals.Length > 0
                ? string.Join(", ", capabilities.SubscribedSignals)
                : "(no signal subscriptions)";

            if (ConfirmationRequests is { } requests)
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
                    Log.LogDebug(error, "Optional confirmation request skipped for {ScriptId}.", entry.ScriptId);
                }
            }

            await Show(State.UpsertBehavior(inspectedEntry) with
            {
                PendingMountConsentPlanId = planId,
                PendingMountConsentScriptId = entry.ScriptId,
                Status = $"Owner consent required to hot-mount {entry.ScriptId} ({ShortSha(capabilities.Sha256)}).",
            });
            return;
        }

        if (BehaviorHost is not { } host)
        {
            await Show(State.UpsertBehavior(inspectedEntry) with
            {
                Status = $"Behavior host unavailable in this brain for {entry.ScriptId}.",
            });
            return;
        }

        try
        {
            var mountResult = await host.Mount(entry.ScriptId, entry.CSharpSource, capabilities.Sha256, experienceId);
            if (!mountResult.Succeeded || mountResult.Manifest is null)
            {
                var err = mountResult.Errors.Length > 0 ? string.Join("; ", mountResult.Errors) : "Mount failed.";
                await Show(State.UpsertBehavior(inspectedEntry with { LastError = err }) with
                {
                    Status = $"Hot-mount failed for {entry.ScriptId}: {err}",
                });
                return;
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
            };

            await Show(State.UpsertBehavior(mountedEntry) with
            {
                PendingMountConsentPlanId = null,
                PendingMountConsentScriptId = null,
                Status = $"Mounted {manifest.ScriptId} ({ShortSha(manifest.Sha256)})",
            });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogDebug(error, "Hot-mount failed for {ScriptId}.", entry.ScriptId);
            await Show(State.UpsertBehavior(inspectedEntry with { LastError = error.Message }) with
            {
                Status = $"Hot-mount failed for {entry.ScriptId}: {error.Message}",
            });
        }
    }

    [On]
    public async Task UnmountBehavior(CreatorUnmountBehavior request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureBehaviorsLoadedAsync();

        var scriptId = Blank(request.ScriptId) ?? State.ActiveBehavior?.ScriptId;
        if (scriptId is null)
        {
            return;
        }

        if (BehaviorHost is not { } host)
        {
            await Show(State with { Status = $"Behavior host unavailable to unmount {scriptId}." });
            return;
        }

        try
        {
            var removed = await host.Unmount(scriptId);
            if (FindBehavior(scriptId) is { } entry)
            {
                await Show(State.UpsertBehavior(entry with
                {
                    IsMounted = false,
                    MountStatus = null,
                    MountedSha256 = null,
                    LastError = null,
                }) with
                {
                    Status = removed ? $"Unmounted {scriptId}" : $"{scriptId} was not mounted.",
                });
            }
            else
            {
                await Show(State with { Status = removed ? $"Unmounted {scriptId}" : $"{scriptId} was not mounted." });
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            DigitalBrain.Log.Swallow.LogSwallowed(IntoChat.OS.Host.Logging.OsConsoleLog.For<CreatorApp>(), error, "unmounting behavior script");
            await Show(State with { Status = $"Could not unmount {scriptId}: {error.Message}" });
        }
    }

    [On]
    public async Task OpenShareExperienceSheet(CreatorOpenShareExperienceSheet request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureBehaviorsLoadedAsync();

        var active = State.ActiveBehavior;
        var publisher = Blank(request.Publisher)
            ?? Blank(Context.Caller?.For?.Account)
            ?? Blank(TryBrainIdValue())
            ?? "local";
        var expId = Blank(request.ExperienceId)
            ?? Blank(active?.ExperienceId)
            ?? "custom-experience";

        var included = State.Behaviors
            .Where(b => string.Equals(b.ExperienceId, expId, StringComparison.Ordinal)
                || string.Equals(b.ScriptId, active?.ScriptId, StringComparison.Ordinal))
            .Select(static b => b.ScriptId)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (included.Length == 0 && active is not null)
        {
            included = [active.ScriptId];
        }

        var (rights, signals) = AggregateRightsAndSignals(included);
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

        await Show(State with
        {
            ShareSheet = sheet,
            Status = $"ShareSheet · {sheet.FullHandle}",
        });
    }

    [On]
    public async Task ShareSheetStep(CreatorShareSheetStep request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var sheet = State.ShareSheet;
        var action = Blank(request.Action);

        if (string.Equals(action, "close", StringComparison.OrdinalIgnoreCase))
        {
            await Show(State with { ShareSheet = sheet with { IsOpen = false, Error = null }, Status = "Closed ShareSheet" });
            return;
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
            var (rights, signals) = AggregateRightsAndSignals(nextIncluded);
            await Show(State with
            {
                ShareSheet = sheet with
                {
                    IsOpen = true,
                    IncludedScriptIds = nextIncluded,
                    RequiredRights = rights,
                    SubscribedSignals = signals,
                    Error = null,
                },
            });
            return;
        }

        var nextStep = action?.ToLowerInvariant() switch
        {
            "next" => Math.Clamp(sheet.Step + 1, 1, 3),
            "back" => Math.Clamp(sheet.Step - 1, 1, 3),
            _ when request.Step is >= 1 and <= 3 => request.Step,
            _ => sheet.Step,
        };

        var (aggRights, aggSignals) = AggregateRightsAndSignals(sheet.IncludedScriptIds);
        await Show(State with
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
        });
    }

    [On]
    public async Task EditShareField(CreatorEditShareField request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Blank(request.Field) is not { } field)
        {
            return;
        }

        var value = request.Value ?? string.Empty;
        var sheet = State.ShareSheet;
        var next = field.ToLowerInvariant() switch
        {
            "publisher" => sheet with { PublisherHandle = value.Trim() },
            "experience-id" or "experience" => sheet with { ExperienceId = value.Trim() },
            "title" => sheet with { Title = value },
            "description" => sheet with { Description = value },
            "version" => sheet with { Version = value.Trim() },
            _ => sheet,
        };

        await Show(State with { ShareSheet = next with { Error = null } });
    }

    [On]
    public async Task PublishExperienceBundle(CreatorPublishExperienceBundle request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureBehaviorsLoadedAsync();

        var sheet = State.ShareSheet;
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
                : (State.ActiveBehavior is { } ab ? [ab.ScriptId] : []));

        var selectedEntries = scriptIds
            .Select(FindBehavior)
            .OfType<CreatorBehaviorEntry>()
            .ToArray();
        if (selectedEntries.Length == 0)
        {
            await Show(State with
            {
                ShareSheet = sheet with { IsOpen = true, Error = "Select at least one behavior script before publishing." },
                Status = "Experience packaging failed: no scripts selected.",
            });
            return;
        }

        var digest = CreatorBehaviorCatalog.ComputeBundleDigest(handle, version, selectedEntries);
        var (rights, signals) = AggregateRightsAndSignals([.. selectedEntries.Select(static e => e.ScriptId)]);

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

        var postId = $"exp-{experienceId}";
        if (Posts is { } posts)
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
                    CreatedAt: NowUtc()));
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log.LogDebug(error, "Post publish failed while packaging experience {Handle}.", handle);
                await Show(State with
                {
                    ShareSheet = sheet with { IsOpen = true, Step = 3, Error = error.Message },
                    Status = $"Could not publish {handle}: {error.Message}",
                });
                return;
            }
        }

        if (Marketplace is { } marketplace)
        {
            try
            {
                var expId = ExperienceBundle.NormalizeId(publisher, experienceId);
                var expScripts = selectedEntries
                    .Select(static e => new ExperienceBehaviorScript(e.ScriptId, e.CSharpSource, e.Sha256))
                    .ToArray();
                var expFeatures = selectedEntries
                    .Select(static e => new ExperienceFeatureFile(e.FeatureFileName, e.FeatureText))
                    .ToArray();
                var expManifest = new ExperienceManifest(
                    ExperienceId: expId,
                    Publisher: publisher,
                    Version: version,
                    Title: title,
                    Summary: description,
                    Icon: "sparkles",
                    Category: "Experience",
                    ScreenAppKeys: [],
                    RequiredContracts: rights,
                    Sha256: string.Empty,
                    ScriptCount: expScripts.Length,
                    FeatureCount: expFeatures.Length,
                    OwnerRuleCount: 0,
                    IsPublic: true,
                    PublishedAt: NowUtc());
                var expBundle = new ExperienceBundle(
                    expManifest,
                    expScripts,
                    [],
                    expFeatures,
                    rights,
                    [],
                    string.Empty).WithComputedDigest();
                await marketplace.UpsertExperience(expBundle);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log.LogDebug(error, "Optional marketplace experience upsert skipped for {Handle}.", handle);
            }

            try
            {
                var appSources = selectedEntries
                    .Select(static e => new AppSourceFile(e.FileName, e.CSharpSource))
                    .ToArray();
                var package = new AppPackage(
                    Key: experienceId,
                    Version: version,
                    Title: title,
                    Summary: description,
                    Icon: "sparkles",
                    Category: "Experience",
                    Author: publisher,
                    SourceFiles: appSources,
                    Needs: new AppPackageNeeds([], signals, [], []),
                    DefaultSettingsJson: "{}",
                    Digest: digest);
                var listing = new MarketplaceListing(
                    Publisher: publisher,
                    Source: new AppSource.Brain(publisher, TryBrainIdValue()),
                    Name: experienceId,
                    Title: title,
                    Description: description,
                    Version: version,
                    Icon: "sparkles",
                    Package: package);
                await marketplace.Upsert(listing);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log.LogDebug(error, "Optional marketplace listing skipped for experience {Handle}.", handle);
            }
        }

        await Show(State with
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
        });
    }

    private async Task EnsureBehaviorsLoadedAsync()
    {
        if (State.Behaviors.Length == 0)
        {
            await RefreshBehaviorsAsync();
        }
    }

    private async Task RefreshBehaviorsAsync()
    {
        BehaviorScriptManifest[] mounted = [];
        if (BehaviorHost is { } host)
        {
            try
            {
                mounted = await host.ListMounted();
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log.LogDebug(error, "Optional IBehaviorHost.ListMounted skipped.");
            }
        }

        SavedScript[] saved = [];
        if (SavedScripts is { } savedScripts)
        {
            try
            {
                saved = await savedScripts.ListAsync();
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log.LogDebug(error, "Optional ISavedScripts.ListAsync skipped.");
            }
        }

        var merged = CreatorBehaviorCatalog.MergeCatalog(State.Behaviors, mounted, saved);
        var activeId = State.SelectedBehaviorId;
        if (string.IsNullOrWhiteSpace(activeId)
            || !merged.Any(b => string.Equals(b.ScriptId, activeId, StringComparison.Ordinal)))
        {
            activeId = merged.FirstOrDefault()?.ScriptId;
        }

        if (activeId is not null && Array.Find(merged, b => string.Equals(b.ScriptId, activeId, StringComparison.Ordinal)) is { } activeEntry)
        {
            var inspected = await RefreshEntryCapabilitiesAsync(activeEntry);
            for (var i = 0; i < merged.Length; i++)
            {
                if (string.Equals(merged[i].ScriptId, inspected.ScriptId, StringComparison.Ordinal))
                {
                    merged[i] = inspected;
                    break;
                }
            }
        }

        await Show(State with
        {
            Behaviors = merged,
            SelectedBehaviorId = activeId,
            Status = State.Status,
        });
    }

    private async Task<CreatorBehaviorEntry> RefreshEntryCapabilitiesAsync(CreatorBehaviorEntry entry)
    {
        var caps = await InspectCapabilitiesSafeAsync(entry.ScriptId, entry.CSharpSource);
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
        };
    }

    private async Task<BehaviorCapabilities> InspectCapabilitiesSafeAsync(string scriptId, string csharpSource)
    {
        if (BehaviorHost is { } host)
        {
            try
            {
                return await host.InspectCapabilities(scriptId, csharpSource);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log.LogDebug(error, "IBehaviorHost.InspectCapabilities failed for {ScriptId}; using structural fallback.", scriptId);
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

    private CreatorBehaviorEntry? FindBehavior(string scriptId)
        => Array.Find(State.Behaviors, b => string.Equals(b.ScriptId, scriptId, StringComparison.Ordinal));

    private bool IsNonPersonCaller()
    {
        try
        {
            return Context.Caller is { } caller && caller.Actor is not (Actor.Person or Actor.Kernel);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private (string[] Rights, string[] Signals) AggregateRightsAndSignals(string[] scriptIds)
    {
        var set = new HashSet<string>(scriptIds, StringComparer.Ordinal);
        var entries = State.Behaviors.Where(b => set.Contains(b.ScriptId)).ToArray();
        var rights = entries.SelectMany(static e => e.ScopedContracts).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var signals = entries.SelectMany(static e => e.SubscribedSignals).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        return (rights, signals);
    }

    private static string ShortSha(string sha)
        => string.IsNullOrEmpty(sha) ? "none" : (sha.Length <= 8 ? sha : sha[..8]);
}
