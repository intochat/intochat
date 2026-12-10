using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.OS.Architecture.Tests.Unit;

// A fact that passes on a second try hides the race it lost. Flaky facts are root-caused with a deterministic seam
// (a gate, a counted signal, a fake clock), never retried, skipped or given a longer wait; the list of exceptions is closed at zero.
// The same rule holds for product code: a loop that delays and tries again hides the failure it lost, so a site that
// still retries is named here with its owner and the list only shrinks.
public sealed partial class NoRetryFacts
{
    [GeneratedRegex(@"\[\s*(?:Retry\w*|\w*RetryFact|\w*RetryTheory)\b|\[\s*(?:Fact|Theory)\s*\([^\]]*\bSkip\s*=")]
    private static partial Regex Retried();

    [Fact]
    public void NoTestIsRetriedOrSkipped()
    {
        var problems = new List<string>();
        foreach (var project in Repository.TestProjects())
        {
            foreach (var file in Repository.SourceFiles(project.Directory, "*.cs", path => !path.EndsWith("NoRetryFacts.cs", StringComparison.Ordinal)))
            {
                var text = SyntaxCache.ReadText(file);
                if (Retried().IsMatch(text)) { problems.Add(Repository.Relative(file)); }
            }
        }
        Assert.True(problems.Count == 0, "Root-cause the flake instead of retrying or skipping it:\n" + string.Join('\n', problems));
    }

    // House Rule #22: tests never silently `return;` after an OperatingSystem / IsOSPlatform guard; use Assert.SkipUnless/SkipWhen so the skip is reported.
    [Fact]
    public void NoTestSilentlyReturnsOnOsPlatformCheck()
    {
        var offenders = new List<string>();
        foreach (var project in Repository.TestProjects())
        {
            foreach (var file in Repository.SourceFiles(project.Directory, "*.cs", path => !path.EndsWith("NoRetryFacts.cs", StringComparison.Ordinal)))
            {
                var text = SyntaxCache.ReadText(file);
                if (!text.Contains("OperatingSystem.Is", StringComparison.Ordinal)
                    && !text.Contains("RuntimeInformation.IsOSPlatform", StringComparison.Ordinal))
                {
                    continue;
                }
                foreach (var line in FindSilentOsReturnLines(SyntaxCache.Get(file).Root))
                {
                    offenders.Add($"{Repository.ProjectKey(file)}:{line}");
                }
            }
        }
        Assert.True(offenders.Count == 0,
            "A test must never silently return on an OS platform guard; call Assert.SkipUnless/Assert.SkipWhen:\n" + string.Join('\n', offenders));
    }

    internal sealed record RetrySite(string Path, int Line, string Shape);

    private sealed record AllowedSite(string Path, int Line, string Owner);

