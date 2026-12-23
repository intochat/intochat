using IntoChat.Access;
using IntoChat.Chat;
using IntoChat.Modules.AI.Prompts;
using IntoChat.Modules.Apps;
using IntoChat.Testing;
using IntoChat.Tests.Integration;
using IntoChat.Tests.Support.Fakes.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.AI.Tests.Integration.Voice;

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
        var edge = host.Services.GetRequiredService<CallerAuthority>();
        using var owner = edge.Enter(edge.Person("owner", "owner", brain));

        var id = ConversationId.New();
        var thread = ChatDefaults.ThreadId(brain, id);
        await IntegrationTestHelpers.OpenShelfThreadAsync(host.Services, brain, id.Value, ct: Ct);
        await IntegrationTestHelpers.SeatAgentAsync(host.Services, thread, "ino", InoAssistantDefinition.For(new UserSettingsState { DisplayName = "Owner" }), ct: Ct);

        // Person -> Ino, and Ino -> person.
        _ = await IntegrationTestHelpers.SayThreadAsync(host.Services, thread, "Which leads are still open in Muncly?", ct: Ct);
        var view = await WaitAsync(host.Services, thread, v => v.Entries.OfType<Said>().Any(static s => s.By is Participant.Assistant));
        var said = view.Entries.OfType<Said>().ToArray();
        Assert.IsType<Participant.Human>(said[0].By);
        Assert.Equal("Which leads are still open in Muncly?", said[0].Text);
        Assert.Equal("Here are your 4 open leads.", Assert.Single(said, static s => s.By is Participant.Assistant).Text);

        // Ino -> person on its own (a call summary, a reminder): it lands in the same thread.
        await IntegrationTestHelpers.PostNoteAsync(host.Services, thread, "Voice call · 12 s", "ino-journey-post", ct: Ct);
        view = await WaitAsync(host.Services, thread, v => v.Entries.OfType<Said>().Any(static s => s.Text.StartsWith("Voice call", StringComparison.Ordinal)));
        Assert.IsType<Participant.Assistant>(view.Entries.OfType<Said>().Last().By);

        // The sidebar row for the thread reads its latest line.
        var entry = await AsyncWait.ForValueAsync(
            () => IntegrationTestHelpers.GetShelfEntryAsync(host.Services, brain, id.Value, ct: Ct),
            e => e?.Preview is "Voice call · 12 s",
            timeout: TimeSpan.FromSeconds(5),
            ct: Ct);

        Assert.Equal("Voice call · 12 s", entry?.Preview);

        // A deleted line never outlives itself in the sidebar: the preview falls back to the line before it.
        await IntegrationTestHelpers.DeleteMessageAsync(host.Services, thread, EntryIds.Post("ino-journey-post"), ct: Ct);
        entry = await AsyncWait.ForValueAsync(
            () => IntegrationTestHelpers.GetShelfEntryAsync(host.Services, brain, id.Value, ct: Ct),
            e => e?.Preview is "Here are your 4 open leads.",
            timeout: TimeSpan.FromSeconds(5),
            ct: Ct);

        Assert.Equal("Here are your 4 open leads.", entry?.Preview);
        script.ShouldBeFinished();
    }

    private static Task<ConversationView> WaitAsync(IServiceProvider services, NeuronId thread, Func<ConversationView, bool> done)
        => AsyncWait.ForValueAsync(() => IntegrationTestHelpers.ReadThreadAsync(services, thread, ct: Ct), done, timeout: TimeSpan.FromSeconds(10), ct: Ct);
}
