using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
namespace IntoChat.Sdk.AI.Models;

public sealed partial record ModelPreset
{
    public static ModelPreset Resolve(string? id)
    {
        var trimmed = id?.Trim();
        if (string.Equals(trimmed, "azure-foundry-default", StringComparison.OrdinalIgnoreCase)) { return ChineseHybridDefault; }
        if (string.Equals(trimmed, "azure-foundry-economy", StringComparison.OrdinalIgnoreCase)) { return DevDual; }
        return All.FirstOrDefault(p => string.Equals(p.Id, trimmed, StringComparison.OrdinalIgnoreCase))
            ?? ChineseHybridDefault;
    }

    public static string InferPresetId(
        string? explicitPreset,
        IEnumerable<(ModelRole Role, string? SelectedModelId)>? activeRoles,
        bool isCloudTopology = true)
    {
        if (!string.IsNullOrWhiteSpace(explicitPreset)
            && explicitPreset.Trim().ToLowerInvariant() is (CustomId or ChineseHybridId or DevDualId or OpenAiCostId) and var normalized)
        {
            return normalized;
        }

        var byRole = BuildCanonicalRoleMap(activeRoles);
        if (!byRole.TryGetValue(ModelRole.Chat, out var chat))
        {
            return isCloudTopology ? ChineseHybridId : CustomId;
        }

        _ = byRole.TryGetValue(ModelRole.Think, out var think);
        _ = byRole.TryGetValue(ModelRole.Fast, out var fast);
        return MatchPresetFromRoles(chat, think, fast);
    }

    public static string DeploymentNameOf(string modelId)
        => modelId.StartsWith("foundry/", StringComparison.OrdinalIgnoreCase)
            ? modelId["foundry/".Length..]
            : modelId;

    public void ValidateDeploymentsCoverRoles()
    {
        if (RequiredFoundryDeployments.Count == 0) { return; }
        var deployed = RequiredFoundryDeployments.Select(static d => d.DeploymentName).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var (role, modelId) in Roles)
        {
            var dep = DeploymentNameOf(modelId.Value);
            if (!deployed.Contains(dep))
            {
                throw new InvalidOperationException($"Preset '{Id}' role '{role}' model '{modelId.Value}' has no deployment in RequiredFoundryDeployments.");
            }
        }
    }

    private static Dictionary<ModelRole, string> BuildCanonicalRoleMap(IEnumerable<(ModelRole Role, string? SelectedModelId)>? activeRoles)
    {
        var byRole = new Dictionary<ModelRole, string>();
        if (activeRoles is null) { return byRole; }
        foreach (var (role, rawModel) in activeRoles)
        {
            if (!string.IsNullOrWhiteSpace(rawModel)) { byRole[role] = CanonicalizeModelId(rawModel); }
        }
        return byRole;
    }

    private static string MatchPresetFromRoles(string chat, string? think, string? fast)
    {
        if (IsChineseChat(chat) && (think is null || IsChineseThink(think)) && (fast is null || IsChineseFast(fast))) { return ChineseHybridId; }
        if (IsChineseChat(chat) && (think is null || IsChineseThink(think) || IsOpenAiThink(think)) && (fast is null || IsOpenAiFast(fast))) { return DevDualId; }
        if (IsOpenAiChat(chat) && (think is null || IsOpenAiThink(think) || IsChineseThink(think)) && (fast is null || IsOpenAiFast(fast))) { return OpenAiCostId; }
        return CustomId;
    }

    private static string CanonicalizeModelId(string rawModel)
        => KnownModels.Find(rawModel.Trim())?.Id.Value ?? rawModel.Trim();

    private static bool IsChineseChat(string id)
        => id.Equals(KnownModels.FoundryDeepSeekV41Flash.Id.Value, StringComparison.OrdinalIgnoreCase)
            || id.Equals(KnownModels.FoundryDeepSeekV32.Id.Value, StringComparison.OrdinalIgnoreCase)
            || id.Equals("deepseek/deepseek-v4.1-flash", StringComparison.OrdinalIgnoreCase);

    private static bool IsChineseThink(string id)
        => id.Equals(KnownModels.FoundryKimiK31Pro.Id.Value, StringComparison.OrdinalIgnoreCase)
            || id.Equals(KnownModels.FoundryDeepSeekR1.Id.Value, StringComparison.OrdinalIgnoreCase)
            || id.Equals(KnownModels.FoundryDeepSeekV4Pro.Id.Value, StringComparison.OrdinalIgnoreCase)
            || id.Equals("moonshotai/kimi-k3.1-pro", StringComparison.OrdinalIgnoreCase)
            || id.Equals("z-ai/glm-5.3", StringComparison.OrdinalIgnoreCase);

    private static bool IsChineseFast(string id)
        => id.Equals(KnownModels.FoundryDeepSeekV32.Id.Value, StringComparison.OrdinalIgnoreCase)
            || id.Equals(KnownModels.FoundryDeepSeekV41Flash.Id.Value, StringComparison.OrdinalIgnoreCase)
            || id.Equals("z-ai/glm-5.3-flash", StringComparison.OrdinalIgnoreCase)
            || id.Equals("minimax/minimax-m3.1-flash", StringComparison.OrdinalIgnoreCase);

    private static bool IsOpenAiChat(string id)
        => id.Equals("gpt-5.4-mini", StringComparison.OrdinalIgnoreCase)
            || id.Equals(KnownModels.FoundryGpt54Mini.Id.Value, StringComparison.OrdinalIgnoreCase)
            || id.Equals("gpt-5.4", StringComparison.OrdinalIgnoreCase);

    private static bool IsOpenAiThink(string id)
        => id.Equals("gpt-5.6-luna", StringComparison.OrdinalIgnoreCase)
            || id.Equals("gpt-5.6-terra", StringComparison.OrdinalIgnoreCase)
            || id.Equals("gpt-5.6-sol", StringComparison.OrdinalIgnoreCase);

    private static bool IsOpenAiFast(string id)
        => id.Equals("gpt-5.4-nano", StringComparison.OrdinalIgnoreCase)
            || id.Equals("gpt-5.4-mini", StringComparison.OrdinalIgnoreCase)
            || id.Equals(KnownModels.FoundryGpt54Mini.Id.Value, StringComparison.OrdinalIgnoreCase)
            || id.Equals(KnownModels.FoundryGpt4oMini.Id.Value, StringComparison.OrdinalIgnoreCase);
}