    // Startup adapters and synchronous platform seams that retry today. Each is owed to the theme that replaces it with
    // a one-shot attempt whose failure is reported, not re-polled.
    private static readonly AllowedSite[] AllowedSites =
    [
        new("src/Modules/Roslyn/Workspace/WorkspaceWarmup.cs", 98,
            "The silo's first solution open retries while Roslyn warms up; owner: workspace theme."),
        new("src/Modules/Plugins/Mcp/McpServersBootstrap.cs", 227,
            "MCP server discovery retries while the silo warms up; owner: plugins theme."),
        new("src/Modules/Plugins/Google/Gmail/Provider/GmailApi.cs", 127,
            "A retryable Gmail failure waits once and tries again; owner: plugins theme."),
        new("src/Modules/Plugins/Webhooks/CloudflaredTunnel.cs", 144,
            "The tunnel restarts cloudflared after it exits; owner: webhooks theme."),
        new("src/Modules/Infrastructure/Windows/LocalWindowsDeviceBootstrap.cs", 207,
            "Windows device auto-enrollment retries while the silo warms up; owner: devices theme."),
        new("src/Components/Aspire/Neurons/Bridge/AspireBridgeClient.cs", 61,
            "The AppHost bridge reconnects while the local AppHost starts; owner: Aspire component theme."),
        new("src/IntoChat.OS.AppHost/Hosting/Modules/Flutter/FlutterVmService.cs", 44,
            "The AppHost waits for the dev-only Flutter VM service to come up; owner: AppHost theme."),
        new("src/IntoChat.OS.Client/Brain.cs", 261,
            "The client resumes its event stream after the kernel goes away; owner: OS client theme."),
        new("src/IntoChat.OS.Desktop/DesktopBootstrap.Enroll.cs", 280,
            "Desktop enrollment retries while the kernel starts; owner: desktop bootstrap theme."),
        new("src/IntoChat.OS.Desktop/IntoChat.OS.Desktop.cs", 171,
            "The desktop re-checks its shutdown state while the kernel drains; owner: desktop theme."),
        new("src/IntoChat.OS.Host/Execution/WindowsAppContainerRunner.cs", 702,
            "A synchronous Win32 file operation retries on another process's write; owner: sandbox isolation theme."),
        new("src/IntoChat.OS.Kernel/Platform/BrainRelayTransportHosting.cs", 768,
            "The relay restarts its watch loop after a transport failure; owner: kernel platform theme."),
        new("src/IntoChat.OS.Kernel/Composition/Cluster/ClusterMembershipFeed.cs", 66,
            "The cluster feed re-subscribes after the membership stream fails; owner: kernel composition theme."),
        new("src/IntoChat.OS.Kernel/Sandbox/HttpSandboxWorkerClient.cs", 153,
            "The remote sandbox worker retries while the container starts; owner: sandbox isolation theme."),
        new("src/IntoChat.OS.Kernel/Sandbox/LocalConfinedSandboxHost.cs", 633,
            "A synchronous file operation retries on another process's write; owner: sandbox isolation theme."),
        new("src/Modules/AI/Devices/Link/DeviceWorker.cs", 160,
            "The device poll loop backs off after a failed cloud call; owner: devices theme."),
        new("src/Modules/AI/Devices/Link/DeviceWorker.cs", 273,
            "The device heartbeat loop backs off after a failed beat; owner: devices theme."),
        new("src/Modules/AI/Devices/Link/DeviceWorker.cs", 367,
            "The device tunnel loop backs off after a failed poll; owner: devices theme."),
        new("src/Modules/AI/Devices/Runtimes/LlamaCpp/LlamaCppProcessHost.cs", 243,
            "The runtime polls llama-server health while it starts; owner: device runtime theme."),
        new("framework/src/DigitalBrain/Invocation/HttpBrainRelayClient.cs", 212,
            "The relay client reconnects its stream after a transport failure; owner: brain relay theme."),
        new("framework/src/DigitalBrain/Invocation/HttpBrainRelayClient.cs", 838,
            "The relay client backs off before redialling; owner: brain relay theme."),
        new("framework/src/DigitalBrain.Identity.Local/Machine/MachineId.cs", 77,
            "Reading the machine id file retries on another process's write; owner: identity storage theme."),
    ];

    [Fact]
    public void ProductionCodeDoesNotRetry()
    {
        var found = RetrySites();
        var unexpected = found
            .Where(site => !AllowedSites.Any(allowed => allowed.Path == site.Path && allowed.Line == site.Line))
            .Select(site => $"{site.Path}:{site.Line} ({site.Shape})")
            .ToArray();
        Assert.True(unexpected.Length == 0,
            "A production loop retries instead of reporting the failure once. Root-cause it, or name its owner in AllowedSites:"
            + Environment.NewLine + string.Join(Environment.NewLine, unexpected));

        var stale = AllowedSites
            .Where(allowed => !found.Any(site => allowed.Path == site.Path && allowed.Line == site.Line))
            .Select(allowed => $"{allowed.Path}:{allowed.Line}")
            .ToArray();
        Assert.True(stale.Length == 0,
            "The loop no longer retries; remove it from AllowedSites so the list only shrinks:"
            + Environment.NewLine + string.Join(Environment.NewLine, stale));
    }

