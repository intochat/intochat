using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Tests.Support.Fakes.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Tests.Integration.Voice;

// The messenger thread with Ino on the in-process product server, both ways: what the person types reaches Ino and Ino's answer
// reaches the person; what Ino posts on its own lands in the same thread; and the sidebar shows the latest line under the name.
[Collection("VoiceHost")]
public sealed class InoMessengerJourneyFacts(VoiceHostFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ThePersonAndInoReachEachOtherInOneThreadAndTheSidebarShowsTheLatestLine()
    {
        var script = LlmScript.New().Turn(t => t.Says("Here are your 4 open leads."));
        using var chat = fixture.UseChat(new ScriptedChatClient(script));

        var host = fixture.Host;
        var brain = new BrainId("ino-journey-" + Guid.NewGuid().ToString("N")[..8]);
        var edge = host.Services.GetRequiredService<EdgeAuthority>();
        using var owner = edge.Enter(edge.Person("owner", "owner", brain));

        var id = ConversationId.New();
        var thread = SiloNeurons.Get<IConversation>(host.Services, new NeuronId(brain, IConversation.Type, IConversation.KeyOf(id)));
        var directory = SiloNeurons.Get<IThreadDirectory>(host.Services, new NeuronId(brain, Threads.Type, IThreadDirectory.DefaultKey));
        await directory.Open(id.Value);
        await thread.Seat("ino", InoAgentDefinition.For(new UserSettingsState { DisplayName = "Owner" }));

        // Person -> Ino, and Ino -> person.
        await thread.Say("Which leads are still open in Muncly?");
        var view = await WaitAsync(thread, v => v.Entries.OfType<Said>().Any(static s => s.By is Participant.Assistant));
        var said = view.Entries.OfType<Said>().ToArray();
        Assert.IsType<Participant.Human>(said[0].By);
        Assert.Equal("Which leads are still open in Muncly?", said[0].Text);
        Assert.Equal("Here are your 4 open leads.", Assert.Single(said, static s => s.By is Participant.Assistant).Text);

        // Ino -> person on its own (a call summary, a reminder): it lands in the same thread.
        await thread.Post("📞 Voice call · 12 s", "ino-journey-post");
        view = await WaitAsync(thread, v => v.Entries.OfType<Said>().Any(static s => s.Text.StartsWith("📞", StringComparison.Ordinal)));
        Assert.IsType<Participant.Assistant>(view.Entries.OfType<Said>().Last().By);

        // The sidebar row for the thread reads its latest line.
        ThreadEntry? entry = null;
        for (var attempt = 0; attempt < 50 && entry?.Preview is not "📞 Voice call · 12 s"; attempt++)
        {
            entry = await directory.Get(id.Value);
            await Task.Delay(100, Ct);
        }

        Assert.Equal("📞 Voice call · 12 s", entry?.Preview);

        // A deleted line never outlives itself in the sidebar: the preview falls back to the line before it.
        await thread.Delete(EntryIds.Post("ino-journey-post"));
        for (var attempt = 0; attempt < 50 && entry?.Preview is not "Here are your 4 open leads."; attempt++)
        {
            entry = await directory.Get(id.Value);
            await Task.Delay(100, Ct);
        }

        Assert.Equal("Here are your 4 open leads.", entry?.Preview);
        script.ShouldBeFinished();
    }

    private static async Task<ConversationView> WaitAsync(IConversation thread, Func<ConversationView, bool> done)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var view = await thread.Read();
            if (done(view)) { return view; }
            await Task.Delay(100, Ct);
        }

        return await thread.Read();
    }
}
