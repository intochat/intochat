using System.Net;
using System.Text;
using IntoChat.Connector.GoogleDrive;
using Xunit;

namespace IntoChat.Tests.Unit.Connectors;

public sealed class GoogleDriveConnectorTests
{
    [Fact]
    public void Descriptor_HasNoBrokenMcpEndpointAndDeclaresAllowedEgressHostsAndSecrets()
    {
        var descriptor = GoogleDriveSoftware.Descriptor;
        Assert.Null(descriptor.Mcp);
        Assert.Contains("www.googleapis.com", descriptor.AllowedEgressSniHosts);
        Assert.Contains("oauth2.googleapis.com", descriptor.AllowedEgressSniHosts);
        Assert.Contains(descriptor.Secrets, s => s.Key == "oauth_token");
    }

    [Fact]
    public async Task ListFilesAsync_CallsDriveRestV3Endpoint()
    {
        HttpRequestMessage? captured = null;
        var handler = new StubHandler(req =>
        {
            captured = req;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"files":[{"id":"f1","name":"doc.txt"}]}""", Encoding.UTF8, "application/json"),
            };
        });
        using var http = new HttpClient(handler);
        var client = new GoogleDriveClient(http);

        var result = await client.ListFilesAsync("name contains 'doc'", TestContext.Current.CancellationToken);

        Assert.Contains("\"id\":\"f1\"", result, StringComparison.Ordinal);
        Assert.NotNull(captured);
        Assert.Equal("www.googleapis.com", captured.RequestUri?.Host);
        Assert.Contains("/drive/v3/files", captured.RequestUri?.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DownloadToWorkspaceAsync_ConfinesPathAndWritesBytes()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ic-gdrive-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent("hello-drive"u8.ToArray()),
            });
            using var http = new HttpClient(handler);
            var client = new GoogleDriveClient(http, tempRoot);

            var info = await client.DownloadToWorkspaceAsync("file-42", "sub/notes.txt", TestContext.Current.CancellationToken);

            Assert.Equal("file-42", info.FileId);
            Assert.Equal("notes.txt", info.Name);
            Assert.NotNull(info.WorkspacePath);
            Assert.Equal("hello-drive", await File.ReadAllTextAsync(info.WorkspacePath, TestContext.Current.CancellationToken));

            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => client.DownloadToWorkspaceAsync("file-42", "../escape.txt", TestContext.Current.CancellationToken));
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task UploadCopyAsync_SendsMultipartRelatedRequestAndParsesResponse()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ic-gdrive-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var sourceFile = Path.Combine(tempRoot, "report.txt");
            await File.WriteAllTextAsync(sourceFile, "payload-body", TestContext.Current.CancellationToken);

            string? capturedContentType = null;
            Uri? capturedUri = null;
            var handler = new StubHandler(req =>
            {
                capturedUri = req.RequestUri;
                capturedContentType = req.Content?.Headers.ContentType?.MediaType;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"id":"new-99","name":"report-copy.txt","mimeType":"text/plain"}""", Encoding.UTF8, "application/json"),
                };
            });
            using var http = new HttpClient(handler);
            var client = new GoogleDriveClient(http, tempRoot);

            var info = await client.UploadCopyAsync("report.txt", "report-copy.txt", "folder-1", TestContext.Current.CancellationToken);

            Assert.Equal("new-99", info.FileId);
            Assert.Equal("report-copy.txt", info.Name);
            Assert.Equal("text/plain", info.MimeType);
            Assert.Equal("multipart/related", capturedContentType);
            Assert.Contains("uploadType=multipart", capturedUri?.Query, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