    internal static RetrySite[] RetrySites()
        => new[] { Path.Combine(Repository.Root, "src"), Path.Combine(Repository.FrameworkRoot, "src") }
            .SelectMany(root => Repository.SourceFiles(root, "*.cs").Where(SyncOverAsyncFacts.IsProductSource))
            .SelectMany(path => FindRetrySites(SyntaxCache.Get(path).Root)
                .Select(site => site with { Path = Repository.Relative(path) }))
            .ToArray();

    internal static IReadOnlyList<RetrySite> FindRetrySites(string source)
        => FindRetrySites(CSharpSyntaxTree.ParseText(source).GetRoot());

    private static IReadOnlyList<RetrySite> FindRetrySites(SyntaxNode root)
    {
        var sites = new List<RetrySite>();
        var loops = new List<(SyntaxNode Node, StatementSyntax Body)>();
        loops.AddRange(root.DescendantNodes().OfType<ForStatementSyntax>().Select(loop => ((SyntaxNode)loop, loop.Statement)));
        loops.AddRange(root.DescendantNodes().OfType<WhileStatementSyntax>().Select(loop => ((SyntaxNode)loop, loop.Statement)));
        var flagged = new List<SyntaxNode>();
        foreach (var (loop, body) in loops)
        {
            // A loop that never catches its attempt is a cadence or a poll, not a retry.
            if (!body.DescendantNodes().OfType<CatchClauseSyntax>().Any()) { continue; }
            if (FirstDelay(body) is not { } delay) { continue; }
            sites.Add(new RetrySite("", Line(delay), "loop+delay"));
            flagged.Add(loop);
        }
        foreach (var clause in root.DescendantNodes().OfType<CatchClauseSyntax>())
        {
            // A catch inside an already-mentioned retry loop is the same site, not a second one.
            if (clause.Ancestors().Any(flagged.Contains)) { continue; }
            if (FirstDelay(clause.Block) is not { } delay) { continue; }
            sites.Add(new RetrySite("", Line(delay), "catch+delay"));
        }
        return sites.DistinctBy(site => site.Line).ToArray();
    }

    // A call that waits: Task.Delay, Thread.Sleep, or a local helper named for the wait (DelayOrWakeAsync).
    private static InvocationExpressionSyntax? FirstDelay(SyntaxNode node)
        => node.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(call => !IsInNestedScope(call, node))
            .FirstOrDefault(IsDelayCall);

    private static bool IsDelayCall(InvocationExpressionSyntax call)
    {
        var name = MethodName(call);
        if (name is null) { return false; }
        if (name == "Delay" && ReceiverName(call) is "Task" or "System.Threading.Tasks.Task") { return true; }
        if (name == "Sleep" && ReceiverName(call) is "Thread" or "System.Threading.Thread") { return true; }
        // A local helper that waits is named for it; a helper that only computes a delay (ComputeDelay) is not one.
        return name.EndsWith("Async", StringComparison.Ordinal)
            && (name.Contains("Delay", StringComparison.Ordinal)
                || name.Contains("Sleep", StringComparison.Ordinal)
                || name.Contains("Backoff", StringComparison.Ordinal)
                || name.Contains("Retry", StringComparison.Ordinal));
    }

    private static bool IsInNestedScope(SyntaxNode node, SyntaxNode root)
        => node.Ancestors().TakeWhile(ancestor => ancestor != root)
            .Any(ancestor => ancestor is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax);

    private static string? MethodName(InvocationExpressionSyntax call) => call.Expression switch
    {
        MemberAccessExpressionSyntax access => access.Name.Identifier.Text,
        MemberBindingExpressionSyntax binding => binding.Name.Identifier.Text,
        IdentifierNameSyntax name => name.Identifier.Text,
        _ => null,
    };

    private static string? ReceiverName(InvocationExpressionSyntax call)
        => call.Expression is MemberAccessExpressionSyntax access ? LastName(access.Expression) : null;

    private static string LastName(ExpressionSyntax expression)
        => expression switch
        {
            IdentifierNameSyntax id => id.Identifier.Text,
            MemberAccessExpressionSyntax access => access.Name.Identifier.Text,
            _ => expression.ToString(),
        };

