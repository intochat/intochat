#pragma warning disable MEAI001 // Integration tests for POST /ai/transcriptions on ISpeechToTextClient.
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Tests.Integration.Voice;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Modules.AI.Tests.Integration;

[Collection("VoiceHost")]
public sealed class VoiceTranscriptionFacts(VoiceHostFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task APostedRecordingComesBackAsText()
    {
        var hear = new StubSpeechToTextClient("deploy the release", "whisper-stub");
        var stub = new StubVoiceClients(
            hear: (_, _) => Task.FromResult(new Voice<ISpeechToTextClient>(hear, new ModelId("whisper-stub"), null)));

        using var _ = fixture.UseClients(stub);
        var host = fixture.Host;

        using var rawRequest = new HttpRequestMessage(HttpMethod.Post, "/ai/transcriptions?fileName=voice.wav")
        {
            Content = new ByteArrayContent([0x52, 0x49, 0x46, 0x46, 0x24, 0x00, 0x00, 0x00]),
        };
        rawRequest.Headers.Add(PresenceProof.HeaderName, host.PresenceToken);
        rawRequest.Content.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");

        using var rawResponse = await host.Client.SendAsync(rawRequest, Ct);
        Assert.Equal(HttpStatusCode.OK, rawResponse.StatusCode);

        using var rawJson = JsonDocument.Parse(await rawResponse.Content.ReadAsStringAsync(Ct));
        Assert.Equal("deploy the release", rawJson.RootElement.GetProperty("text").GetString());
        Assert.Equal("whisper-stub", rawJson.RootElement.GetProperty("model").GetString());
        Assert.Equal(1, hear.Calls);
        Assert.Equal("whisper-stub", hear.LastModelId);

        using var multipart = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent([1, 2, 3, 4]);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        multipart.Add(fileContent, "file", "clip.wav");
        using var multipartRequest = new HttpRequestMessage(HttpMethod.Post, "/ai/transcriptions")
        {
            Content = multipart,
        };
        multipartRequest.Headers.Add(PresenceProof.HeaderName, host.PresenceToken);

        using var multipartResponse = await host.Client.SendAsync(multipartRequest, Ct);
        Assert.Equal(HttpStatusCode.OK, multipartResponse.StatusCode);
        Assert.Equal(2, hear.Calls);
    }

    [Fact]
    public async Task WithNoModelTheAnswerIs503WithTheReason()
    {
        var stub = new StubVoiceClients(
            hear: (_, _) => Task.FromResult(new Voice<ISpeechToTextClient>(
                null,
                KnownModels.WhisperLargeV3Turbo.Id,
                "Whisper Large v3 Turbo is not configured for the Hear role.")));

        using var _ = fixture.UseClients(stub);
        var host = fixture.Host;

        using var request = new HttpRequestMessage(HttpMethod.Post, "/ai/transcriptions")
        {
            Content = new ByteArrayContent([0x52, 0x49, 0x46, 0x46]),
        };
        request.Headers.Add(PresenceProof.HeaderName, host.PresenceToken);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");

        using var response = await host.Client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

        var detail = await VoiceHostHarness.ReadProblemDetailAsync(response, Ct);
        Assert.False(string.IsNullOrWhiteSpace(detail));
        Assert.Contains("not configured", detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UnauthenticatedCallerIsRefusedWithoutCallingTranscription()
    {
        var hear = new StubSpeechToTextClient("should not run", "whisper-stub");
        var stub = new StubVoiceClients(
            hear: (_, _) => Task.FromResult(new Voice<ISpeechToTextClient>(hear, new ModelId("whisper-stub"), null)));

        using var _ = fixture.UseClients(stub);
        var host = fixture.Host;

        using var request = new HttpRequestMessage(HttpMethod.Post, "/ai/transcriptions")
        {
            Content = new ByteArrayContent([1, 2, 3, 4]),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");

        using var response = await host.Client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, hear.Calls);
        Assert.Equal(0, stub.HearLookups);
    }

    [Fact]
    public async Task AppCallerIsRejectedWith403()
    {
        var hear = new StubSpeechToTextClient("should not run", "whisper-stub");
        var stub = new StubVoiceClients(
            hear: (_, _) => Task.FromResult(new Voice<ISpeechToTextClient>(hear, new ModelId("whisper-stub"), null)));

        using var _ = fixture.UseClients(stub);
        var host = fixture.Host;

        var edge = IntoChat.OS.Tests.TestEdge.Authority;
        var owner = new Actor.Person("owner", "owner");
        var brain = new BrainId("owner");
        using var callerScope = fixture.OverrideCaller(edge.App("some-app", owner, brain));

        using var request = new HttpRequestMessage(HttpMethod.Post, "/ai/transcriptions")
        {
            Content = new ByteArrayContent([1, 2, 3, 4]),
        };
        request.Headers.Add(PresenceProof.HeaderName, host.PresenceToken);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");

        using var response = await host.Client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, hear.Calls);
    }

    [Fact]
    public void NonPersonCallersAreRejectedByCallerGuard()
    {
        var edge = IntoChat.OS.Tests.TestEdge.Authority;
        var owner = new Actor.Person("owner", "owner");
        var brain = new BrainId("owner");
        Assert.True(edge.Person("owner", "owner", brain).IsPersonInPerson(brain));
        Assert.False(edge.Agent(owner, brain).IsPersonInPerson(brain));
        Assert.False(edge.App("some-app", owner, brain).IsPersonInPerson(brain));
        Assert.False(edge.Kernel(brain).IsPersonInPerson(brain));
        Assert.False(edge.Scheduler(brain).IsPersonInPerson(brain));
        Assert.False(edge.Guest("owner", "owner", brain).IsPersonInPerson(brain));
        Assert.False(edge.RelayedPerson("owner", "owner", brain).IsPersonInPerson(brain));
        // A person of another brain the cross-cloud relay verified is never in person (#690 review N1).
        Assert.False(edge.VerifiedRemotePerson("owner", "owner", brain).IsPersonInPerson(brain));
        // A person in a model conversation or under an app principal is not in person (OS-64: the voice guard now refuses both).
        Assert.False(edge.Person("owner", "owner", brain, "chat-1").IsPersonInPerson(brain));
        Assert.False(edge.Person(AppPrincipal.Id("owner/apps/notes"), "owner", brain).IsPersonInPerson(brain));
        // A try-* guest principal is in person; the voice guard refuses it beside the predicate.
        Assert.True(GuestSurface.Is(edge.Person("try-guest1", "try-guest1", new BrainId("try-guest1"))));
    }

    [Fact]
    public async Task EmptyBodyOrTraversalFileNameReturns400()
    {
        var hear = new StubSpeechToTextClient("unused", "whisper-stub");
        var stub = new StubVoiceClients(
            hear: (_, _) => Task.FromResult(new Voice<ISpeechToTextClient>(hear, new ModelId("whisper-stub"), null)));

        using var _ = fixture.UseClients(stub);
        var host = fixture.Host;

        using var emptyReq = new HttpRequestMessage(HttpMethod.Post, "/ai/transcriptions")
        {
            Content = new ByteArrayContent([]),
        };
        emptyReq.Headers.Add(PresenceProof.HeaderName, host.PresenceToken);
        using var emptyRes = await host.Client.SendAsync(emptyReq, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, emptyRes.StatusCode);

        using var badNameReq = new HttpRequestMessage(HttpMethod.Post, "/ai/transcriptions?fileName=../evil.wav")
        {
            Content = new ByteArrayContent([1, 2, 3, 4]),
        };
        badNameReq.Headers.Add(PresenceProof.HeaderName, host.PresenceToken);
        using var badNameRes = await host.Client.SendAsync(badNameReq, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, badNameRes.StatusCode);
        Assert.Equal(0, hear.Calls);
    }
}
