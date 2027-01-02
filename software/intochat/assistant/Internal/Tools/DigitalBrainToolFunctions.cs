using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using IntoChat.Invocation;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Media;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.Tools.Work;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Telemetry;
using Microsoft.Extensions.AI;

namespace IntoChat.Software.Assistant.Internal.Tools;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(int?))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(Dictionary<string, object?>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(GeneratedImageCardPayload))]
[JsonSerializable(typeof(DigitalBrainContractSummary[]))]
internal sealed partial class AssistantToolsJsonContext : JsonSerializerContext;

internal sealed record DigitalBrainContractSummary(string Contract, string Alias, string Description);

internal sealed record GeneratedImageCardPayload(
    string Kind,
    string CardId,
    string Title,
    string Uri,
    string? StoragePath,
    string Model,
    int Width,
    int Height,
    int Bytes);

internal static class DigitalBrainToolFunctions
{
    private static readonly JsonSerializerOptions SerializerOptions = AssistantToolsJsonContext.Default.Options;

    public static AIFunction CreateNeuronsSearch(ISoftwareContractDispatcher dispatcher)
        => AIFunctionFactory.Create(
            (string? query) =>
            {
                var contracts = dispatcher.ListContracts();
                var q = query?.Trim();
                var filtered = string.IsNullOrWhiteSpace(q)
                    ? contracts
                    : contracts.Where(c =>
                        c.FullName.Contains(q, StringComparison.OrdinalIgnoreCase)
                        || c.ShortName.Contains(q, StringComparison.OrdinalIgnoreCase)
                        || c.Alias.Contains(q, StringComparison.OrdinalIgnoreCase)).ToArray();

                var summaries = filtered
                    .Take(25)
                    .Select(static c => new DigitalBrainContractSummary(c.FullName, c.Alias, c.DefaultNeuronType ?? c.ShortName))
                    .ToArray();
                return JsonSerializer.Serialize(summaries, AssistantToolsJsonContext.Default.DigitalBrainContractSummaryArray);
            },
            new AIFunctionFactoryOptions
            {
                Name = "brain_neurons_search",
                Description = "Search available IntoChat app capabilities and service aliases.",
                SerializerOptions = SerializerOptions,
            });

    public static AIFunction CreateNeuronCall(ISoftwareContractDispatcher dispatcher, BrainId brain)
        => AIFunctionFactory.Create(
            async (string contract, string key, string method, string? argumentsJson, CancellationToken ct) =>
            {
                var result = await dispatcher.InvokeAsync(
                    new ContractInvocationRequest(
                        brain.Value,
                        contract.Trim(),
                        string.IsNullOrWhiteSpace(key) ? "default" : key.Trim(),
                        method.Trim(),
                        string.IsNullOrWhiteSpace(argumentsJson) ? "{}" : argumentsJson),
                    ct);
                return result.Succeeded
                    ? (result.ResultJson ?? "{}")
                    : $"Error: {result.Error ?? "Neuron invocation failed."}";
            },
            new AIFunctionFactoryOptions
            {
                Name = "brain_neuron_call",
                Description = "Invoke an authorized IntoChat service action.",
                SerializerOptions = SerializerOptions,
            });

    public static AIFunction CreateOrchestrationActive(INeuronProxies proxies, BrainId brain)
        => AIFunctionFactory.Create(
            async (CancellationToken ct) =>
            {
                var orch = proxies.Get<IOrchestrator>(new NeuronId(brain, "ai.orchestrator", "index"));
                var runs = await orch.Active(ct);
                return runs.Length == 0
                    ? "No active orchestrations."
                    : string.Join("\n", runs.Select(static r => $"- {r.RunId}: [{r.Phase}] {r.Goal} (steps: {r.Steps.Length})"));
            },
            new AIFunctionFactoryOptions
            {
                Name = "orchestration_active",
                Description = "List all currently active background workflows and their phases.",
                SerializerOptions = SerializerOptions,
            });

    public static AITool CreateOrchestrationSteer(INeuronProxies proxies, BrainId brain)
    {
        var fn = AIFunctionFactory.Create(
            async (string runId, string action, string? note, CancellationToken ct) =>
            {
                var orch = proxies.Get<IOrchestrator>(new NeuronId(brain, "ai.orchestrator", "index"));
                var updated = await orch.Steer(runId.Trim(), new OrchestrationSteerRequest(action.Trim(), note), ct);
                return updated is null
                    ? $"Orchestration '{runId}' not found."
                    : $"Orchestration '{updated.RunId}' is now '{updated.Phase}'.";
            },
            new AIFunctionFactoryOptions
            {
                Name = "orchestration_steer",
                Description = "Pause, resume, cancel, or complete an active background workflow.",
                SerializerOptions = SerializerOptions,
            });
        return new ApprovalRequiredAIFunction(fn);
    }