    private static int Line(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

    internal static IReadOnlyList<int> FindSilentOsReturnLines(string source)
        => FindSilentOsReturnLines(CSharpSyntaxTree.ParseText(source).GetRoot());

    private static IReadOnlyList<int> FindSilentOsReturnLines(SyntaxNode root)
    {
        var lines = new List<int>();
        foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            var isTest = method.AttributeLists.SelectMany(list => list.Attributes)
                .Any(attr => SourceTypes.AttributeName(attr) is "Fact" or "Theory" or "SkippableFact" or "SkippableTheory");
            if (!isTest || method.Body is null) { continue; }
            foreach (var branch in method.Body.DescendantNodes().OfType<IfStatementSyntax>())
            {
                var cond = branch.Condition.ToString();
                if (!cond.Contains("OperatingSystem.Is", StringComparison.Ordinal)
                    && !cond.Contains("RuntimeInformation.IsOSPlatform", StringComparison.Ordinal))
                {
                    continue;
                }
                foreach (var ret in branch.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>())
                {
                    if (ret.Ancestors().TakeWhile(a => a != branch).Any(a => a is LambdaExpressionSyntax or LocalFunctionStatementSyntax))
                    {
                        continue;
                    }
                    var priorSkip = branch.Statement.DescendantNodes()
                        .OfType<InvocationExpressionSyntax>()
                        .Any(inv => inv.SpanStart < ret.SpanStart && inv.Expression.ToString().Contains("Assert.Skip", StringComparison.Ordinal));
                    if (!priorSkip)
                    {
                        lines.Add(ret.GetLocation().GetLineSpan().StartLinePosition.Line + 1);
                    }
                }
            }
        }
        return lines;
    }

    [Theory]
    [InlineData("[Retry(3)]", true)]
    [InlineData("[RetryFact(MaxRetries = 2)]", true)]
    [InlineData("[Fact(Skip = \"later\")]", true)]
    [InlineData("[Theory(Skip = \"later\")]", true)]
    [InlineData("[Fact(Timeout = 5000)]", false)]
    [InlineData("[Fact]", false)]
    public void ThePatternFlagsRetriesAndSkips(string source, bool flagged) => Assert.Equal(flagged, Retried().IsMatch(source));

    [Fact]
    public void TheOsGuardScannerFlagsSilentReturnsAndAllowsAssertSkip()
    {
        Assert.NotEmpty(FindSilentOsReturnLines("class C { [Fact] void T() { if (!OperatingSystem.IsWindows()) { return; } } }"));
        Assert.Empty(FindSilentOsReturnLines("class C { [Fact] void T() { Assert.SkipUnless(OperatingSystem.IsWindows(), \"win\"); } }"));
        Assert.Empty(FindSilentOsReturnLines("class C { [Fact] void T() { if (!OperatingSystem.IsWindows()) { Assert.Skip(\"win\"); return; } } }"));
    }

    [Fact]
    public void TheRetryScannerFindsLoopsAndCatchDelays()
    {
        Assert.NotEmpty(FindRetrySites("class C { async Task M() { while (true) { try { await WorkAsync(); } catch (Exception) { } await Task.Delay(10); } } }"));
        Assert.NotEmpty(FindRetrySites("class C { void M() { for (var i = 0; i < 3; i++) { try { } catch (Exception) { } Thread." + "Sleep(10); } } }"));
        Assert.NotEmpty(FindRetrySites("class C { async Task M() { try { } catch (Exception) { await WaitThenRetryAsync(); } } }"));
        Assert.Empty(FindRetrySites("class C { void M() { for (var i = 0; i < 3; i++) { Work(); } } }"));
        Assert.Empty(FindRetrySites("class C { async Task M() { await Task.Delay(10); } }"));
        Assert.Empty(FindRetrySites("class C { async Task M() { while (true) { await Task.Delay(10); await PollAsync(); } } }"));
        Assert.Empty(FindRetrySites("class C { async Task M() { while (true) { await PollAsync(); } } }"));
        Assert.Empty(FindRetrySites("class C { void M() { var delay = ComputeDelay(3); } }"));
    }
}
