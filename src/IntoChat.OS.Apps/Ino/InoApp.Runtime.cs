using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Apps.AgentApp;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Flutter.Compute;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts.Grants;
using IntoChat.OS.UI;
using TaskStatus = IntoChat.OS.Modules.Apps.Tasks.TaskStatus;

namespace IntoChat.OS.Apps.Ino;

public sealed record InoRuntimeView(
    ModelChoice[]? PickerChoices,
    VoiceAbilities Voice,
    string[] InstalledLocalModels,
    string? ActiveDownloadNote,
    InoResolvedModel? ResolvedModel = null);

public sealed record InoResolvedModel(string? EffectiveModel, string DisplayModel);

public sealed record InoChooseModelResult(bool Installed, string? SelectedModel, string Status, bool ClearError);

public sealed record InoSaveProviderResult(bool Saved, string? SelectedModel, string? Provider, string Status);

public sealed record SpecialistProfile(
    string AppId,
    string? Title,
    string? Description,
    string? Handle,
    string[] Starters);

public sealed record SpecialistAuthoringOutcome(
    bool Succeeded,
    string? ConversationId = null,
    string? Title = null,
    string? ErrorCode = null,
    string? ErrorMessage = null);

public sealed record SquadCreateOutcome(
    bool Succeeded,
    string? ConversationId = null,
    string? Title = null,
    string? ErrorCode = null,
    string? ErrorMessage = null);

public sealed record SquadTasksProjection(
    InoTaskSummary[] Tasks,
    InoEngineerRunSummary[] EngineerRuns,
    bool HasTasksService);

public sealed record InoQueryDbOutcome(bool Succeeded, InoCard? Table = null, string? ErrorMessage = null);

public sealed partial class InoApp
{
    private const string ApprovalsKey = "approvals/index";
    private const string ModelsKey = "main";
    private const string DataKey = "ino/data";