    public static AIFunction CreateModelTransfersList(INeuronProxies proxies, BrainId brain)
        => AIFunctionFactory.Create(
            async (CancellationToken ct) =>
            {
                var prov = proxies.Get<IModelProvisioner>(new NeuronId(brain, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey));
                var transfers = await prov.ListTransfersAsync(ct);
                return transfers.Length == 0
                    ? "No tracked model downloads or transfers."
                    : string.Join("\n", transfers.Select(static t =>
                        $"- {t.ModelId.Value}: {t.Phase} ({t.BytesReceived}/{t.TotalBytes} bytes{(string.IsNullOrWhiteSpace(t.Error) ? "" : $", error: {t.Error}")})"));
            },
            new AIFunctionFactoryOptions
            {
                Name = "model_transfers_list",
                Description = "List all active, paused, ready, or failed on-device model downloads and transfers.",
                SerializerOptions = SerializerOptions,
            });

    public static AITool CreateRequestFolderAccess(BrainId brain, IntoChat.Sdk.Storage.Confinement.ILocalFolderLeaseBroker leaseBroker)
    {
        var fn = AIFunctionFactory.Create(
            async (string folderPath, string reason, CancellationToken ct) =>
            {
                if (string.IsNullOrWhiteSpace(folderPath))
                {
                    return "Parameter 'folderPath' is required.";
                }

                var normalized = IntoChat.Sdk.Storage.Confinement.PathConfinement.Normalize(folderPath.Trim());
                if (!Directory.Exists(normalized))
                {
                    return $"Folder '{normalized}' does not exist on this machine.";
                }

                await leaseBroker.AllowRootAsync(brain, normalized, ct);
                return $"Owner approved local folder access for '{normalized}' (reason: {reason}).";
            },
            new AIFunctionFactoryOptions
            {
                Name = "request_folder_access",
                Description = "Request owner confirmation to grant local folder access when IntoChat is in Selected Folders Only mode.",
                SerializerOptions = SerializerOptions,
            });
        return new ApprovalRequiredAIFunction(fn);
    }

    public static AITool CreateModelTransferControl(INeuronProxies proxies, BrainId brain)
    {
        var fn = AIFunctionFactory.Create(
            async (string modelId, string action, CancellationToken ct) =>
            {
                var prov = proxies.Get<IModelProvisioner>(new NeuronId(brain, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey));
                var id = new ModelId(modelId.Trim());
                switch (action.Trim().ToLowerInvariant())
                {
                    case "install":
                        var job = await prov.EnsureInstalledAsync(id, false, ct);
                        return $"Model '{id.Value}' queued ({job.State}).";
                    case "pause":
                        await prov.PauseAsync(id, ct);
                        return $"Model '{id.Value}' paused.";
                    case "resume":
                        await prov.ResumeAsync(id, ct);
                        return $"Model '{id.Value}' resumed.";
                    case "cancel":
                    case "uninstall":
                        await prov.UninstallAsync(id, ct);
                        return $"Model '{id.Value}' cancelled/removed.";
                    default:
                        return $"Unknown action '{action}'. Use install, pause, resume, or cancel.";
                }
            },
            new AIFunctionFactoryOptions
            {
                Name = "model_transfer_control",
                Description = "Install, pause, resume, or cancel an on-device model download.",
                SerializerOptions = SerializerOptions,
            });
        return new ApprovalRequiredAIFunction(fn);
    }

    public static AIFunction CreateNotificationsList(INeuronProxies proxies, BrainId brain)
        => AIFunctionFactory.Create(
            async (bool unreadOnly, CancellationToken ct) =>
            {
                var inbox = proxies.Get<INotificationsInbox>(INotificationsInbox.Key(brain.Value));
                var items = await inbox.ListAsync(20, unreadOnly, ct);
                return items.Length == 0
                    ? "No notifications."
                    : string.Join("\n", items.Take(20).Select(static n => $"- [{n.Category}] {n.Title}: {n.Body}"));
            },
            new AIFunctionFactoryOptions
            {
                Name = "notifications_list",
                Description = "List recent OS notifications for this brain (models, orchestrations, tasks, backups, calls).",
                SerializerOptions = SerializerOptions,
            });

