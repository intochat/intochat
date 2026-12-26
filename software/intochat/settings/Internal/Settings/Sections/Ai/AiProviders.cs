using System.Globalization;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.Cloud.Devices;
using IntoChat.Sdk.Cloud.Devices.Enrollment;
using IntoChat.Sdk.Cloud.Devices.Routing;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Ai;

internal static class SettingsProviderProjection
{
    public static readonly AiProvider[] DisplayedProviders =
        [.. ProviderTable.All.Where(static p => p.Id != AiProvider.SherpaOnnx && p.Id != AiProvider.AzureFoundry).Select(static p => p.Id)];

    public static readonly AiProvider[] CloudDisplayedProviders =
        ProviderTable.ProvidersIn(ModelSection.Agent, ModelSection.Cloud);

    public static SettingsRoleRow[] BuildRoleRows(
        IReadOnlyList<ModelCard> cards, IReadOnlyDictionary<string, ModelAvailability> availability, RoleMap roleMap, string? personModel)
    {
        var allRoles = Enum.GetValues<ModelRole>();
        var rows = new SettingsRoleRow[allRoles.Length];
        for (var i = 0; i < allRoles.Length; i++)
        {
            rows[i] = BuildRoleRow(allRoles[i], cards, availability, roleMap, personModel);
        }

        return rows;
    }

    private static SettingsRoleRow BuildRoleRow(
        ModelRole role, IReadOnlyList<ModelCard> cards, IReadOnlyDictionary<string, ModelAvailability> availability, RoleMap roleMap, string? personModel)
    {
        var needed = RoleNeeds.Of(role);
        var deduped = new Dictionary<string, SettingsModelChoice>(StringComparer.OrdinalIgnoreCase);
        foreach (var card in cards.Where(c => (c.Can & needed) == needed))
        {
            var id = card.Id.Value;
            var available = availability.TryGetValue(id, out var avail) && avail.Ready;
            var choice = new SettingsModelChoice(id, card.Name, available, available ? null : avail?.Reason);
            if (!deduped.TryGetValue(id, out var existing) || (!existing.Available && choice.Available)) { deduped[id] = choice; }
        }

        return new SettingsRoleRow(role, PickSelectedRoleModel(role, roleMap, availability, personModel), [.. deduped.Values]);
    }

    private static string? PickSelectedRoleModel(ModelRole role, RoleMap roleMap, IReadOnlyDictionary<string, ModelAvailability> availability, string? personModel)
    {
        var hasDevice = roleMap.Device.TryGetValue(role, out var deviceId);
        var hasCloud = roleMap.Cloud.TryGetValue(role, out var cloudId);
        if (hasDevice && availability.TryGetValue(deviceId.Value, out var dAvail) && dAvail.Ready) { return deviceId.Value; }
        if (hasCloud && availability.TryGetValue(cloudId.Value, out var cAvail) && cAvail.Ready) { return cloudId.Value; }
        if (role == ModelRole.Chat && !string.IsNullOrWhiteSpace(personModel)) { return personModel.Trim(); }
        return hasDevice ? deviceId.Value : hasCloud ? cloudId.Value : null;
    }

    public static SettingsRoleRow[] DefaultRoles(ModelsBillingSettingsState state)
        => [.. Enum.GetValues<ModelRole>().Select(r => DefaultRoleRow(r, state))];

    public static SettingsRoleRow DefaultRoleRow(ModelRole role, ModelsBillingSettingsState state)
    {
        var needed = RoleNeeds.Of(role);
        var choices = KnownModels.All.Where(c => (c.Can & needed) == needed && (!state.IsCloudTopology || c.Where != Where.Device))
            .Select(static c => new SettingsModelChoice(c.Id.Value, c.Name)).ToArray();
        var selected = role == ModelRole.Chat && !string.IsNullOrWhiteSpace(state.DefaultModel)
            ? state.DefaultModel
            : !state.IsCloudTopology && KnownModels.Defaults.Device.TryGetValue(role, out var deviceId) ? deviceId.Value
            : KnownModels.Defaults.Cloud.TryGetValue(role, out var cloudId) ? cloudId.Value : null;
        return new SettingsRoleRow(role, selected, choices);
    }

    public static SettingsProviderRow[] BuildProviderRows(
        IReadOnlyList<ModelCard> cards, IReadOnlyDictionary<string, ModelAvailability> availability, DeviceView? deviceView, string localEndpoint, bool isCloudTopology = false)
        => BuildProviderRowsCore(deviceView, localEndpoint,
            cards.Count(c => c.Provider == AiProvider.Ollama && availability.TryGetValue(c.Id.Value, out var a) && a.Ready),
            provider => cards.Any(c => c.Provider == provider && availability.TryGetValue(c.Id.Value, out var a) && a.Ready),
            isCloudTopology);

