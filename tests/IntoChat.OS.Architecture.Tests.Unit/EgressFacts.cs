using System.Text.RegularExpressions;

namespace IntoChat.OS.Architecture.Tests.Unit;

// IEgress (framework/src/DigitalBrain/Capabilities/Http) is the only source of outbound HTTP clients: a named client is declared
// with an EgressPolicy (AddEgressClient / WithEgress), and its handler follows no redirect, uses no proxy and vets every
// connection. A raw client, handler, websocket or AddHttpClient registration outside it is how an unguarded fetcher ships, so
// they are counted: the sites that predate IEgress form a cap that only goes down (OWED.md), and a new one fails this fact.
public sealed partial class EgressFacts
{
    // Raw outbound sites in src and framework/src outside the exemptions. Lower it when a site moves onto IEgress.
    internal const int RawSitesCap = 57;

    // Where a raw site is the point, not a gap.
    internal static readonly IReadOnlyDictionary<string, string> Exemptions = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["framework/src/DigitalBrain/Capabilities/Http/"] = "IEgress itself: the one place an outbound handler and client are built.",
        ["framework/src/DigitalBrain.Testing/"] = "Test infrastructure: HandlerEgress stands a stub handler in for the network.",
        ["framework/src/DigitalBrain/Capabilities/Compute/Metering/MeteredHttpClients.cs"] = "Registers a metered name; WithEgress puts it under a policy.",
        [ModuleFolderFacts.SourceFolder + "/Modules/AI/Voice/GeminiLiveRealtimeClient.cs"] = "The websocket dials through an IEgress client (ClientWebSocket.ConnectAsync with an invoker).",
    };

    private const string OwedFile = "OWED.md";

    [Fact]
    public void RawOutboundClientsStayAtOrBelowTheCap()
    {
        var sites = RawSites(Repository.Root);
        var message = RatchetFinding(sites, RawSitesCap);
        Assert.True(message is null, message);
    }

    [Fact]
    public void TheCapIsOwed()
    {
        var owed = File.ReadAllText(Path.Combine(Repository.Root, OwedFile));
        Assert.Contains("`EgressFacts.RawSitesCap`", owed, StringComparison.Ordinal);
    }

    [Fact]
    public void TheModuleHandlerBuildersAreGone()
    {
        var sources = string.Join('\n', SourceFiles(Repository.Root).Select(File.ReadAllText));
        Assert.DoesNotContain("VettedConnect.Handler(", sources, StringComparison.Ordinal);
        Assert.DoesNotContain("EmbedPolicy.Handler(", sources, StringComparison.Ordinal);
        Assert.DoesNotContain("CreateRemoteCallbackHandler(", sources, StringComparison.Ordinal);
        Assert.DoesNotContain("class McpTransport", sources, StringComparison.Ordinal);
        Assert.DoesNotContain("HostBoundHttp.Handler(", sources, StringComparison.Ordinal);
    }

    // Challengers: the counter must flag each raw form and pass a declared or exempt one.

    [Theory]
    [InlineData("var http = new HttpClient();")]
    [InlineData("using var http = new HttpClient(handler, disposeHandler: false);")]
    [InlineData("var handler = new SocketsHttpHandler { AllowAutoRedirect = false };")]
    [InlineData("var handler = new HttpClientHandler();")]
    [InlineData("var socket = new ClientWebSocket();")]
    [InlineData("private static readonly HttpClient Shared = new(handler);")]
    [InlineData("private readonly ClientWebSocket _socket = new();")]
    [InlineData("services.AddHttpClient(\"named\");")]
    [InlineData("services.AddHttpClient<Typed>();")]
    public void TheCounterFlagsARawSite(string line) => Assert.Equal(1, Count(line));

    [Theory]
    [InlineData("services.AddEgressClient(\"named\", EgressPolicy.Public);")]
    [InlineData("using var client = egress.Client(Name);")]
    [InlineData(".AddHttpClientInstrumentation()")]
    [InlineData("// new HttpClient() in a comment")]
    [InlineData("\"ClientWebSocket\",")]
    public void TheCounterPassesADeclaredSite(string line) => Assert.Equal(0, Count(line));

    [Fact]
    public void TheRatchetFlagsBothDirections()
    {
        Assert.NotNull(RatchetFinding([("a.cs", 2)], 1));
        Assert.NotNull(RatchetFinding([("a.cs", 1)], 2));
        Assert.Null(RatchetFinding([("a.cs", 2)], 2));
    }

    internal static List<(string File, int Count)> RawSites(string root)
        => SourceFiles(root)
            .Select(path => (File: Relative(root, path), Count: File.ReadLines(path).Sum(Count)))
            .Where(site => site.Count > 0 && !Exemptions.Keys.Any(exempt => site.File.StartsWith(exempt, StringComparison.Ordinal)))
            .OrderBy(site => site.File, StringComparer.Ordinal)
            .ToList();

    internal static int Count(string line)
        => line.TrimStart().StartsWith("//", StringComparison.Ordinal) ? 0 : RawSite().Matches(line).Count;

    private static IEnumerable<string> SourceFiles(string root)
        => new[] { Path.Combine(root, ModuleFolderFacts.SourceFolder), Path.Combine(root, Repository.FrameworkDirectory, ModuleFolderFacts.SourceFolder) }
            .Where(Directory.Exists)
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            .Where(path => !Relative(root, path).Split('/').Any(part => part is "obj" or "bin"));

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    private static string? RatchetFinding(IReadOnlyList<(string File, int Count)> sites, int cap)
    {
        var count = sites.Sum(site => site.Count);
        var listing = string.Join('\n', sites.Select(site => $"  {site.File} ({site.Count})"));
        return count > cap
            ? $"Raw outbound clients outside IEgress are {count}, above the cap {cap}. Declare the client with AddEgressClient and an EgressPolicy (Public, LoopbackAllowed or FixedHosts) and take it from IEgress:\n{listing}"
            : count < cap
                ? $"Raw outbound clients outside IEgress are {count}, below the cap {cap}; lower EgressFacts.RawSitesCap to {count} (and the OWED.md line) so the number only goes down."
                : null;
    }

    [GeneratedRegex(@"\bnew\s+(?:HttpClient|SocketsHttpHandler|HttpClientHandler|ClientWebSocket)\b|\b(?:HttpClient|SocketsHttpHandler|HttpClientHandler|ClientWebSocket)\s+\w+\s*(?:\{[^}]*\})?\s*=\s*new\s*\(|\.AddHttpClient\s*[<(]", RegexOptions.CultureInvariant)]
    private static partial Regex RawSite();
}