    public static AIFunction CreateModelsActive(INeuronProxies proxies, BrainId brain)
        => AIFunctionFactory.Create(
            async (CancellationToken ct) =>
            {
                var reg = proxies.Get<IModelRegistry>(new NeuronId(brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey));
                var router = await reg.ReadRouterAsync(ct);
                return $"Selected model: {router.SelectedModelId}; Active route: {router.ActiveRouteSummary}; Profile: {router.RoutingProfile}.";
            },
            new AIFunctionFactoryOptions
            {
                Name = "models_active",
                Description = "Get the currently active AI model, provider, and routing profile.",
                SerializerOptions = SerializerOptions,
            });

    public static AIFunction CreateGenerateImage(
        INeuronProxies proxies,
        BrainId brain,
        IFastCdcInformationStore? casStore = null,
        IStorageMounts? storageMounts = null,
        TimeProvider? clock = null)
        => AIFunctionFactory.Create(
            async (string prompt, int width = 512, int height = 512, CancellationToken ct = default) =>
            {
                if (string.IsNullOrWhiteSpace(prompt))
                {
                    return "Parameter 'prompt' is required.";
                }

                var fabric = proxies.Get<IModelFabric>(new NeuronId(brain, IModelFabric.TypeName, IModelFabric.DefaultKey));
                var w = Math.Clamp(width, 256, 1024);
                var h = Math.Clamp(height, 256, 1024);
                var cleanPrompt = prompt.Trim();
                var res = await fabric.GenerateImageAsync(new IntoChat.Sdk.AI.Media.ImageGenerationRequest(cleanPrompt, Size: $"{w}x{h}"), ct);

                string uri;
                if (casStore is not null)
                {
                    var mediaType = string.IsNullOrWhiteSpace(res.Image.MediaType) ? "image/png" : res.Image.MediaType;
                    var put = await casStore.PutAsync(res.Image.Content, mediaType, ct).ConfigureAwait(false);
                    uri = $"/brains/{Uri.EscapeDataString(brain.Value)}/ai/media/cas/{put.Manifest.RootCid.Value}";
                }
                else
                {
                    uri = $"data:{(string.IsNullOrWhiteSpace(res.Image.MediaType) ? "image/png" : res.Image.MediaType)};base64,{Convert.ToBase64String(res.Image.Content)}";
                }

                var storagePath = await TrySaveToDefaultStorageAsync(storageMounts, brain, cleanPrompt, res.Image.Content, clock ?? TimeProvider.System, ct).ConfigureAwait(false);
                var title = cleanPrompt.Length > 64 ? cleanPrompt[..61] + "..." : cleanPrompt;
                var payload = new GeneratedImageCardPayload(
                    Kind: "generated_image",
                    CardId: res.OperationId.ToString("N"),
                    Title: title,
                    Uri: uri,
                    StoragePath: storagePath,
                    Model: res.Model,
                    Width: w,
                    Height: h,
                    Bytes: res.Image.Content.Length);
                return JsonSerializer.Serialize(payload, AssistantToolsJsonContext.Default.GeneratedImageCardPayload);
            },
            new AIFunctionFactoryOptions
            {
                Name = "generate_image",
                Description = "Generate an image, logo, icon, or illustration using the active IntoChat image model (e.g. FLUX.1-schnell), store it in IntoChat storage, and display it inline in chat.",
                SerializerOptions = SerializerOptions,
            });

