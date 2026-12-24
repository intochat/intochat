using DigitalBrain;
using IntoChat.Chat;
using IntoChat.Chat.Contracts;
using IntoChat.Settings;
using IntoChat.Software;
using IntoChat.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace IntoChat.Chat.Tests.Unit;

public sealed class FlagshipChatSoftwareFacts
{
    [Fact]
    public void ChatSoftwareDeclaresDualOptionsBindingAndSettingsContributor()
    {
        Assert.Equal("chat", ChatSoftware.LegacyModuleKey);
        Assert.Equal(new SoftwareId("intochat", "chat"), ChatSoftware.Descriptor.Id);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:Modules:chat:Options:DefaultAgentHandle"] = "legacy-ino",
                ["IntoChatOS:Modules:chat:Options:MaxHistoryMessages"] = "250",
                ["IntoChatOS:Software:intochat:chat:DefaultAgentHandle"] = "ino-primary",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSoftware<ChatSoftware, ChatOptions, ChatOptionsValidator>(config);
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<ChatOptions>>().Value;
        Assert.Equal("ino-primary", options.DefaultAgentHandle);
        Assert.Equal(250, options.MaxHistoryMessages);

        var contributor = Assert.Single(provider.GetServices<ISettingsContributor>());
        var schema = contributor.DescribeSettings();
        Assert.Equal("Chat", schema.SectionTitle);
        Assert.Equal(3, schema.Fields.Count);
    }

    [Fact]
    public async Task InMemoryHarnessCreatesSessionSendsMessageAndStreamsReply()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await SoftwareTestHarness<ChatSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "alice",
            ct: ct);

        var shelf = harness.Brain.Get<IChatShelf>(new NeuronId(harness.Brain.Id, IChatShelf.TypeName, IChatShelf.DefaultKey));
        var thread = await shelf.CreateSessionAsync("Sprint Planning", ct);
        Assert.Equal("Sprint Planning", thread.Title);

        var sent = await shelf.SendMessageAsync(thread.Id, "Outline the v1 launch checklist", ct);
        Assert.Equal("Outline the v1 launch checklist", sent.Text);

        var turnSignal = Assert.Single(harness.EmittedSignals<AgentTurnRequested>());
        Assert.Equal("ino", turnSignal.AgentHandle);
        Assert.Equal("Outline the v1 launch checklist", turnSignal.UserMessage);

        var conv = harness.Brain.Get<IConversation>(new NeuronId(harness.Brain.Id, IConversation.TypeName, thread.Id));
        var replyId = await conv.BeginReplyAsync("ino", sent.EntryId, ct);
        await conv.StreamDeltaAsync(replyId, "1. Zero-Docker boot ", ct);
        await conv.StreamDeltaAsync(replyId, "2. Flagship Chat", ct);
        await conv.CompleteReplyAsync(replyId, ct);

        var page = await conv.ReadPageAsync(ct: ct);
        Assert.Equal(2, page.Messages.Length);
        Assert.Equal("1. Zero-Docker boot 2. Flagship Chat", page.Messages[1].Text);
        Assert.False(page.HasActiveRun);
    }

    [Fact]
    public async Task InMemoryHarnessSupportsPinArchiveStopReactEditAndDelete()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await SoftwareTestHarness<ChatSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "alice",
            ct: ct);

        var shelf = harness.Brain.Get<IChatShelf>(new NeuronId(harness.Brain.Id, IChatShelf.TypeName, IChatShelf.DefaultKey));
        var thread = await shelf.CreateSessionAsync("Release Notes", ct);
        var sent = await shelf.SendMessageAsync(thread.Id, "Draft v0.1 notes", ct);

        var conv = harness.Brain.Get<IConversation>(new NeuronId(harness.Brain.Id, IConversation.TypeName, thread.Id));
        var replyId = await conv.BeginReplyAsync("ino", sent.EntryId, ct);
        await conv.StreamDeltaAsync(replyId, "Working...", ct);
        await conv.StopActiveTurnAsync(ct);

        var afterStop = await conv.ReadPageAsync(ct: ct);
        Assert.False(afterStop.HasActiveRun);

        await conv.ReactAsync(sent.EntryId, "🚀", ct);
        await conv.EditMessageAsync(sent.EntryId, "Final v0.1 release notes", ct);
        var afterEdit = await conv.ReadPageAsync(ct: ct);
        Assert.Equal("Final v0.1 release notes", afterEdit.Messages[0].Text);
        Assert.Single(afterEdit.Messages[0].Reactions, r => r.Emoji == "🚀");

        await conv.DeleteMessageAsync(sent.EntryId, ct);
        var afterDelete = await conv.ReadPageAsync(ct: ct);
        Assert.True(afterDelete.Messages[0].Deleted);

        await shelf.SetPinnedAsync(thread.Id, true, ct);
        await shelf.ArchiveAsync(thread.Id, ct);

        var active = await shelf.ListThreadsAsync(includeArchived: false, ct);
        Assert.DoesNotContain(active, t => t.Id == thread.Id);

        var all = await shelf.ListThreadsAsync(includeArchived: true, ct);
        var archived = Assert.Single(all, t => t.Id == thread.Id);
        Assert.True(archived.IsPinned);
        Assert.True(archived.Archived);
    }
}
