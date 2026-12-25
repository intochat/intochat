using IntoChat.Settings;

namespace IntoChat.Assistant;

public sealed class AssistantSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: AssistantSoftware.PackageId,
        SectionTitle: "Ino Assistant",
        Icon: "sparkles",
        Fields:
        [
            new SettingField("enableSystemOneFastPath", "System-1 Fast Path", "boolean", "Use high-confidence Graph B System-1 fast path before invoking System-2 LLM."),
            new SettingField("systemOneConfidenceThreshold", "System-1 Confidence Threshold", "number", "Minimum resonance energy required for System-1 fast-path execution."),
            new SettingField("maxConcurrentRequests", "Max Concurrent Requests", "number", "Maximum concurrent LLM turn requests."),
            new SettingField("maxOutputTokens", "Max Output Tokens", "number", "Maximum output tokens per LLM turn."),
        ]);
}