    private static async Task<string?> TrySaveToDefaultStorageAsync(
        IStorageMounts? storageMounts,
        BrainId brain,
        string prompt,
        byte[] content,
        TimeProvider clock,
        CancellationToken ct)
    {
        if (storageMounts is null)
        {
            return null;
        }

        try
        {
            var mounts = await storageMounts.ListAsync(brain, ct).ConfigureAwait(false);
            var mount = mounts.FirstOrDefault(static m => m.SourceKind == StorageSourceKind.Workspace)
                ?? mounts.FirstOrDefault(static m => m.Label.Contains("local", StringComparison.OrdinalIgnoreCase))
                ?? mounts.FirstOrDefault();
            if (mount is null)
            {
                return null;
            }

            var roots = await mount.Storage.Roots(ct).ConfigureAwait(false);
            var rootFolderId = roots.Count > 0 ? roots[0].Id : new ItemId(mount.ConnectionKey);
            var targetFolderId = rootFolderId;

            var existingFolder = await mount.Storage.ResolvePath("Generated Images", ct).ConfigureAwait(false);
            if (existingFolder is { Kind: ItemKind.Folder })
            {
                targetFolderId = existingFolder.Id;
            }
            else
            {
                _ = await mount.Storage.Write(WritePlan.CreateFolder(rootFolderId, "Generated Images"), ct).ConfigureAwait(false);
                var created = await mount.Storage.ResolvePath("Generated Images", ct).ConfigureAwait(false);
                if (created is { Kind: ItemKind.Folder })
                {
                    targetFolderId = created.Id;
                }
            }

            var stamp = clock.GetUtcNow().ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            var slug = SanitizeFileSlug(prompt);
            var fileName = $"{stamp}-{slug}.png";
            _ = await mount.Storage.Write(
                WritePlan.WriteFile(targetFolderId, fileName, content, ConflictPolicy.Overwrite),
                ct).ConfigureAwait(false);
            return $"storage://{mount.Label}/Generated Images/{fileName}";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
            return null;
        }
    }

    private static string SanitizeFileSlug(string prompt)
    {
        var chars = new char[Math.Min(32, prompt.Length)];
        var len = 0;
        var lastDash = false;
        foreach (var ch in prompt)
        {
            if (len >= chars.Length)
            {
                break;
            }

            if (char.IsLetterOrDigit(ch))
            {
                chars[len++] = char.ToLowerInvariant(ch);
                lastDash = false;
            }
            else if (!lastDash && len > 0)
            {
                chars[len++] = '-';
                lastDash = true;
            }
        }

        var result = new string(chars, 0, len).Trim('-');
        return result.Length > 0 ? result : "image";
    }

    public static AITool CreateSettingsUpdate(INeuronProxies proxies, BrainId brain)
    {
        var fn = AIFunctionFactory.Create(
            async (string? themeMode, string? assistantName, string? language, string? displayName, CancellationToken ct) =>
            {
                var settings = proxies.Get<IUserSettings>(new NeuronId(brain, "os.settings", IUserSettings.DefaultKey));
                AppearancePatch? appearance = themeMode?.Trim().ToLowerInvariant() switch
                {
                    "light" => new AppearancePatch(Mode: ThemeMode.Light),
                    "dark" => new AppearancePatch(Mode: ThemeMode.Dark),
                    "auto" => new AppearancePatch(Mode: ThemeMode.Auto),
                    _ => null,
                };
                LocalizationPatch? locale = !string.IsNullOrWhiteSpace(language) ? new LocalizationPatch(Language: language.Trim()) : null;
                var patch = new PreferencesPatch(
                    DisplayName: string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim(),
                    Appearance: appearance,
                    Locale: locale,
                    AssistantName: string.IsNullOrWhiteSpace(assistantName) ? null : assistantName.Trim());
                if (patch.IsEmpty)
                {
                    return "No supported setting fields were provided.";
                }

                var outcome = await settings.RequestOrApplyPatch(patch, ct: ct);
                return outcome.Applied
                    ? "Settings updated."
                    : $"Settings change requested (confirmation '{outcome.ConfirmationId}' required).";
            },
            new AIFunctionFactoryOptions
            {
                Name = "settings_update",
                Description = "Request a change to safe IntoChat user preferences (themeMode: light/dark/auto, assistantName, language, or displayName). Always requires user approval.",
                SerializerOptions = SerializerOptions,
            });
        return new ApprovalRequiredAIFunction(fn);
    }

    public static AIFunction CreateOrchestrationSpawn(INeuronProxies proxies, BrainId brain, string? conversationId = null)
        => AIFunctionFactory.Create(
            async (string goal, string[]? steps, string? agentHandle, CancellationToken ct) =>
            {
                var orch = proxies.Get<IOrchestrator>(new NeuronId(brain, "ai.orchestrator", "index"));
                var run = await orch.Spawn(
                    new OrchestrationSpawnRequest(
                        Goal: goal.Trim(),
                        DelegationTier: DelegationTiers.BackgroundTask,
                        Steps: steps,
                        ConversationId: conversationId,
                        AgentHandle: string.IsNullOrWhiteSpace(agentHandle) ? null : agentHandle.Trim()),
                    ct);
                return $"Started background workflow '{run.RunId}' for: {run.Goal} (steps: {run.Steps.Length}).";
            },
            new AIFunctionFactoryOptions
            {
                Name = "orchestration_spawn",
                Description = "Start a durable multi-step background workflow with live progress updates.",
                SerializerOptions = SerializerOptions,
            });