    public static SettingsProviderRow[] DefaultProviders(ModelsBillingSettingsState state)
        => BuildProviderRowsCore(state.Device, state.LocalOllamaEndpoint, 0, provider => provider switch
        {
            AiProvider.OpenAI => HasVaultEntry(state, "OPENAI_API_KEY"),
            AiProvider.Anthropic => HasVaultEntry(state, "ANTHROPIC_API_KEY"),
            AiProvider.Google => HasVaultEntry(state, "GOOGLE_API_KEY"),
            AiProvider.OpenRouter => HasVaultEntry(state, "OPENROUTER_API_KEY"),
            AiProvider.XAI => HasVaultEntry(state, "XAI_API_KEY"),
            AiProvider.GeminiCli => !state.IsCloudTopology && IsCliOnPath("gemini"),
            AiProvider.Antigravity => !state.IsCloudTopology && IsCliOnPath("agy"),
            AiProvider.ClaudeCli => !state.IsCloudTopology && IsCliOnPath("claude"),
            AiProvider.CodexCli => !state.IsCloudTopology && IsCliOnPath("codex"),
            _ => false,
        }, state.IsCloudTopology);

    private static SettingsProviderRow[] BuildProviderRowsCore(
        DeviceView? deviceView, string localEndpoint, int readyLocalOllamaCount, Func<AiProvider, bool> isCloudProviderReady, bool isCloudTopology = false)
    {
        var providerList = isCloudTopology ? CloudDisplayedProviders : DisplayedProviders;
        var rows = new List<SettingsProviderRow>(providerList.Length + (deviceView?.Runtimes.Length ?? 0));
        foreach (var provider in providerList)
        {
            var visual = VisualCatalog.ForProvider(provider.ToString());
            rows.Add(new SettingsProviderRow(provider, ProviderLabel(provider, visual.Label), visual.IconKey,
                ResolveProviderStatus(provider, deviceView, localEndpoint, readyLocalOllamaCount, isCloudProviderReady)));
            if (provider == AiProvider.FoundryLocal && deviceView is not null)
            {
                AppendCompatRuntimes(rows, deviceView);
            }
        }

        return [.. rows];
    }

    private static string ProviderLabel(AiProvider provider, string fallback) => provider switch
    {
        AiProvider.Ollama => "Ollama",
        AiProvider.LlamaCpp => "llama.cpp (GGUF)",
        AiProvider.FoundryLocal => "Foundry Local",
        AiProvider.Antigravity => "Antigravity",
        AiProvider.ClaudeCli => "Claude Code CLI",
        AiProvider.CodexCli => "Codex CLI",
        AiProvider.GeminiCli => "Gemini CLI",
        AiProvider.AzureFoundry => "Azure AI Foundry (Cloud Platform)",
        _ => ProviderTable.Get(provider)?.DisplayName ?? fallback,
    };

    private static string ResolveProviderStatus(
        AiProvider provider, DeviceView? deviceView, string localEndpoint, int readyLocalOllamaCount, Func<AiProvider, bool> isCloudProviderReady) => provider switch
        {
            AiProvider.AzureFoundry => isCloudProviderReady(provider) ? "Ready · Managed Entra ID" : "Not configured",
            AiProvider.Antigravity => isCloudProviderReady(provider) ? "Ready · agy CLI" : "Not detected (install agy CLI)",
            AiProvider.ClaudeCli => isCloudProviderReady(provider) ? "Ready · claude CLI" : "Not detected (install claude CLI)",
            AiProvider.CodexCli => isCloudProviderReady(provider) ? "Ready · codex CLI" : "Not detected (install codex CLI)",
            AiProvider.GeminiCli => isCloudProviderReady(provider) ? "Ready · gemini CLI" : "Not detected (install gemini CLI)",
            AiProvider.FoundryLocal => FormatDeviceRuntime(deviceView, RuntimeId.FoundryLocal, "Not available"),
            AiProvider.LlamaCpp => FormatDeviceRuntime(deviceView, RuntimeId.LlamaCpp, "On-demand · 0 installed"),
            AiProvider.Ollama => FormatOllamaStatus(deviceView, localEndpoint, readyLocalOllamaCount),
            _ => isCloudProviderReady(provider) ? "Ready" : "Add a key in API keys",
        };

    private static string FormatDeviceRuntime(DeviceView? view, RuntimeId id, string fallback)
    {
        var rt = view?.Runtimes.FirstOrDefault(r => r.Id == id);
        var installed = view?.Models.Count(m => m.Runtime == id && m.State is InstallState.Ready or InstallState.Loaded) ?? 0;
        return FormatRuntimeStatus(rt, installed, fallback);
    }

