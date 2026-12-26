using IntoChat.Software.Chat;
using IntoChat.Software.Chat.Contracts;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Settings.Notifications;

namespace IntoChat.Software.Chat.Internal;

internal sealed class ChatSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: ChatSoftware.PackageId,
        SectionTitle: "Chat",
        Icon: "message-square",
        Fields:
        [
            new SettingField("defaultAgentHandle", "Default Agent Handle", "text", "Default assistant handle seated in new 1:1 sessions."),
            new SettingField("maxRecentMessages", "Max Recent Messages", "number", "Maximum messages retained per conversation page."),
            new SettingField("enableE2eeRooms", "Enable E2EE Rooms", "boolean", "Allow cross-brain end-to-end encrypted rooms."),
        ]);
}