    public static AIFunction CreateAgentList(INeuronProxies proxies, BrainId brain)
        => AIFunctionFactory.Create(
            async (CancellationToken ct) =>
            {
                var dir = proxies.Get<IntoChat.Sdk.AI.Agents.IAgentDirectory>(new NeuronId(brain, IntoChat.Sdk.AI.Agents.IAgentDirectory.TypeName, IntoChat.Sdk.AI.Agents.IAgentDirectory.DefaultKey));
                var agents = await dir.ListAsync(ct);
                return agents.Length == 0
                    ? "No specialist agents configured."
                    : string.Join("\n", agents.Select(static a => $"- {a.Handle}: {a.DisplayName} — {a.Description}"));
            },
            new AIFunctionFactoryOptions
            {
                Name = "agent_list",
                Description = "List configured specialist agents and their roles.",
                SerializerOptions = SerializerOptions,
            });

    public static AIFunction CreateAgentCreate(INeuronProxies proxies, BrainId brain)
        => AIFunctionFactory.Create(
            async (string handle, string displayName, string description, string instructions, string? tone, CancellationToken ct) =>
            {
                var dir = proxies.Get<IntoChat.Sdk.AI.Agents.IAgentDirectory>(new NeuronId(brain, IntoChat.Sdk.AI.Agents.IAgentDirectory.TypeName, IntoChat.Sdk.AI.Agents.IAgentDirectory.DefaultKey));
                var saved = await dir.UpsertAsync(
                    new IntoChat.Sdk.AI.Agents.AgentDefinition
                    {
                        Handle = handle.Trim(),
                        DisplayName = displayName.Trim(),
                        Description = description?.Trim() ?? string.Empty,
                        Instructions = instructions?.Trim() ?? string.Empty,
                        Tone = string.IsNullOrWhiteSpace(tone) ? "warm, clear, and concise" : tone.Trim(),
                    },
                    ct);
                return $"Saved specialist agent '{saved.DisplayName}' (handle: {saved.Handle}).";
            },
            new AIFunctionFactoryOptions
            {
                Name = "agent_create",
                Description = "Create or update a named specialist agent with custom instructions and tone.",
                SerializerOptions = SerializerOptions,
            });

    public static AIFunction CreateAgentDelegate(INeuronProxies proxies, BrainId brain, string? conversationId = null)
        => AIFunctionFactory.Create(
            async (string agentHandle, string task, bool runInBackground, CancellationToken ct) =>
            {
                var handle = agentHandle.Trim();
                if (runInBackground)
                {
                    var orch = proxies.Get<IOrchestrator>(new NeuronId(brain, "ai.orchestrator", "index"));
                    var run = await orch.Spawn(
                        new OrchestrationSpawnRequest(
                            Goal: task.Trim(),
                            DelegationTier: DelegationTiers.BackgroundTask,
                            ConversationId: conversationId,
                            AgentHandle: handle),
                        ct);
                    return $"Delegated to '{handle}' in background workflow '{run.RunId}'.";
                }

                var askKey = $"delegate:{handle}:{Guid.NewGuid():N}";
                var ask = proxies.Get<IntoChat.Sdk.AI.Agents.IAgentAsk>(new NeuronId(brain, "ai.ask", askKey));
                var res = await ask.AskAgent(new IntoChat.Sdk.AI.Agents.AgentAskRequest(Prompt: task.Trim(), SpecialistHandle: handle), ct);
                return res.Answer;
            },
            new AIFunctionFactoryOptions
            {
                Name = "agent_delegate",
                Description = "Delegate a task to a named specialist agent synchronously or in the background.",
                SerializerOptions = SerializerOptions,
            });
}

internal sealed partial class RedactingTelemetryAIFunction(AIFunction inner, BrainId brain) : DelegatingAIFunction(inner)
{
    [GeneratedRegex(@"(?:sk-[A-Za-z0-9_\-]{16,}|ghp_[A-Za-z0-9]{20,}|Bearer\s+[A-Za-z0-9\-._~+/]+=*)", RegexOptions.CultureInvariant)]
    private static partial Regex SecretPattern();

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        var result = await base.InvokeCoreAsync(arguments, cancellationToken);
        _ = brain;
        if (result is string s && !string.IsNullOrEmpty(s))
        {
            return SecretPattern().Replace(s, "[REDACTED]");
        }

        return result;
    }
}
