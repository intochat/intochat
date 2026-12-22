using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Operations;
using DigitalBrain.Runtime.Http.Storage;
using DigitalBrain.Testing.Conformance;

namespace DigitalBrain.Runtime.Http.Tests.Integration;

public sealed class StorageContentEndpointFacts
{
    [Fact]
    public async Task GetWithoutASessionIs401AndAnotherBrainIs403()
    {
        await using var host = await StorageContentHost.Start();
        var open = await host.Client.GetAsync(host.Item("missing"), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, open.StatusCode);

        using var other = host.Request(HttpMethod.Get, StorageContentEndpoints.ContentPath("b2", "b2/disk/main", "missing"), "user");
        var denied = await host.Client.SendAsync(other, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Fact]
    public void TheStorageSegmentIsTheConnectionKeyInOneEncodedForm()
    {
        var segment = StorageContentEndpoints.Segment("alice/local-cloud/main");
        Assert.DoesNotContain('/', segment);
        Assert.DoesNotContain('+', segment);
        Assert.DoesNotContain('=', segment);
        Assert.True(StorageContentEndpoints.TryKey(segment, out var key));
        Assert.Equal("alice/local-cloud/main", key);
        Assert.False(StorageContentEndpoints.TryKey("alice/local-cloud/main", out _));
        Assert.False(StorageContentEndpoints.TryKey(segment + "=", out _));
        Assert.Equal("/brains/alice/storage/" + segment + "/items/a%2Bb/c%3D/content", StorageContentEndpoints.ContentPath("alice", "alice/local-cloud/main", "a+b/c="));
    }

    [Fact]
    public async Task TheRawConnectionKeyIsNotARoute()
    {
        await using var host = await StorageContentHost.Start();
        var file = host.Storage.Inner.AddFile(host.Storage.Inner.Root, "note.txt", "hello"u8);

        var raw = await host.Send(HttpMethod.Get, "/brains/b1/storage/" + StorageContentHost.Key + "/items/" + Uri.EscapeDataString(file.Value) + "/content", "user");
        var encoded = await host.Send(HttpMethod.Get, host.Item(file.Value), "user");

        Assert.Equal(HttpStatusCode.NotFound, raw.StatusCode);
        Assert.Equal(HttpStatusCode.OK, encoded.StatusCode);
    }

    [Fact]
    public async Task IdsWithSlashesPlusAndEqualsSignsRoundTripThroughReadTicketAndUpload()
    {
        await using var host = await StorageContentHost.Start(idPrefix: "storage:YS9i+c=:x/");
        var file = host.Storage.Out(host.Storage.Inner.AddFile(host.Storage.Inner.Root, "note.txt", "hello"u8));
        var folder = (await host.Storage.Roots(TestContext.Current.CancellationToken))[0].Id.Value;
        Assert.Contains('/', file.Value);

        var read = await host.Send(HttpMethod.Get, host.Item(file.Value), "user");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal("hello", await read.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var (_, url) = await host.TicketAndUrl(folder, "new.txt", null);
        using var upload = host.Request(HttpMethod.Put, url, "user");
        upload.Headers.Add("X-Upload", "1");
        upload.Content = new ByteArrayContent("written"u8.ToArray());
        var put = await host.Client.SendAsync(upload, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var saved = await host.Storage.Inner.List(host.Storage.Inner.Root, new ListQuery(), TestContext.Current.CancellationToken);
        Assert.Contains(saved.Items, item => item.Name == "new.txt");
    }

    [Fact]
    public async Task GetSetsNosniffAndSandboxAndInlineOnlyForTextAndPng()
    {
        await using var host = await StorageContentHost.Start();
        var html = host.Storage.Inner.AddFile(host.Storage.Inner.Root, "page.html", "<html>"u8);
        var png = host.Storage.Inner.AddFile(host.Storage.Inner.Root, "pic.png", "png"u8);
        var text = host.Storage.Inner.AddFile(host.Storage.Inner.Root, "note.txt", "hello"u8);

        var page = await host.Send(HttpMethod.Get, host.Item(html.Value), "user");
        var image = await host.Send(HttpMethod.Get, host.Item(png.Value), "user");
        var note = await host.Send(HttpMethod.Get, host.Item(text.Value), "user");

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal("nosniff", host.Header(page, "X-Content-Type-Options"));
        Assert.Equal("sandbox", host.Header(page, "Content-Security-Policy"));
        Assert.Contains("attachment", host.Header(page, "Content-Disposition"), StringComparison.Ordinal);
        Assert.Contains("inline", host.Header(image, "Content-Disposition"), StringComparison.Ordinal);
        Assert.Contains("inline", host.Header(note, "Content-Disposition"), StringComparison.Ordinal);
        Assert.Equal("hello", await note.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SeekableRangeReturns206()
    {
        await using var host = await StorageContentHost.Start();
        var file = host.Storage.Inner.AddFile(host.Storage.Inner.Root, "range.bin", "0123456789abcdefghij"u8);
        using var request = host.Request(HttpMethod.Get, host.Item(file.Value), "user");
        request.Headers.Range = new RangeHeaderValue(0, 9);
        var response = await host.Client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
        var bytes = await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
        Assert.Equal(10, bytes.Length);
        Assert.Equal("0123456789", Encoding.ASCII.GetString(bytes));
    }

    [Fact]
    public async Task NonSeekableRangeReadsTheSlice()
    {
        await using var host = await StorageContentHost.Start();
        host.Storage.Inner.Seekable = false;
        var file = host.Storage.Inner.AddFile(host.Storage.Inner.Root, "range.bin", "0123456789abcdefghij"u8);
        using var request = host.Request(HttpMethod.Get, host.Item(file.Value), "user");
        request.Headers.Range = new RangeHeaderValue(0, 9);
        var response = await host.Client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
        Assert.Equal(10, (await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken)).Length);
        Assert.Equal(0, host.Storage.LastRead?.Offset);
        Assert.Equal(10, host.Storage.LastRead?.Length);
    }

    [Fact]
    public async Task PutWithoutTheHeaderOrATicketIs403()
    {
        await using var host = await StorageContentHost.Start();
        var folder = host.Storage.Inner.Root.Value;
        using var bare = host.Request(HttpMethod.Put, host.Content(folder, "a.txt"), "user");
        bare.Content = new ByteArrayContent("hi"u8.ToArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.SendAsync(bare, TestContext.Current.CancellationToken)).StatusCode);

        using var headerOnly = host.Request(HttpMethod.Put, host.Content(folder, "a.txt"), "user");
        headerOnly.Headers.Add("X-Upload", "1");
        headerOnly.Content = new ByteArrayContent("hi"u8.ToArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.SendAsync(headerOnly, TestContext.Current.CancellationToken)).StatusCode);

        var ticket = await host.Ticket(folder, "a.txt", null);
        host.Clock.Now += TimeSpan.FromMinutes(11);
        using var expired = host.Upload(host.Content(folder, "a.txt"), ticket, "late"u8.ToArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.SendAsync(expired, TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task PutStreamsFiveMegabytesInChunks()
    {
        await using var host = await StorageContentHost.Start();
        var folder = host.Storage.Inner.Root.Value;
        var ticket = await host.Ticket(folder, "big.bin", null);
        var payload = new byte[5 * 1024 * 1024];
        payload[0] = 1;
        payload[^1] = 2;
        using var request = host.Upload(host.Content(folder, "big.bin"), ticket, payload);
        var response = await host.Client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.InRange(host.Storage.MaxWrite, 1, StorageContentGateway.CopyBuffer);
        var saved = await host.Storage.Inner.List(host.Storage.Inner.Root, new ListQuery(), TestContext.Current.CancellationToken);
        var file = Assert.Single(saved.Items, item => item.Name == "big.bin");
        Assert.Equal(payload.Length, file.Size);
    }

    [Fact]
    public async Task PutOverTheLimitIs413WithNoStorageCall()
    {
        await using var host = await StorageContentHost.Start();
        var raw = await host.Raw(host.Content(host.Storage.Inner.Root.Value, "huge.bin"), StorageContentGateway.MaxBytes + 1);
        Assert.Contains("413", raw, StringComparison.Ordinal);
        Assert.Contains("File is too large.", raw, StringComparison.Ordinal);
        Assert.Empty(host.Storage.Inner.Calls);
    }

    [Fact]
    public async Task AbortedPutRemovesThePartialAndRecordsFailure()
    {
        await using var host = await StorageContentHost.Start();
        var folder = host.Storage.Inner.Root.Value;
        var ticket = await host.Ticket(folder, "cut.bin", null);
        using var request = host.Upload(host.Content(folder, "cut.bin"), ticket, "partial"u8.ToArray());
        request.Headers.Add("X-Test-Abort", "1");
        var response = await host.Client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(host.Uploads.Done, done => done.Result is OperationResult.Failed { Code: "aborted" });
        Assert.True(host.Storage.Aborts >= 1);
        var saved = await host.Storage.Inner.List(host.Storage.Inner.Root, new ListQuery(), TestContext.Current.CancellationToken);
        Assert.DoesNotContain(saved.Items, item => item.Name == "cut.bin");
    }

    [Fact]
    public async Task DeniedExpiredOrMismatchedPlanTicketsAre403()
    {
        await using var host = await StorageContentHost.Start();
        _ = host.Storage.Inner.AddFile(host.Storage.Inner.Root, "notes.txt", "hello"u8);
        var folder = host.Storage.Inner.Root.Value;
        await AssertPlanDeniedAsync(host, folder);
        await AssertPlanExpiredAsync(host, folder);

        var approved = host.Book.Park("b1", StorageContentHost.Key, host.Storage.Inner.Root, "notes.txt");
        host.Book.MarkStarted(approved.PlanId);
        Assert.True(host.Book.Approve(approved.PlanId, DigitalBrain.Testing.TestCallers.Owner()));
        var ticket = await host.Ticket(folder, "notes.txt", approved.PlanId);
        using var mismatch = host.Upload(host.Content(folder, "other.txt"), ticket, "z"u8.ToArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.SendAsync(mismatch, TestContext.Current.CancellationToken)).StatusCode);
    }

    private static async Task AssertPlanDeniedAsync(StorageContentHost host, string folder)
    {
        var plain = await host.Ticket(folder, "notes.txt", null);
        using var conflict = host.Upload(host.Content(folder, "notes.txt"), plain, "x"u8.ToArray());
        var rejected = await host.Client.SendAsync(conflict, TestContext.Current.CancellationToken);
        using var json = JsonDocument.Parse(await rejected.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var deniedId = json.RootElement.GetProperty("planId").GetString()!;
        host.Book.Deny(deniedId);
        var denied = await host.Send(HttpMethod.Post, host.TicketPath(folder, "notes.txt", deniedId), "user");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal("Nothing was changed.", await denied.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    private static async Task AssertPlanExpiredAsync(StorageContentHost host, string folder)
    {
        var again = await host.Ticket(folder, "notes.txt", null);
        using var second = host.Upload(host.Content(folder, "notes.txt"), again, "y"u8.ToArray());
        var secondConflict = await host.Client.SendAsync(second, TestContext.Current.CancellationToken);
        using var secondJson = JsonDocument.Parse(await secondConflict.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var expiredId = secondJson.RootElement.GetProperty("planId").GetString()!;
        host.Book.Expire(expiredId);
        using var expiredTicket = host.Request(HttpMethod.Post, host.TicketPath(folder, "notes.txt", expiredId), "user");
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.SendAsync(expiredTicket, TestContext.Current.CancellationToken)).StatusCode);
    }
}
