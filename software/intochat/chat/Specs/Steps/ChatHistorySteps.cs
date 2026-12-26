using Reqnroll;
using Xunit;

namespace IntoChat.Software.Chat.Specs.Steps;

[Binding]
public sealed class ChatHistorySteps(ChatWorld world)
{
    [Given("the chat workspace is running")]
    public Task GivenChatWorkspaceIsRunning() => world.BootAsync();

    [Given("I start a direct assistant chat {string}")]
    public async Task GivenStartDirectAssistantChat(string title)
    {
        var thread = await world.History.CreateAssistantThreadAsync(title);
        world.ThreadsByName[title] = thread;
        world.ActiveThread = thread;
    }

    [When("I create assistant threads:")]
    public async Task WhenCreateAssistantThreads(Table table)
    {
        foreach (var row in table.Rows)
        {
            var title = row["title"];
            var thread = await world.History.CreateAssistantThreadAsync(title);
            world.ThreadsByName[title] = thread;
            world.ActiveThread = thread;
        }
    }

    [When("I pin {string} and move it to folder {string}")]
    public async Task WhenPinAndMove(string title, string folder)
    {
        var id = world.ThreadsByName[title].Id;
        await world.History.SetPinnedAsync(id, true);
        await world.History.MoveToFolderAsync(id, folder);
    }

    [When("I rename {string} to {string}")]
    public async Task WhenRename(string oldTitle, string newTitle)
    {
        var id = world.ThreadsByName[oldTitle].Id;
        await world.History.RenameThreadAsync(id, newTitle);
        world.ThreadsByName[newTitle] = world.ThreadsByName[oldTitle] with { Title = newTitle };
    }

    [When("I archive {string}")]
    public Task WhenArchive(string title) => world.History.ArchiveAsync(world.ThreadsByName[title].Id, true);

    [When("I delete {string}")]
    public Task WhenDelete(string title) => world.History.DeleteThreadAsync(world.ThreadsByName[title].Id);

    [Then("history lists {string} first in folder {string}")]
    public async Task ThenHistoryListsFirstInFolder(string title, string folder)
    {
        var snap = await world.History.ReadHistoryAsync();
        Assert.NotEmpty(snap.Threads);
        Assert.Equal(title, snap.Threads[0].Title);
        Assert.True(snap.Threads[0].Pinned);
        Assert.Equal(folder, snap.Threads[0].Folder);
    }

    [Then("history contains {string}")]
    public async Task ThenHistoryContains(string title)
    {
        var snap = await world.History.ReadHistoryAsync();
        Assert.Contains(snap.Threads, t => t.Title == title);
    }

    [Then("active history excludes {string} and {string}")]
    public async Task ThenActiveHistoryExcludes(string first, string second)
    {
        var snap = await world.History.ReadHistoryAsync(includeArchived: false);
        Assert.DoesNotContain(snap.Threads, t => t.Title == first);
        Assert.DoesNotContain(snap.Threads, t => t.Title == second);
    }

    [Then("archived history still includes {string}")]
    public async Task ThenArchivedHistoryIncludes(string title)
    {
        var snap = await world.History.ReadHistoryAsync(includeArchived: true);
        Assert.Contains(snap.Threads, t => t.Title == title && t.Archived);
    }
}
