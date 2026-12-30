using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Theme;

namespace IntoChat.Tests.Unit.Modules.Chat;

public sealed class ViewValidationEmojiTofuFacts
{
    [Fact]
    public void AllowsUserAndAssistantEmojiInChatContentAndInputs()
    {
        var view = new View(
            "IntoChat",
            new Column(
            [
                new HeaderBar("header:chat", Title: "Rocket launch 🚀"),
                new ListItem("thread:main", Title: "Rocket launch 🚀", Icon: "messages-square"),
                new ChatBubble(
                    Key: "msg:user:1",
                    Role: "user",
                    Text: "Hey 👋 can you help?"),
                new ChatBubble(
                    Key: "msg:asst:1",
                    Role: "assistant",
                    Text: "Sure thing! ✨ Done ✅",
                    AuthorName: "Ino",
                    CopyText: "Sure thing! ✨ Done ✅",
                    Content:
                    [
                        new TurnActivity(
                            Key: "activity:1",
                            ThinkingText: "Step 1 ✓ check user greeting 👋",
                            ThinkingDurationMs: 420,
                            Steps: [new TurnActivityStep("search", "completed", "{\"q\":\"🚀\"}", "Found ✓")],
                            IsStreaming: false),
                    ]),
                new Markdown("Notes with ✨ emoji"),
                new CodeBlock("Console.WriteLine(\"🚀\");", Language: "csharp"),
                new TextBox("input:draft", Label: "Draft", Value: "Typing 😊"),
            ]));

        var json = ViewValidation.Serialize(view);
        Assert.Contains("Sure thing!", json, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsRawUnicodeEmojiInUiChromeControls()
    {
        var buttonView = new View("Test", new Button("btn:go", "Launch 🚀"));
        Assert.Throws<ArgumentException>(() => ViewValidation.Serialize(buttonView));

        var statusView = new View("Test", new StatusPill(StatusKind.Working, "Thinking ✨"));
        Assert.Throws<ArgumentException>(() => ViewValidation.Serialize(statusView));

        var listView = new View("Test", new ListItem("nav:settings", Title: "Settings ⚙️"));
        Assert.Throws<ArgumentException>(() => ViewValidation.Serialize(listView));
    }

    [Fact]
    public void AllowsUserEmojiInFilesystemDataControlsAndUserDataText()
    {
        var view = new View(
            "Files",
            new Column(
            [
                new BreadcrumbBar("bc:files", [new("p1", "Downloads 😭")]),
                new TreeView("tree:files", [new("n1", "Design 🔥")]),
                new FileEntryRow("row:1", "screenshot 😭.png", SourceBadge: "Local · 😭", ActionIntent: new Intent(IntentKind.OpenWindow, "photocraft?doc=C%3A%5C%F0%9F%98%AD.png")),
                new FileGridCard("card:1", "draft 🔥.figcraft", SourceBadge: "Workspace"),
                new PropertyGrid("pg:1", [new("Source", "C:\\Users\\owner\\Downloads\\screenshot 😭.png")]),
                new Text("screenshot 😭.png") { Role = "user-data" },
            ]));

        var json = ViewValidation.Serialize(view);
        Assert.Contains("fileEntryRow", json, StringComparison.Ordinal);
        Assert.Contains("fileGridCard", json, StringComparison.Ordinal);
    }
}