    private IConversation ConversationOf(string conversationId)
        => InoModel.TryParseForeignConversationId(conversationId, out var foreignBrain, out var foreignKey) && foreignBrain != CurrentBrain
            ? Brain.Get<IConversation>(new NeuronId(foreignBrain, IConversation.Type, foreignKey))
            : Brain.Get<IConversation>(InoModel.ConversationKeyOf(conversationId));
    private IThreadDirectory SessionList => Brain.Get<IThreadDirectory>(IThreadDirectory.DefaultKey);
    private IInoRecords Records => Brain.Get<IInoRecords>(IInoRecords.Key);
    private IApprovals ApprovalsNeuron => Brain.Get<IApprovals>(ApprovalsKey);
    private IUserSettings UserSettings => Brain.Get<IUserSettings>(IUserSettings.DefaultKey);
    private IModelCatalog ModelCatalog => Brain.Get<IModelCatalog>(ModelsKey);
    private IInstalledApps InstalledApps => Brain.Get<IInstalledApps>(IInstalledApps.DefaultKey);
    private IData Data => Brain.Get<IData>(DataKey);
    private IMemory Memory => Brain.Get<IMemory>("memory");
    private IAgentContext Posture => Brain.Get<IAgentContext>(SecurityPosture.Key);
    private ICompute Compute => Brain.Get<ICompute>("compute");
    private ITasks Tasks => Brain.Get<ITasks>(ITasks.DefaultKey);
    private IBehaviorHost? BehaviorHost => Context.ClassOf("behavior.host") is not null ? Brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey) : null;
    private IExperienceStore? ExperienceStore => Context.ClassOf("apps.experiences") is not null ? Brain.Get<IExperienceStore>(IExperienceStore.DefaultKey) : null;
    private IMarketplace? MarketplaceDirectory
    {
        get
        {
            if (Context.ClassOf("apps.marketplace") is null) { return null; }
            var id = new NeuronId(BrainId.System("system"), "apps.marketplace", "main");
            return Brain.Get<IMarketplace>(id);
        }
    }
    private IApp AppOf(string appId) => Brain.Get<IApp>(AppNeuronIdOf(appId));

    private NeuronId AppNeuronIdOf(string appId)
    {
        var fullKey = IntoChat.OS.Host.Primitives.AppRef.Of(CurrentBrain, appId).Key;
        return new NeuronId(CurrentBrain, AppGrainType.Name, fullKey[(CurrentBrain.Value.Length + 1)..]);
    }

    private IDevice? GetThisDevice()
        => ThisMachine is { Value.Length: > 0 } machine && CurrentBrain.Value is { Length: > 0 }
            ? Brain.Get<IDevice>(new NeuronId(CurrentBrain, "devices.device", $"devices/{machine.Value}"))
            : null;

    // ── Messenger & Conversation operations ──────────────────────────────────────────────────────

    private Task<ConversationView?> ReadConversationAsync(string conversationId)
        => ReadOptionalAsync<ConversationView?>("conversation-read", null, async () =>
            await ConversationOf(conversationId).Read());

    private Task SayAsync(string conversationId, string prompt, ModelId? model = null)
        => ConversationOf(conversationId).Say(prompt, model);

    private Task StopConversationAsync(string conversationId)
        => TryOptionalAsync("conversation-stop", () => ConversationOf(conversationId).Stop());

    private Task RegenerateConversationAsync(string conversationId, EntryId reply)
        => ConversationOf(conversationId).Regenerate(reply);

    private Task PostConversationAsync(string conversationId, string text, string postId)
        => ConversationOf(conversationId).Post(text, postId);

    private Task SeatInoAsync(string conversationId, UserSettingsState settings, string? effectiveModel)
    {
        if (conversationId.StartsWith("squad-", StringComparison.Ordinal)
            || (InoModel.TryParseForeignConversationId(conversationId, out var foreignBrain, out _) && foreignBrain != CurrentBrain))
        {
            return Task.CompletedTask;
        }

        var effectiveSettings = string.IsNullOrWhiteSpace(effectiveModel)
            ? settings
            : settings with { DefaultModel = effectiveModel.Trim() };
        var definition = InoAgentDefinition.For(effectiveSettings);
        return TryOptionalAsync("conversation-seat", () =>
            ConversationOf(conversationId).Seat("ino", definition));
    }

    private Task ConfigureSharedRoomAsync(string conversationKey, ThreadTrustPosture posture, ThreadKind kind, string title)
        => TryOptionalAsync("configure-shared-room", () =>
            Brain.Get<IConversation>(conversationKey).Configure(posture, kind, title));

    private async Task PasteLinkAsync(string conversationId, Guid requestId, string app, string input, string text)
    {
        if (InoThread.TryExtractExperienceShare(text, out _, out _))
        {
            await ConversationOf(conversationId)
                .Post(text, InoLinkCard.LinkPostId(requestId));
            return;
        }

        if (input.StartsWith(InoThread.ExperienceSharePrefix, StringComparison.OrdinalIgnoreCase)
            && MarketplaceDirectory is { } marketplace)
        {
            var expId = input[InoThread.ExperienceSharePrefix.Length..].Trim();
            ExperienceBundle? bundle = null;
            await TryOptionalAsync("marketplace-experience", async () => bundle = await marketplace.ReadExperience(expId));
            if (bundle is not null)
            {
                var embedded = InoThread.EmbedExperienceShare(text, bundle.ToSharePayload());
                await ConversationOf(conversationId)
                    .Post(embedded, InoLinkCard.LinkPostId(requestId));
                return;
            }
        }

        var id = requestId.ToString("N");
        var kept = await Records.Read();
        if (!kept.Links.Any(link => link.Request == id))
        {
            await Records.Write(kept with { Links = [.. kept.Links.TakeLast(InoLinkCard.MaxLinksKept - 1), new InoLink(id, app, input)] });
        }

        await ConversationOf(conversationId)
            .Post(string.IsNullOrWhiteSpace(text) ? app : text, InoLinkCard.LinkPostId(requestId));
    }

    private Task<string?> ReadLinksJsonAsync()
        => ReadOptionalAsync<string?>("ino-links", null, async () =>
        {
            var records = await Records.Read();
            return records.Links.Length == 0 ? null : InoLinkCard.SerializeLinks(records.Links);
        });

    private Task<ThreadShelf?> ReadShelfAsync()
        => ReadOptionalAsync<ThreadShelf?>("thread-shelf", null, async () => await SessionList.Shelf());

    private Task<ThreadPage?> ReadSessionsAsync(int take = 20)
        => ReadOptionalAsync<ThreadPage?>("sessions-list", null, async () => await SessionList.List(archived: false, skip: 0, take: take));

    private Task<ThreadPage?> ReadArchivedSessionsAsync(int take = 50)
        => ReadOptionalAsync<ThreadPage?>("thread-history", null, async () => await SessionList.List(archived: true, skip: 0, take: take));

    private Task<string[]?> ReadRecentConversationsAsync()
        => ReadOptionalAsync<string[]?>("sessions-recent", null, async () =>
        {
            var page = await SessionList.List(archived: false, skip: 0, take: InoAppState.MaxRecentConversations);
            return [.. page.Entries.Select(static e => e.Id)];
        });

    private async Task OpenSessionAsync(string conversationId, string? specialistTitle = null)
    {
        if (Threads.IsLocalId(conversationId))
        {
            await TryOptionalAsync("session-open", () => SessionList.Open(conversationId));
            return;
        }

        if (AgentAppPolicy.TryAppIdOf(conversationId, out var appId))
        {
            var title = string.IsNullOrWhiteSpace(specialistTitle) ? appId : specialistTitle.Trim();
            await TryOptionalAsync("session-open", async () =>
            {
                await SessionList.Create(conversationId, title, ThreadTrustPosture.OwnerTrusted, ThreadKind.DirectAssistant);
                await SessionList.Open(conversationId);
            });
        }
    }

    private Task MarkReadAsync(string conversationId, long revision)
        => revision <= 0 || string.IsNullOrWhiteSpace(conversationId)
            ? Task.CompletedTask
            : TryOptionalAsync("thread-mark-read", () => SessionList.MarkRead(conversationId, revision));

    private Task RenameSessionAsync(string conversationId, string title)
        => Threads.IsLocalId(conversationId)
            ? TryOptionalAsync("session-rename", () => SessionList.Rename(conversationId, title))
            : Task.CompletedTask;

    private Task SetSessionModelAsync(string conversationId, string modelId)
        => Threads.IsLocalId(conversationId) || AgentAppPolicy.IsSpecialistConversationId(conversationId)
            ? TryOptionalAsync("session-model", () => SessionList.SetModel(conversationId, modelId))
            : Task.CompletedTask;

    private Task SetFavouriteAsync(string conversationId, bool favourite)
        => TryOptionalAsync("thread-favourite", () => SessionList.SetFavourite(conversationId, favourite));

    private Task SetPinnedAsync(string conversationId, bool pinned)
        => TryOptionalAsync("thread-pin", () => SessionList.SetPinned(conversationId, pinned));

    private Task SetFolderAsync(string conversationId, string? folder)
        => TryOptionalAsync("thread-folder", () => SessionList.SetFolder(conversationId, folder));

    private Task ArchiveSessionAsync(string conversationId)
        => TryOptionalAsync("thread-archive", () => SessionList.Archive(conversationId));

    private Task UnarchiveSessionAsync(string conversationId)
        => TryOptionalAsync("thread-unarchive", () => SessionList.Unarchive(conversationId));

    private async Task ClearTodaySessionsAsync()
    {
        var shelf = await ReadShelfAsync();
        if (shelf is null) { return; }
        var today = shelf.Entries
            .Where(static e => e.Kind == ThreadKind.DirectAssistant && !e.IsFavourite && !e.IsPinned && string.IsNullOrWhiteSpace(e.Folder))
            .ToArray();
        foreach (var entry in today)
        {
            await TryOptionalAsync("thread-clear-today", () => SessionList.Archive(entry.Id));
        }
    }

    private Task<NeuronId?> CreateSharedRoomAsync(string title, ThreadKind kind)
        => ReadOptionalAsync<NeuronId?>("create-shared-room", null, async () => await SessionList.CreateShared(title, kind));

    private Task RegisterSquadSessionAsync(string conversationId, string title)
        => TryOptionalAsync("squad-session-register", () =>
            SessionList.Create(conversationId, title, ThreadTrustPosture.OwnerTrusted, ThreadKind.Squad));

    private Task<Approval[]?> ReadApprovalsAsync()
        => ReadOptionalAsync<Approval[]?>("approvals", null, async () => [.. await ApprovalsNeuron.Pending()]);

    private async Task<string[]?> ReadGrantSummariesAsync()
    {
        var summaries = new List<string>();
        if (IdentityClient is { } identity && CurrentBrain.Value is { Length: > 0 } brainId)
        {
            var grantItems = await ReadOptionalAsync<string[]?>("grants", null, async () =>
            {
                var grants = await identity.ListGrants(brainId);
                return InoModel.SummarizeGrants(grants, CallerApps.Assistant);
            });
            if (grantItems is { Length: > 0 })
            {
                summaries.AddRange(grantItems);
            }
        }

        if (ExperienceStore is { } expStore)
        {
            var expItems = await ReadOptionalAsync<string[]?>("experiences-list", null, async () =>
            {
                var installed = await expStore.ListInstalled();
                return [.. installed.Select(static e => $"experience:{e.ExperienceId}")];
            });
            if (expItems is { Length: > 0 })
            {
                summaries.AddRange(expItems);
            }
        }

        return [.. summaries.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    // ── Model & Settings Runtime operations ──────────────────────────────────────────────────────

    private Task<UserSettingsState?> ReadSettingsAsync()
        => ReadOptionalAsync<UserSettingsState?>("settings-read", null, async () => await UserSettings.Read());

    private Task<UserSettingsState> ReadRequiredSettingsAsync() => UserSettings.Read();

    private async Task<bool> SetSmartAsync(bool on)
    {
        var updated = await UserSettings.SetVariable(InoModelSetup.SmartVariable, on ? "on" : "off");
        return InoModelSetup.IsSmart(updated);
    }

    private async Task<InoRuntimeView> ReadRuntimeViewAsync(UserSettingsState? settings = null)
    {
        var catalog = await ReadCatalogSnapshotAsync();
        var device = await ReadDeviceAsync();
        var voice = await InoModelSetup.ReadVoiceAsync(ModelCatalog, catalog?.Availability, Logger);
        var choices = catalog is { Cards.Length: > 0 }
            ? InoView.Choices(catalog.Cards, catalog.Availability, device).ToArray()
            : null;
        var localModels = InoModelSetup.InstalledLocalModels(device);
        var activeDownload = device?.Queue.FirstOrDefault(static q =>
            q.State is InstallState.Downloading or InstallState.Queued or InstallState.Verifying);
        var downloadNote = activeDownload is not null
            ? $"Preparing local model {activeDownload.Model.Value} ({activeDownload.State.ToString().ToLowerInvariant()}){(activeDownload.Percent > 0 ? $" · {(int)Math.Round(activeDownload.Percent)}%" : "")}. You can also paste a cloud API key below."
            : null;
        var resolved = settings is not null ? ResolveFromSnapshot(settings, catalog, device) : null;
        return new InoRuntimeView(choices, voice, localModels, downloadNote, resolved);
    }

    private async Task<InoResolvedModel> ResolveModelForSettingsAsync(UserSettingsState settings)
    {
        var personModel = settings.RoleOf(ModelRole.Chat)?.Value;
        if (!string.IsNullOrWhiteSpace(personModel))
        {
            return new InoResolvedModel(personModel, personModel);
        }

        var device = await ReadDeviceAsync();
        var snapshot = await ReadCatalogSnapshotAsync();
        return ResolveFromSnapshot(settings, snapshot, device);
    }

    private static InoResolvedModel ResolveFromSnapshot(UserSettingsState settings, InoCatalogSnapshot? snapshot, DeviceView? device)
    {
        var personModel = settings.RoleOf(ModelRole.Chat)?.Value;
        if (!string.IsNullOrWhiteSpace(personModel))
        {
            return new InoResolvedModel(personModel, personModel);
        }

        var preferredLocal = InoModelSetup.PreferredLocalModel(device);
        if (snapshot is not null)
        {
            if (snapshot.PickedChat is { Value.Length: > 0 } picked)
            {
                return new InoResolvedModel(picked.Value, picked.Value);
            }

            var fallbackDisplay = preferredLocal is { Length: > 0 } p ? p : KnownModels.Defaults.Device[ModelRole.Chat].Value;
            return new InoResolvedModel(null, fallbackDisplay);
        }

        var fallback = preferredLocal is { Length: > 0 } detected ? detected : KnownModels.Defaults.Device[ModelRole.Chat].Value;
        return new InoResolvedModel(fallback, fallback);
    }

    private async Task<bool> IsMissingLocalOllamaAsync()
    {
        var snapshot = await ReadCatalogSnapshotAsync();
        if (snapshot?.PickedChat is not { Value.Length: > 0 } picked) { return false; }

        var pickedCard = snapshot.Cards.FirstOrDefault(c => string.Equals(c.Id.Value, picked.Value, StringComparison.OrdinalIgnoreCase))
            ?? KnownModels.Find(picked.Value);
        if (pickedCard is not { Provider: AiProvider.Ollama }) { return false; }

        var readyIds = snapshot.Availability
            .Where(static a => a.Ready)
            .Select(static a => a.Model.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (snapshot.Cards.Any(c => c.Provider != AiProvider.Ollama && c.Can.HasFlag(Abilities.Tools) && readyIds.Contains(c.Id.Value)))
        {
            return false;
        }

        var device = await ReadDeviceAsync();
        if (device is not null)
        {
            var ollamaReachable = device.Runtimes.Any(static r => r.Id == RuntimeId.Ollama && r.Reachable);
            var hasInstalledOllama = device.Models.Any(static m =>
                m.Runtime == RuntimeId.Ollama && m.State is InstallState.Ready or InstallState.Loaded);
            return !(ollamaReachable && hasInstalledOllama);
        }

        return !readyIds.Contains(picked.Value);
    }

    private Task<bool> IsBudgetExceededAsync()
        => ReadOptionalAsync("compute", false, async () => (await Compute.Read()).BudgetExceeded);

    private Task RecordComputeTokensAsync(long tokens)
        => TryOptionalAsync("compute-record", () => Compute.Record("ino", tokens));

    private async Task<string> ApplyLocalModelAsync(string? requestedModel)
    {
        var device = await ReadDeviceAsync();
        var preferred = InoModelSetup.PreferredLocalModel(device);
        var model = !string.IsNullOrWhiteSpace(requestedModel)
            ? requestedModel.Trim()
            : preferred ?? KnownModels.Defaults.Device[ModelRole.Chat].Value;
        var modelId = KnownModels.Find(model)?.Id ?? new ModelId(model);
        await SetChatRoleAsync(modelId);
        return modelId.Value;
    }

    private async Task<InoChooseModelResult> ChooseModelAsync(string model, bool makeDefault, string? statusOverride = null)
    {
        var trimmed = model.Trim();
        var card = KnownModels.Find(trimmed);
        var modelId = card?.Id ?? new ModelId(trimmed);
        var label = card?.Name ?? modelId.Value;

        var deviceNeuron = GetThisDevice();
        if (deviceNeuron is not null && card is not { Where: not Where.Device })
        {
            var catalog = await ReadCatalogSnapshotAsync();
            var deviceView = await ReadDeviceAsync();
            var deviceModel = deviceView?.Models.FirstOrDefault(m => string.Equals(m.Card.Id.Value, modelId.Value, StringComparison.OrdinalIgnoreCase));
            var alreadyReady = deviceModel is { State: InstallState.Ready or InstallState.Loaded }
                || (deviceModel is null && catalog?.Availability.FirstOrDefault(a => string.Equals(a.Model.Value, modelId.Value, StringComparison.OrdinalIgnoreCase)) is { Ready: true })
                || (deviceModel is null && card is null);

            if (!alreadyReady)
            {
                if (deviceModel is { Fit: Fit.WontFit })
                {
                    return new InoChooseModelResult(Installed: true, SelectedModel: null, Status: $"{label} is too big for this device.", ClearError: false);
                }

                if (makeDefault)
                {
                    await deviceNeuron.Use(ModelRole.Chat, modelId);
                }
                else
                {
                    await deviceNeuron.Install(modelId);
                }

                return new InoChooseModelResult(Installed: true, SelectedModel: null, Status: $"Installing {label}…", ClearError: true);
            }
        }

        if (makeDefault)
        {
            await SetChatRoleAsync(modelId);
        }

        var status = statusOverride ?? (makeDefault ? $"Default Chat model set to {label}" : $"Switched conversation to {label}");
        return new InoChooseModelResult(Installed: false, SelectedModel: modelId.Value, Status: status, ClearError: false);
    }

    private async Task<InoSaveProviderResult> SaveProviderCredentialAsync(string? rawProvider, string credential)
    {
        var provider = !string.IsNullOrWhiteSpace(rawProvider)
            ? rawProvider.Trim().ToLowerInvariant()
            : InoModelSetup.InferProviderFromCredential(credential);
        try
        {
            await ModelCatalog.SaveProviderCredential(provider, credential);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (Logger is { } log) { InoLog.LogProviderSaveFailed(log, error, provider); }
            return new InoSaveProviderResult(Saved: false, SelectedModel: null, Provider: provider, Status: InoModel.Failed);
        }

        var defaultModel = InoModelSetup.DefaultModelForProvider(provider);
        await SetChatRoleAsync(defaultModel);
        return new InoSaveProviderResult(
            Saved: true,
            SelectedModel: defaultModel.Value,
            Provider: provider,
            Status: $"Saved {provider} credential · Ready on {defaultModel.Value}");
    }

    private async Task SetChatRoleAsync(ModelId model)
    {
        var persisted = false;
        await TryOptionalAsync("model-catalog-set-role", async () =>
        {
            await ModelCatalog.SetRole(ModelRole.Chat, model);
            persisted = true;
        });
        if (!persisted)
        {
            await TryOptionalAsync("settings-set-role", () => UserSettings.SetRole(ModelRole.Chat, model));
        }
    }

    private Task<InoCatalogSnapshot?> ReadCatalogSnapshotAsync()
        => ReadOptionalAsync<InoCatalogSnapshot?>("model-catalog", null, async () =>
        {
            var cards = await ModelCatalog.List(Abilities.Text);
            var availability = await ModelCatalog.Availability();
            ModelId? picked = null;
            try
            {
                var chosen = await ModelCatalog.Pick(ModelRole.Chat);
                if (!string.IsNullOrWhiteSpace(chosen.Value))
                {
                    picked = chosen;
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                LogOptional(error, "model-catalog-pick");
            }

            return new InoCatalogSnapshot(picked, cards, availability);
        });

    private Task<DeviceView?> ReadDeviceAsync()
        => ReadOptionalAsync<DeviceView?>("device-read", null, async () =>
        {
            var device = GetThisDevice();
            return device is null ? null : await device.Read();
        });

    // ── Specialists & Squads operations ──────────────────────────────────────────────────────────

    private Task<SpecialistAuthoringOutcome> CreateSpecialistAsync(InoCreateSpecialist request)
    {
        var draft = new SpecialistDraft(
            Title: request.Title,
            Handle: request.Handle,
            Instructions: request.Instructions,
            Description: request.Description,
            AllowedContracts: request.AllowedContracts,
            ToolSources: request.ToolSources,
            MemoryScope: request.MemoryScope,
            Starters: request.Starters,
            Settings: request.Settings,
            Connections: request.Connections);
        var prepared = SpecialistAuthoring.PrepareCreate(draft, brainId: CurrentBrain.Value);
        return CompleteAuthoringAsync(prepared, request.Settings, request.Connections);
    }

    private Task<SpecialistAuthoringOutcome> ImportSkillAsync(InoImportSkill request)
    {
        var prepared = SpecialistAuthoring.PrepareSkillImport(
            fileName: request.FileName,
            markdown: request.Content,
            handleOverride: request.Handle,
            allowedContractsOverride: request.AllowedContracts,
            toolSourcesOverride: request.ToolSources,
            memoryScopeOverride: request.MemoryScope,
            includeTregSlot: false,
            brainId: CurrentBrain.Value);
        return CompleteAuthoringAsync(prepared, settings: null, connections: null);
    }

    private async Task<SpecialistProfile?> ReadSpecialistProfileAsync(string conversationId)
    {
        if (!AgentAppPolicy.TryAppIdOf(conversationId, out var appId) || CurrentBrain.Value is not { Length: > 0 })
        {
            return null;
        }

        AppSnapshot? snapshot = null;
        await TryOptionalAsync("specialist-app-read", async () => snapshot = await AppOf(appId).Read());
        if (snapshot?.Manifest is not { Agent: not null } manifest)
        {
            return new SpecialistProfile(appId, null, null, null, []);
        }

        return new SpecialistProfile(
            AppId: appId,
            Title: string.IsNullOrWhiteSpace(manifest.Title) ? appId : manifest.Title.Trim(),
            Description: manifest.Description,
            Handle: manifest.Agent.Handle,
            Starters: manifest.Agent.Starters ?? []);
    }

    private async Task EnsureSpecialistSeatedAsync(string conversationId, string? effectiveModel)
    {
        if (!AgentAppPolicy.TryAppIdOf(conversationId, out var specialistAppId) || CurrentBrain.Value is not { Length: > 0 })
        {
            return;
        }

        AppSnapshot? snapshot = null;
        await TryOptionalAsync("specialist-app-read", async () => snapshot = await AppOf(specialistAppId).Read());
        if (snapshot?.Manifest is not { Agent: not null } manifest)
        {
            return;
        }

        var definition = AgentAppPolicy.Definition(manifest, snapshot.Connections, specialistAppId, CurrentBrain.Value);
        if (definition.Model is null && !string.IsNullOrWhiteSpace(effectiveModel))
        {
            definition = definition with { Model = new ModelSelection(effectiveModel.Trim()) };
        }

        var conversation = ConversationOf(conversationId);
        var agentId = AgentAppPolicy.AgentIdOf(specialistAppId);
        await TryOptionalAsync("specialist-conversation-configure", () =>
            conversation.Configure(ThreadTrustPosture.OwnerTrusted, ThreadKind.DirectAssistant, manifest.Title, agentId));
        await TryOptionalAsync("specialist-conversation-seat", () =>
            conversation.Seat(agentId, definition));
    }

    private async Task<Dictionary<string, AppManifest?>> ReadAppManifestsAsync(string[] appNames)
    {
        var result = new Dictionary<string, AppManifest?>(StringComparer.Ordinal);
        if (appNames.Length == 0 || CurrentBrain.Value is not { Length: > 0 })
        {
            return result;
        }

        foreach (var appName in appNames)
        {
            if (result.ContainsKey(appName)) { continue; }
            if (appName.StartsWith(InoThread.ExperienceSharePrefix, StringComparison.OrdinalIgnoreCase))
            {
                var expId = appName[InoThread.ExperienceSharePrefix.Length..];
                AppManifest? expManifest = null;
                if (ExperienceStore is { } expStore)
                {
                    await TryOptionalAsync("experience-installed", async () =>
                    {
                        if (await expStore.ReadInstalled(expId) is { } installed)
                        {
                            expManifest = installed.ToAppManifest();
                        }
                    });
                }
                result[appName] = expManifest;
                continue;
            }

            AppManifest? manifest = null;
            await TryOptionalAsync("app-manifest", async () => manifest = (await AppOf(appName).Read()).Manifest);
            result[appName] = manifest;
        }

        return result;
    }

    private async Task<SquadCreateOutcome> CreateAndSeatSquadAsync(SquadCreationPlan plan, UserSettingsState settings, string? effectiveModel)
    {
        var seatedDefinitions = new List<(string AgentId, AgentDefinition Definition)>(plan.SeatedAgentIds.Length);
        var seenResolvedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? resolvedLeadId = null;

        foreach (var token in plan.SeatedAgentIds)
        {
            var resolved = await ResolveSquadAgentAsync(token, settings, effectiveModel);
            if (resolved is null)
            {
                return new SquadCreateOutcome(
                    Succeeded: false,
                    ErrorCode: "unknown_specialist",
                    ErrorMessage: $"Could not resolve seated specialist '{token}'. Create the specialist first or use '@ino'.");
            }

            if (seenResolvedIds.Add(resolved.Value.AgentId))
            {
                seatedDefinitions.Add(resolved.Value);
            }

            if (string.Equals(token, plan.LeadAgentId, StringComparison.OrdinalIgnoreCase))
            {
                resolvedLeadId = resolved.Value.AgentId;
            }
        }

        if (seatedDefinitions.Count < 2)
        {
            return new SquadCreateOutcome(
                Succeeded: false,
                ErrorCode: "invalid_squad",
                ErrorMessage: "A Squad Room requires at least 2 distinct seated agents (duplicate aliases resolved to the same agent).");
        }

        resolvedLeadId ??= seatedDefinitions[0].AgentId;
        var conversationId = "squad-" + Guid.NewGuid().ToString("N")[..12];
        var conversation = ConversationOf(conversationId);

        await conversation.Configure(ThreadTrustPosture.OwnerTrusted, ThreadKind.Squad, plan.Title, resolvedLeadId);
        foreach (var (agentId, definition) in seatedDefinitions)
        {
            await conversation.Seat(agentId, definition);
        }

        return new SquadCreateOutcome(Succeeded: true, ConversationId: conversationId, Title: plan.Title);
    }

    private async Task<SquadTasksProjection> ReadTasksAndRunsAsync(string conversationId, bool isSquad, InoEngineerRunSummary[] fallbackRuns)
    {
        TaskRecord[]? records = null;
        try
        {
            records = await Tasks.List();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogOptional(error, "tasks-list");
            return new SquadTasksProjection([], fallbackRuns, HasTasksService: false);
        }

        var filtered = isSquad
            ? records.Where(r => string.IsNullOrWhiteSpace(r.ConversationId)
                || string.Equals(r.ConversationId, conversationId, StringComparison.Ordinal))
            : records;
        var projected = filtered
            .Where(static r => r.Status is TaskStatus.Queued or TaskStatus.InProgress or TaskStatus.NeedsYou or TaskStatus.Waiting or TaskStatus.Failed or TaskStatus.Completed)
            .OrderByDescending(static r => r.Status == TaskStatus.NeedsYou)
            .ThenByDescending(static r => r.UpdatedAt)
            .Take(16)
            .Select(static r =>
            {
                var artifact = r.Artifacts.LastOrDefault();
                var statusSlug = r.Status switch
                {
                    TaskStatus.NeedsYou => "needs-you",
                    TaskStatus.InProgress => "in-progress",
                    TaskStatus.Waiting => "waiting",
                    TaskStatus.Completed => "completed",
                    TaskStatus.Failed => "failed",
                    _ => "queued",
                };
                return new InoTaskSummary(
                    TaskId: r.TaskId,
                    Title: r.Title,
                    Status: statusSlug,
                    Summary: r.Summary,
                    FlowId: r.FlowId,
                    ArtifactUri: artifact?.Uri,
                    ArtifactLabel: artifact?.Label,
                    AskQuestion: r.PendingAsk?.Question,
                    AskOptions: r.PendingAsk?.Options ?? [],
                    AskRecommendedIndex: r.PendingAsk?.RecommendedIndex,
                    ConfirmationPlanId: r.ConfirmationPlanId);
            })
            .ToArray();

        return new SquadTasksProjection(projected, fallbackRuns, HasTasksService: true);
    }

    private Task<string?> CreateSquadTaskAsync(string conversationId, string title, string description, string tag)
        => ReadOptionalAsync<string?>("squad-task-create", null, async () =>
        {
            var created = await Tasks.Create(title: title, description: description, tag: tag, conversationId: conversationId);
            return created.TaskId;
        });

    private Task TransitionTaskAsync(string taskId, TaskStatus status)
        => TryOptionalAsync("squad-kanban-transition", () => Tasks.Transition(taskId, status));

    private async Task ToggleTaskCheckAsync(string taskId, bool isOn)
    {
        var existing = await ReadOptionalAsync<TaskRecord?>("squad-check-read", null, () => Tasks.Read(taskId));
        if (existing is null) { return; }
        TaskStatus? desired = isOn
            ? (existing.Status != TaskStatus.Completed ? TaskStatus.Completed : null)
            : (existing.Status == TaskStatus.Completed ? TaskStatus.InProgress : null);
        if (desired is { } nextStatus)
        {
            await TryOptionalAsync("squad-check-transition", () => Tasks.Transition(taskId, nextStatus));
        }
    }

    private async Task<SpecialistAuthoringOutcome> CompleteAuthoringAsync(
        SpecialistAuthoringResult prepared,
        Dictionary<string, string>? settings,
        Dictionary<string, string>? connections)
    {
        if (!prepared.Succeeded || string.IsNullOrWhiteSpace(prepared.AppId) || prepared.Manifest is null)
        {
            return new SpecialistAuthoringOutcome(
                Succeeded: false,
                ErrorCode: "invalid_specialist",
                ErrorMessage: prepared.Error ?? "Could not validate specialist configuration.");
        }

        try
        {
            await SpecialistAuthoring.CreateAndConfigureAsync(
                prepared.AppId,
                prepared.Manifest,
                AppOf,
                settings,
                connections);
        }
        catch (Exception refused) when (refused is RuleViolationException or InvalidDataException)
        {
            return new SpecialistAuthoringOutcome(
                Succeeded: false,
                ErrorCode: "invalid_specialist",
                ErrorMessage: refused.Message);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogOptional(error, "specialist-create");
            return new SpecialistAuthoringOutcome(
                Succeeded: false,
                ErrorCode: "specialist_create_failed",
                ErrorMessage: error.Message);
        }

        return new SpecialistAuthoringOutcome(
            Succeeded: true,
            ConversationId: AgentAppPolicy.ConversationOf(prepared.AppId).Value,
            Title: prepared.Title);
    }

    private async Task<(string AgentId, AgentDefinition Definition)?> ResolveSquadAgentAsync(
        string token, UserSettingsState settings, string? effectiveModel)
    {
        if (string.Equals(token, InoSquads.DefaultLeadAgentId, StringComparison.OrdinalIgnoreCase))
        {
            var effectiveSettings = string.IsNullOrWhiteSpace(effectiveModel) ? settings : settings with { DefaultModel = effectiveModel.Trim() };
            return (InoSquads.DefaultLeadAgentId, InoAgentDefinition.For(effectiveSettings) with { Handle = "@ino" });
        }

        var candidateAppId = token.StartsWith(AgentAppPolicy.ConversationPrefix, StringComparison.OrdinalIgnoreCase)
            ? token[AgentAppPolicy.ConversationPrefix.Length..]
            : token;
        AppSnapshot? matchedSnapshot = null;
        string? matchedAppId = null;

        if (CurrentBrain.Value is { Length: > 0 })
        {
            await TryOptionalAsync("squad-specialist-read", async () => matchedSnapshot = await AppOf(candidateAppId).Read());
            if (matchedSnapshot?.Manifest?.Agent is not null) { matchedAppId = candidateAppId; }
            else { matchedSnapshot = null; }
        }

        if (matchedSnapshot is null && CurrentBrain.Value is { Length: > 0 })
        {
            var tiles = await ReadOptionalAsync<AppTile[]>("installed-apps", [], InstalledApps.List);
            foreach (var tile in tiles)
            {
                if (!string.Equals(tile.Kind, "agent", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(tile.Id)) { continue; }
                AppSnapshot? appSnap = null;
                await TryOptionalAsync("squad-specialist-scan", async () => appSnap = await AppOf(tile.Id).Read());
                if (appSnap?.Manifest?.Agent is { } agent
                    && (string.Equals(tile.Id, candidateAppId, StringComparison.OrdinalIgnoreCase)
                        || (!string.IsNullOrWhiteSpace(agent.Handle) && string.Equals(agent.Handle.TrimStart('@'), candidateAppId, StringComparison.OrdinalIgnoreCase))))
                {
                    matchedSnapshot = appSnap;
                    matchedAppId = tile.Id;
                    break;
                }
            }
        }

        if (matchedSnapshot?.Manifest is not { Agent: not null } manifest || string.IsNullOrWhiteSpace(matchedAppId))
        {
            return null;
        }

        var definition = AgentAppPolicy.Definition(manifest, matchedSnapshot.Connections, matchedAppId, CurrentBrain.Value);
        if (definition.Model is null && !string.IsNullOrWhiteSpace(effectiveModel))
        {
            definition = definition with { Model = new ModelSelection(effectiveModel.Trim()) };
        }
        return (AgentAppPolicy.AgentIdOf(matchedAppId), definition);
    }

    // ── Workspace tools operations ───────────────────────────────────────────────────────────────

    private async Task<InoQueryDbOutcome> QueryDbAsync(string sql)
    {
        InoToolResult result;
        try
        {
            result = await Data.Query(sql);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (Logger is { } log) { InoLog.LogDatabaseFailed(log, error, "query-db"); }
            return new InoQueryDbOutcome(false, ErrorMessage: error.Message);
        }

        if (!result.Ok || result.Card is not { } table) { return new InoQueryDbOutcome(false, ErrorMessage: result.Text); }

        await TryOptionalAsync("memory", () =>
            Memory.CaptureEpisode("ino.query", $"SQL: {sql} | Rows: {table.Rows?.Length ?? 0} | Chart: {table.Title}", importance: 6));

        return new InoQueryDbOutcome(true, table);
    }

    private Task<bool> IsStoppedByOwnerAsync()
        => ReadOptionalAsync("security-posture", false, async () =>
            (await Posture.Read()).Entries.Any(SecurityPosture.IsOwnerStop));

    private async Task<string> MakeWorkspaceAsync(string sentence, string defaultTarget)
    {
        var target = defaultTarget;
        await TryOptionalAsync("memory", () =>
            Memory.CaptureEpisode("ino.make", $"Target: {target} | Sentence: {sentence}", importance: 6));
        return target;
    }
}