    private static string FormatOllamaStatus(DeviceView? view, string localEndpoint, int readyLocalOllamaCount)
    {
        var ollama = view?.Runtimes.FirstOrDefault(static r => r.Id == RuntimeId.Ollama);
        var installed = view?.Models.Count(static m => m.Runtime == RuntimeId.Ollama && m.State is InstallState.Ready or InstallState.Loaded) ?? 0;
        return ollama is not null
            ? FormatRuntimeStatus(ollama, installed, $"Not detected · {ollama.Endpoint?.ToString() ?? localEndpoint}")
            : readyLocalOllamaCount > 0 ? $"Ready · {localEndpoint} · {readyLocalOllamaCount} installed" : $"Not detected · {localEndpoint}";
    }

    private static void AppendCompatRuntimes(List<SettingsProviderRow> rows, DeviceView deviceView)
    {
        var compatVisual = VisualCatalog.ForProvider(nameof(AiProvider.OpenAICompatible));
        foreach (var rt in deviceView.Runtimes.Where(static r => r.Id != RuntimeId.Ollama && r.Id != RuntimeId.FoundryLocal && r.Id != RuntimeId.LlamaCpp && r.Id != RuntimeId.SherpaOnnx))
        {
            var installed = deviceView.Models.Count(m => m.Runtime == rt.Id && m.State is InstallState.Ready or InstallState.Loaded);
            rows.Add(new SettingsProviderRow(AiProvider.OpenAICompatible, FormatAttachedRuntimeLabel(rt.Id), compatVisual.IconKey,
                FormatRuntimeStatus(rt, installed, FormatUnavailableRuntime(rt))));
        }
    }

    public static string FormatAttachedRuntimeLabel(RuntimeId id)
        => id.Value.StartsWith("openai-compat:", StringComparison.OrdinalIgnoreCase) && id.Value.Length > 14 ? id.Value[14..] : id.Value;

    public static string FormatRuntimeStatus(RuntimeStatus? runtime, int installedCount, string fallbackUnavailable)
    {
        if (runtime is not { Reachable: true }) { return fallbackUnavailable; }
        var parts = new List<string>(4) { "Ready" };
        if (!string.IsNullOrWhiteSpace(runtime.Version)) { parts.Add($"v{runtime.Version.TrimStart('v', 'V')}"); }
        if (runtime.Endpoint is not null) { parts.Add(runtime.Endpoint.ToString().TrimEnd('/')); }
        parts.Add($"{installedCount} installed");
        return string.Join(" · ", parts);
    }

    public static string FormatUnavailableRuntime(RuntimeStatus runtime)
        => runtime.Endpoint is not null ? $"Unreachable · {runtime.Endpoint.ToString().TrimEnd('/')}" : "Unreachable";

    public static string FormatHardwareLine(Hardware hardware)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        const double gib = 1024d * 1024d * 1024d;
        var parts = new List<string>(3);
        if (hardware.RamBytes > 0) { parts.Add(string.Create(CultureInfo.InvariantCulture, $"{Math.Max(1L, (long)Math.Round(hardware.RamBytes / gib, MidpointRounding.AwayFromZero))} GB RAM")); }
        if (hardware.VramBytes > 0) { parts.Add(string.Create(CultureInfo.InvariantCulture, $"{Math.Max(1L, (long)Math.Round(hardware.VramBytes / gib, MidpointRounding.AwayFromZero))} GB VRAM")); }

        var accel = hardware.Accelerators.Where(static a => a != Accelerator.Cpu).Select(static a => a switch
        {
            Accelerator.Cuda => "CUDA",
            Accelerator.DirectML => "DirectML",
            Accelerator.Npu => "NPU",
            Accelerator.Metal => "Metal",
            _ => a.ToString(),
        }).Distinct(StringComparer.Ordinal).ToArray();
        if (accel.Length > 0) { parts.Add(string.Join(", ", accel)); }
        else if (hardware.Accelerators.Contains(Accelerator.Cpu)) { parts.Add("CPU"); }
        return string.Join(" · ", parts);
    }

    public static bool IsSecretConfigured(ModelsBillingSettingsState state, string secretName)
        => (state.SecretStatuses != null && state.SecretStatuses.TryGetValue(secretName, out var configured) && configured) || HasVaultEntry(state, secretName);

    public static bool HasVaultEntry(ModelsBillingSettingsState state, string variableKey)
        => (state.Variables ?? []).Any(v => string.Equals(v.Key, variableKey, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(v.Value));

    private static bool IsCliOnPath(string binary)
    {
        var pathVar = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathVar)) { return false; }
        ReadOnlySpan<string> exts = OperatingSystem.IsWindows() ? [".cmd", ".exe", ".bat", ""] : [""];
        foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var ext in exts)
            {
                if (File.Exists(Path.Combine(dir, binary + ext))) { return true; }
            }
        }
        return false;
    }
}
