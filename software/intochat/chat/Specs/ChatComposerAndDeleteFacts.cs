using IntoChat.Sdk.AI.Agents;
using IntoChat.Software.Chat.Contracts;
using IntoChat.Software.Chat.Internal;
using Xunit;

namespace IntoChat.Software.Chat.Specs;

public sealed class ChatComposerAndDeleteFacts
{
    private static async Task<ChatScreen> CreateOpenScreenAsync()
    {
        var screen = new ChatScreen(new InMemoryNeuronState<ChatScreenState>());
        await screen.OnActivateAsync(CancellationToken.None);
        _ = await screen.Open();
        return screen;
    }

    [Fact]
    public async Task Attachments_StageRemoveSendAndClearEndToEnd()
    {
        var screen = await CreateOpenScreenAsync();
        PostMessageCommand? sentCommand = null;
        screen.PostMessageOverride = (_, cmd) =>
        {
            sentCommand = cmd;
            return Task.FromResult(new ChatMessageDto(
                EntryId: "m-1",
                Role: "user",
                AuthorId: "owner",
                AuthorName: "Owner",
                Text: cmd.Text,
                At: new DateTimeOffset(2026, 12, 30, 8, 0, 0, TimeSpan.Zero),
                AttachmentPaths: cmd.AttachmentPaths,
                ClientMessageId: cmd.ClientMessageId));
        };

        // Empty attach leaves state unchanged.
        await screen.On(new ChatScreenAttachFile("   "));
        var emptyPub = await screen.Read();
        Assert.NotNull(emptyPub);
        Assert.DoesNotContain("\"attachments\":", emptyPub!.View.GetRawText(), StringComparison.Ordinal);

        // Stage two files and remove one.
        await screen.On(new ChatScreenAttachFile("/tmp/roadmap-v2.pdf"));
        await screen.On(new ChatScreenAttachFile("/tmp/metrics-q3.csv"));
        var stagedPub = await screen.Read();
        Assert.NotNull(stagedPub);
        var stagedJson = stagedPub!.View.GetRawText();
        Assert.Contains("roadmap-v2.pdf", stagedJson, StringComparison.Ordinal);
        Assert.Contains("metrics-q3.csv", stagedJson, StringComparison.Ordinal);
        Assert.Contains("chat.screen.remove-attachment", stagedJson, StringComparison.Ordinal);

        await screen.On(new ChatScreenRemoveAttachment("/tmp/metrics-q3.csv"));
        var afterRemovePub = await screen.Read();
        Assert.NotNull(afterRemovePub);
        var afterRemoveJson = afterRemovePub!.View.GetRawText();
        Assert.Contains("roadmap-v2.pdf", afterRemoveJson, StringComparison.Ordinal);
        Assert.DoesNotContain("metrics-q3.csv", afterRemoveJson, StringComparison.Ordinal);

        // Send passes AttachmentPaths and clears staged attachments.
        await screen.On(new ChatScreenSendPrompt("Summarize this file."));
        Assert.NotNull(sentCommand);
        Assert.Equal("Summarize this file.", sentCommand!.Text);
        Assert.NotNull(sentCommand.AttachmentPaths);
        Assert.Equal(["/tmp/roadmap-v2.pdf"], sentCommand.AttachmentPaths!);

        var afterSendPub = await screen.Read();
        Assert.NotNull(afterSendPub);
        Assert.DoesNotContain("\"attachments\":", afterSendPub!.View.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task VoiceDictation_SyncsState_SurfacesDismissibleError_AndPopulatesDraftWithoutAutoSend()
    {
        var screen = await CreateOpenScreenAsync();
        var sendCalled = false;
        screen.PostMessageOverride = (_, _) =>
        {
            sendCalled = true;
            throw new InvalidOperationException("Should not auto-send dictated text.");
        };

        // Clicking toggle-voice does NOT optimistically flip voiceActive on the server.
        await screen.On(new ChatScreenToggleVoice());
        var togglePub = await screen.Read();
        Assert.NotNull(togglePub);
        Assert.DoesNotContain("\"voiceActive\":true", togglePub!.View.GetRawText(), StringComparison.Ordinal);

        // Host syncs listening -> transcribing -> error.
        await screen.On(new ChatScreenSyncVoiceState("""{"state":"listening"}"""));
        var listeningJson = (await screen.Read())!.View.GetRawText();
        Assert.Contains("\"voiceActive\":true", listeningJson, StringComparison.Ordinal);
        Assert.Contains("Listening", listeningJson, StringComparison.Ordinal);

        await screen.On(new ChatScreenSyncVoiceState("""{"state":"transcribing"}"""));
        var transcribingJson = (await screen.Read())!.View.GetRawText();
        Assert.Contains("\"voiceActive\":true", transcribingJson, StringComparison.Ordinal);
        Assert.Contains("Transcribing", transcribingJson, StringComparison.Ordinal);

        await screen.On(new ChatScreenSyncVoiceState("""{"state":"error","error":"Couldn't access your microphone."}"""));
        var errorJson = (await screen.Read())!.View.GetRawText();
        Assert.DoesNotContain("\"voiceActive\":true", errorJson, StringComparison.Ordinal);
        Assert.Contains("Couldn\\u0027t access your microphone.", errorJson, StringComparison.Ordinal);
        Assert.Contains("chat.screen.dismiss-voice-error", errorJson, StringComparison.Ordinal);

        // Dismiss clears inline voice error.
        await screen.On(new ChatScreenDismissVoiceError());
        var dismissedJson = (await screen.Read())!.View.GetRawText();
        Assert.DoesNotContain("\"voiceError\":", dismissedJson, StringComparison.Ordinal);

        // SetDraft populates composer draft & bumps DraftRevision without auto-sending.
        await screen.On(new ChatScreenSetDraft("Summarize Q3 milestones"));
        Assert.False(sendCalled);
        var draftJson = (await screen.Read())!.View.GetRawText();
        Assert.Contains("Summarize Q3 milestones", draftJson, StringComparison.Ordinal);
        Assert.Contains("\"draftRevision\":1", draftJson, StringComparison.Ordinal);
        Assert.Contains("Transcript ready to review", draftJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"voiceActive\":true", draftJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeleteThread_RequiresModalConfirmationBeforeDeleting()
    {
        var screen = new ChatScreen(new InMemoryNeuronState<ChatScreenState>());
        var deletedIds = new List<string>();
        screen.ReadHistoryOverride = () => Task.FromResult(new ChatHistorySnapshotDto(
            [
                new ChatThreadSummaryDto(
                    Id: "t-roadmap",
                    Title: "Q3 Product Roadmap",
                    Kind: ThreadKind.DirectAssistant,
                    TrustPosture: ThreadTrustPosture.OwnerTrusted,
                    LeadAgentHandle: "ino",
                    SpecialistHandles: [],
                    Participants: [],
                    IncludeRoomOnlyIno: false,
                    Pinned: false,
                    Favourite: false,
                    Archived: false,
                    Folder: null,
                    LastPreview: null,
                    UpdatedAt: new DateTimeOffset(2026, 12, 30, 8, 0, 0, TimeSpan.Zero)),
                new ChatThreadSummaryDto(
                    Id: "t-release",
                    Title: "Release Checklist",
                    Kind: ThreadKind.DirectAssistant,
                    TrustPosture: ThreadTrustPosture.OwnerTrusted,
                    LeadAgentHandle: "ino",
                    SpecialistHandles: [],
                    Participants: [],
                    IncludeRoomOnlyIno: false,
                    Pinned: false,
                    Favourite: false,
                    Archived: false,
                    Folder: null,
                    LastPreview: null,
                    UpdatedAt: new DateTimeOffset(2026, 12, 30, 7, 0, 0, TimeSpan.Zero)),
            ],
            Revision: 1));
        screen.DeleteThreadOverride = id =>
        {
            deletedIds.Add(id);
            return Task.CompletedTask;
        };

        await screen.OnActivateAsync(CancellationToken.None);
        _ = await screen.Open();

        // Sidebar trailing action requests confirmation instead of deleting directly.
        var initialJson = (await screen.Read())!.View.GetRawText();
        Assert.Contains("chat.screen.request-delete-thread", initialJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"kind\":\"modalOverlay\"", initialJson, StringComparison.Ordinal);

        // Requesting delete opens ModalOverlay naming the target thread, without deleting.
        await screen.On(new ChatScreenRequestDeleteThread("t-release"));
        Assert.Empty(deletedIds);
        var modalJson = (await screen.Read())!.View.GetRawText();
        Assert.Contains("\"kind\":\"modalOverlay\"", modalJson, StringComparison.Ordinal);
        Assert.Contains("Delete chat?", modalJson, StringComparison.Ordinal);
        Assert.Contains("Release Checklist", modalJson, StringComparison.Ordinal);

        // Cancelling closes the modal without deleting.
        await screen.On(new ChatScreenCancelDeleteThread());
        Assert.Empty(deletedIds);
        var cancelledJson = (await screen.Read())!.View.GetRawText();
        Assert.DoesNotContain("\"kind\":\"modalOverlay\"", cancelledJson, StringComparison.Ordinal);

        // Re-opening and confirming runs DeleteThreadAsync and closes the modal.
        await screen.On(new ChatScreenRequestDeleteThread("t-release"));
        await screen.On(new ChatScreenDeleteThread("t-release"));
        Assert.Equal(["t-release"], deletedIds);
        var confirmedJson = (await screen.Read())!.View.GetRawText();
        Assert.DoesNotContain("\"kind\":\"modalOverlay\"", confirmedJson, StringComparison.Ordinal);
    }
}
