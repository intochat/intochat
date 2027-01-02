using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Sdk.Connectors.Http;
using Zaneris.Software.Passenger.Internal;

namespace Zaneris.Software.Passenger.Specs;

/// <summary>Stands in for GitHub: serves one small Passenger release and counts how often it is fetched.</summary>
internal sealed class PassengerDownloads : HttpMessageHandler, IEgress
{
    private readonly byte[] _archive = Archive();
    private int _count;

    public PassengerRelease Release => new("Passenger-test.zip", Convert.ToHexStringLower(SHA256.HashData(_archive)), "Passenger.app/Contents/MacOS/Passenger");

    public int Count => _count;

    /// <summary>Answers the first fetch instead of the release.</summary>
    public HttpResponseMessage? FirstReply { get; set; }

    public HttpClient Client(string name) => new(this, disposeHandler: false);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => Task.FromResult(Interlocked.Increment(ref _count) == 1 && FirstReply is { } reply
            ? reply
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(_archive) });

    private static byte[] Archive()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var entry = zip.CreateEntry("Passenger/Passenger.app/Contents/MacOS/Passenger").Open();
            entry.Write(Encoding.UTF8.GetBytes("run me"));
        }

        return buffer.ToArray();
    }
}
