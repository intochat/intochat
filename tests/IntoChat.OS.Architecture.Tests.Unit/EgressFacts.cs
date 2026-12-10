using System.Text.RegularExpressions;

namespace IntoChat.OS.Architecture.Tests.Unit;

// IEgress (framework/src/DigitalBrain/Capabilities/Http) is the only source of outbound HTTP clients: a named client is declared
// with an EgressPolicy (AddEgressClient / WithEgress), and its handler follows no redirect, uses no proxy and vets every
// connection. A raw client, handler, websocket or AddHttpClient registration outside it is how an unguarded fetcher ships, so
// they are counted: the sites that predate IEgress form a cap that only goes down (OWED.md), and a new one fails this fact.
public sealed partial class EgressFacts
{
    // Raw outbound sites in src and framework/src outside the exemptions. Lower it when a site moves onto IEgress.
    internal const int RawSitesCap = 40;

    // Where a raw site is the point, not a gap. The framework's own source root is the one owner of the
    // "framework/src" prefix these keys carry.
    internal static readonly IReadOnlyDictionary<string, string> Exemptions = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [FrameworkPath("DigitalBrain/Capabilities/Http") + "/"] = "IEgress itself: the one place an outbound handler and client are built.",
        [FrameworkPath("DigitalBrain.Testing") + "/"] = "Test infrastructure: HandlerEgress stands a stub handler in for the network.",
        [FrameworkPath("DigitalBrain/Capabilities/Compute/Metering/MeteredHttpClients.cs")] = "Registers a metered name; WithEgress puts it under a policy.",
    };

    // IHttpClientFactory.CreateClient calls outside IEgress: a factory hands any name a client, declared or not, so each one is a
    // client that may carry no policy. They move to IEgress.Client (which refuses an undeclared name) and the cap goes down.
    internal const int FactoryClientsCap = 19;

    // The one OS file that may name the person's own machine: it derives the host from the bind policy (BindPolicy.IsLocal).
    internal static readonly string OwnMachineDoor = Repository.SourceFolder + "/IntoChat.OS.ServiceDefaults/ServiceDefaults/EgressHosting.cs";

    private const string OwedFile = "OWED.md";

    [Fact]
    public void FactoryClientsStayAtOrBelowTheCap()
    {
        var sites = SourceFiles(Repository.Root)
            .Select(path => (File: Relative(Repository.Root, path), Count: File.ReadLines(path).Sum(CountFactoryClient)))
            .Where(site => site.Count > 0 && !Exemptions.Keys.Any(exempt => site.File.StartsWith(exempt, StringComparison.Ordinal)))
            .OrderBy(site => site.File, StringComparer.Ordinal)
            .ToList();
        var count = sites.Sum(site => site.Count);
        var listing = string.Join('\n', sites.Select(site => $"  {site.File} ({site.Count})"));
        Assert.True(count <= FactoryClientsCap,
            $"IHttpClientFactory.CreateClient calls are {count}, above the cap {FactoryClientsCap}. Take a declared client from IEgress.Client instead:\n{listing}");
        Assert.True(count >= FactoryClientsCap,
            $"IHttpClientFactory.CreateClient calls are {count}, below the cap {FactoryClientsCap}; lower EgressFacts.FactoryClientsCap to {count} (and the OWED.md line):\n{listing}");
    }

    [Fact]
    public void OnlyTheBindPolicyNamesThePersonsOwnMachine()
    {
        var offenders = SourceFiles(Repository.Root)
            .Select(path => Relative(Repository.Root, path))
            .Where(file => file != OwnMachineDoor && !OwnMachineExempt.Any(exempt => file.StartsWith(exempt, StringComparison.Ordinal)))
            .Where(file => OwnMachine().IsMatch(File.ReadAllText(Path.Combine(Repository.Root, file))))
            .ToArray();
        Assert.True(offenders.Length == 0,
            "Loopback reach comes from the bind policy only (EgressHosting.HostOf / AddOsEgressHost); these name EgressHost.OwnMachine or call AddEgressHost themselves:\n"
            + string.Join('\n', offenders));
    }

    [Theory]
    [InlineData("using var client = clients.CreateClient(Name);", 1)]
    [InlineData("sp.GetRequiredService<IHttpClientFactory>().CreateClient(\"x\"),", 1)]
    [InlineData("var http = _httpFactory.CreateClient(Name);", 1)]
    [InlineData("using var client = egress.Client(Name);", 0)]
    [InlineData("client ??= await catalog.CreateClient(plan.ScopeId, resolved, ct);", 0)]
    [InlineData("return new BraveSearch(WebSearchNeuron.CreateClient(clients), key);", 0)]
    [InlineData("using var client = subcatalog.CreateClient(Name);", 1)]
    [InlineData("using var client = myegress.CreateClient(Name);", 1)]
    [InlineData("using var client = _catalog.CreateClient(Name);", 0)]
    public void TheFactoryCounterFlagsAFactoryClient(string line, int expected) => Assert.Equal(expected, CountFactoryClient(line));

    [Theory]
    [InlineData("services.AddEgressHost(loopbackReachable: true);", true)]
    [InlineData("var host = EgressHost.OwnMachine;", true)]
    [InlineData("services.AddOsEgressHost(configuration);", false)]
    [InlineData("var host = EgressHost.Hosted;", false)]
    public void TheOwnMachineRuleFlagsAPickedHost(string line, bool flagged) => Assert.Equal(flagged, OwnMachine().IsMatch(line));

    private static readonly string[] OwnMachineExempt = [FrameworkPath("DigitalBrain/Capabilities/Http") + "/", FrameworkPath("DigitalBrain.Testing") + "/"];

    internal static int CountFactoryClient(string line)
        => line.TrimStart().StartsWith("//", StringComparison.Ordinal) ? 0 : FactoryClient().Matches(line).Count;

    // A CreateClient call whose receiver is not a model catalog, an egress or the web search helper.
    // Receivers are matched whole: a model catalog (`catalog`, `_catalog`) and the web search helper, nothing that merely ends so.
    [GeneratedRegex(@"(?<!(?<![\w.])_?catalog\??)(?<!(?<![\w.])WebSearchNeuron)\.CreateClient\(", RegexOptions.CultureInvariant)]
    private static partial Regex FactoryClient();

    [GeneratedRegex(@"\bnew\s+ClientWebSocket\b|\bClientWebSocket\s+\w+\s*=\s*new\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex NewWebSocket();

    [GeneratedRegex(@"\b(?:egress|Egress|_egress)\.Client\(", RegexOptions.CultureInvariant)]
    private static partial Regex EgressInvoker();

    [GeneratedRegex(@"\.ConnectAsync\(\s*[\w.]+\s*,\s*invoker\s*,", RegexOptions.CultureInvariant)]
    private static partial Regex InvokerDial();

    [GeneratedRegex(@"\bEgressHost\.OwnMachine\b|\.AddEgressHost\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex OwnMachine();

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
        Assert.Contains("`EgressFacts.FactoryClientsCap`", owed, StringComparison.Ordinal);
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
            .Select(path => (File: Relative(root, path), Count: CountFile(File.ReadAllText(path))))
            .Where(site => site.Count > 0 && !Exemptions.Keys.Any(exempt => site.File.StartsWith(exempt, StringComparison.Ordinal)))
            .OrderBy(site => site.File, StringComparer.Ordinal)
            .ToList();

    // A file's raw sites. A websocket the file dials through an egress client (one `egress.Client(...)` invoker passed to
    // ConnectAsync, as GeminiLiveRealtimeClient does) is vetted at the dial, so each such dial excuses one `new ClientWebSocket`;
    // every other raw form in the file still counts.
    internal static int CountFile(string text)
    {
        var lines = text.Split('\n');
        var raw = lines.Sum(Count);
        var sockets = lines.Count(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal) && NewWebSocket().IsMatch(line));
        var dialled = Math.Min(EgressInvoker().Matches(text).Count, InvokerDial().Matches(text).Count);
        return raw - Math.Min(sockets, dialled);
    }

    [Theory]
    [InlineData("using var invoker = egress.Client(Name);\nvar ws = new ClientWebSocket();\nawait ws.ConnectAsync(endpoint, invoker, ct);", 0)]
    [InlineData("var ws = new ClientWebSocket();\nawait ws.ConnectAsync(endpoint, ct);", 1)]
    [InlineData("using var invoker = egress.Client(Name);\nvar ws = new ClientWebSocket();\nvar other = new ClientWebSocket();\nawait ws.ConnectAsync(endpoint, invoker, ct);", 1)]
    [InlineData("using var invoker = egress.Client(Name);\nvar ws = new ClientWebSocket();\nawait ws.ConnectAsync(endpoint, invoker, ct);\nvar http = new HttpClient();", 1)]
    public void OnlyAWebsocketDialledThroughEgressIsExcused(string text, int expected) => Assert.Equal(expected, CountFile(text));

    internal static int Count(string line)
        => line.TrimStart().StartsWith("//", StringComparison.Ordinal) ? 0 : RawSite().Matches(line).Count;

    private static IEnumerable<string> SourceFiles(string root)
        => new[] { Path.Combine(root, Repository.SourceFolder), Path.Combine(root, Repository.FrameworkDirectory, Repository.SourceFolder) }
            .Where(Directory.Exists)
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            .Where(path => !Relative(root, path).Split('/').Any(part => part is "obj" or "bin"));

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    // A path under the framework's source root, spelled the way Relative(root, ...) spells the files it is
    // compared with, so the exemption keys follow the tree instead of restating it.
    private static string FrameworkPath(string relative)
        => Relative(Repository.Root, Path.Combine(Repository.FrameworkSourceRoot, relative));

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
