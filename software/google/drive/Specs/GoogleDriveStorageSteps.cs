using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Google.Software.Drive.Contracts;
using Google.Software.Drive.Internal;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Secrets;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Storage;
using IntoChat.Secrets;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Reqnroll;
using Xunit;

namespace Google.Software.Drive.Specs;

[Binding]
public sealed class GoogleDriveStorageSteps : IAsyncDisposable
{
    private const string StrategyContent = "Decision: Ship single-csproj software packages in Q1.";
    private SoftwareTestHarness<GoogleDriveSoftware>? _harness;
    private FakeGoogleDriveHandler? _handler;
    private IReadOnlyList<Item>? _roots;
    private Content? _lastContent;
    private Exception? _lastException;

    private IStorage Drive => _harness!.Get<IGoogleDriveStorage>();

    [Given(@"""(.*)"" boots GoogleDriveSoftware with OAuth secret slot ""(.*)"" configured")]
    public async Task GivenBootsGoogleDrive(string user, string slot)
    {
        _handler = new FakeGoogleDriveHandler(slot, configured: true);
        _harness = await SoftwareTestHarness<GoogleDriveSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user,
            configureFakes: services =>
            {
                services.AddSingleton(_handler);
                services.AddHttpClient<GoogleDriveApiClient>()
                    .ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<FakeGoogleDriveHandler>());
            });
    }

    [Given(@"""(.*)"" revokes secret slot ""(.*)""")]
    public void GivenRevokesSecretSlot(string _, string slot)
    {
        Assert.NotNull(_handler);
        _handler!.Revoke(slot);
    }

    [When(@"""(.*)"" lists roots of ""(.*)""")]
    public async Task WhenListsRoots(string _, string __)
    {
        _lastException = null;
        try
        {
            _roots = await Drive.Roots();
        }
        catch (SecretNotConfiguredException ex)
        {
            _lastException = ex;
        }
    }

    [When(@"reads bytes (\d+)\.\.(\d+) of file ""(.*)"" from ""(.*)""")]
    public async Task WhenReadsByteRange(long start, long end, string fileName, string _)
    {
        Assert.NotNull(_roots);
        Assert.NotEmpty(_roots!);

        var page = await Drive.List(new ItemId("Board"), new ListQuery(PageSize: 10));
        var file = Assert.Single(page.Items, item => item.Name == fileName);
        _lastContent = await Drive.Read(file.Id, new ByteRange(start, end - start + 1));
    }

    [Then(@"the returned content matches the exact (\d+)-byte range with media type ""(.*)""")]
    public void ThenContentMatchesRange(int expectedLength, string expectedMediaType)
    {
        Assert.NotNull(_lastContent);
        Assert.Equal(expectedLength, _lastContent!.Bytes.Length);
        Assert.Equal(expectedMediaType, _lastContent.MediaType);
        var expectedText = StrategyContent[..expectedLength];
        Assert.Equal(expectedText, Encoding.UTF8.GetString(_lastContent.Bytes.Span));
    }

    [When(@"""(.*)"" writes ""(.*)"" to ""(.*)""")]
    public async Task WhenWritesFile(string _, string text, string uri)
    {
        var relativePath = uri.Replace("storage://gdrive/", string.Empty, StringComparison.OrdinalIgnoreCase);
        var folder = Path.GetDirectoryName(relativePath)?.Replace('\\', '/') ?? string.Empty;
        var fileName = Path.GetFileName(relativePath);
        var plan = WritePlan.WriteFile(new ItemId(folder), fileName, Encoding.UTF8.GetBytes(text), ConflictPolicy.Overwrite);
        var opId = await Drive.Write(plan);
        Assert.False(string.IsNullOrWhiteSpace(opId.Value));
    }

    [Then(@"a ""storage\.item\.changed"" signal is emitted for URI ""(.*)""")]
    public void ThenStorageItemChangedEmitted(string expectedUri)
        => Assert.Contains(
            _harness!.EmittedSignals<StorageItemChanged>(),
            s => string.Equals(s.Uri.Value, expectedUri, StringComparison.OrdinalIgnoreCase));

    [Then(@"the call fails with SecretNotConfiguredException for slot ""(.*)""")]
    public void ThenFailsWithSecretNotConfigured(string expectedSlot)
    {
        var ex = Assert.IsType<SecretNotConfiguredException>(_lastException);
        Assert.Contains(expectedSlot, ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Then(@"GoogleDriveSoftware exposes Files settings contributor and brand asset ""(.*)""")]
    public async Task ThenExposesSettingsAndConnector(string expectedBrandAsset)
    {
        var contributor = new GoogleDriveSettingsContributor();
        var schema = contributor.DescribeSettings();
        Assert.Equal(SettingsSectionId.Files, schema.Section);
        Assert.NotNull(schema.SecretSlots);
        Assert.Contains(schema.SecretSlots!, static s => s.SecretName == "oauth_token");

        var descriptor = await contributor.DescribeConnectorAsync();
        Assert.Equal("google-drive", descriptor.Id);
        Assert.Equal(expectedBrandAsset, descriptor.BrandAsset);
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }

    private sealed class FakeGoogleDriveHandler(string slotName, bool configured) : HttpMessageHandler
    {
        private bool _configured = configured;

        public void Revoke(string slot)
        {
            if (string.Equals(slot, slotName, StringComparison.Ordinal))
            {
                _configured = false;
            }
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (!_configured)
            {
                throw new SecretNotConfiguredException(slotName, "Google Drive OAuth Token");
            }

            var uri = request.RequestUri?.ToString() ?? string.Empty;
            if (request.Method == HttpMethod.Get && uri.Contains("files/root", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse("""{"id":"root","name":"My Drive","mimeType":"application/vnd.google-apps.folder"}"""));
            }

            if (request.Method == HttpMethod.Get && uri.Contains("files?q=", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse("""{"files":[{"id":"Board/Q4-Strategy.md","name":"Q4-Strategy.md","mimeType":"text/markdown","size":"53"}]}"""));
            }

            if (request.Method == HttpMethod.Get && uri.Contains("alt=media", StringComparison.Ordinal))
            {
                var allBytes = Encoding.UTF8.GetBytes(StrategyContent);
                byte[] slice = allBytes;
                if (request.Headers.Range?.Ranges.FirstOrDefault() is { From: { } from, To: { } to })
                {
                    var len = (int)(to - from + 1);
                    slice = allBytes.AsSpan((int)from, len).ToArray();
                }

                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(slice),
                };
                resp.Content.Headers.ContentType = new MediaTypeHeaderValue("text/markdown");
                resp.Content.Headers.ContentRange = new ContentRangeHeaderValue(0, slice.Length - 1, allBytes.Length);
                return Task.FromResult(resp);
            }

            if (request.Method == HttpMethod.Post && uri.Contains("uploadType=media", StringComparison.Ordinal))
            {
                var nameParam = Uri.UnescapeDataString(uri.Split("name=")[1]);
                return Task.FromResult(JsonResponse($"{{\"id\":\"{nameParam}\",\"name\":\"{Path.GetFileName(nameParam)}\",\"mimeType\":\"text/markdown\"}}"));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage JsonResponse(string json)
            => new(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
    }
}
