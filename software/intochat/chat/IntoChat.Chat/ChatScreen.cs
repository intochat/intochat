using IntoChat.UI;
using static IntoChat.UI.Kit;

namespace IntoChat.Chat;

[GenerateSerializer, Alias("chat.screen-state")]
public sealed record ChatScreenState
{
    [Id(0)] public string ActiveThreadId { get; init; } = string.Empty;
    [Id(1)] public string ActiveTitle { get; init; } = "Chat";
    [Id(2)] public string LastMessagePreview { get; init; } = string.Empty;
}

[Screen("app.chat")]
public sealed class ChatScreen : Screen<ChatScreenState>
{
    protected override View Render(ChatScreenState state) => new(
        state.ActiveTitle,
        VStack(
            Space.Md,
            new Heading(state.ActiveTitle, 2),
            new Text(string.IsNullOrEmpty(state.LastMessagePreview) ? "No messages yet." : state.LastMessagePreview)));
}
