using System.Text.RegularExpressions;

namespace IntoChat.OS.Architecture.Tests.Unit;

// Storage and shutdown wait for nothing on a thread: the brain log, its lease, the log registry and the drain are async end to end.
// The scan is the product source (src and framework/src), not a file list. A site that still blocks is named here with its
// owner; the list only shrinks, and the fact fails both when a new site appears and when a listed site is gone.
public sealed partial class SyncOverAsyncFacts
{
    internal sealed record Site(string Path, string Snippet);

    private sealed record AllowedSite(string Path, string Snippet, string Owner);

    // A task's Result read on the line that has just checked IsCompletedSuccessfully is a completed-task read, not a wait.
    // `.Result`/`.Wait` are matched on a task-shaped receiver (task / SomethingAsync()), not on a record member named
    // Result or a semaphore's Wait.
    [GeneratedRegex(@"\.GetAwaiter\(\)\s*\.GetResult\(\)|\b\w*[Tt]ask\w*\s*\.\s*(?:Wait|Result)\b|\b\w+Async\([^;\n]*\)\s*\.\s*(?:Wait|Result)\b|\bThread\.Sleep\(", RegexOptions.CultureInvariant)]
    private static partial Regex Blocking();

    // Sites that exist today. Each is owed to the theme that replaces the synchronous adapter with an await.
    private static readonly AllowedSite[] AllowedSites =
    [
        new("src/IntoChat.OS.Host/Execution/HostProcess.cs",
            "=> Task.Run(() => RunAsync(request)).GetAwaiter().GetResult();",
            "HostProcess.Run is the synchronous entry point startup probes call; owner: host process theme."),
        new("src/IntoChat.OS.Kernel/Composition/Capabilities/ConnectionStorage.cs",
            "public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();",
            "Stream.Read has a synchronous contract the storage bridge implements over an async read; owner: storage theme."),
        new("src/IntoChat.OS.Kernel/Composition/Capabilities/ConnectionStorage.cs",
            "public override void Write(byte[] buffer, int offset, int count) => WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();",
            "Stream.Write has a synchronous contract the storage bridge implements over an async write; owner: storage theme."),
        new("src/IntoChat.OS.Kernel/Composition/Capabilities/KernelCapabilityConnections.cs",
            "var isBound = owner != brain.Value && bindings is not null && bindings.IsBound(key, ct).AsTask().GetAwaiter().GetResult();",
            "A capability probe runs on the kernel caller's synchronous path; owner: kernel composition theme."),
        new("src/Modules/AI/Devices/Runtimes/LlamaCpp/LlamaCppProcessHost.cs",
            "StopCurrentLockedAsync().GetAwaiter().GetResult();",
            "The process host stops the runtime from a lock-held synchronous path; owner: device runtime theme."),
        new("src/Modules/AI/Devices/Runtimes/LlamaCpp/LlamaCppProcessHost.cs",
            ": $\"code {runTask.GetAwaiter().GetResult().ExitCode}\";",
            "A failed start report reads the finished process task synchronously; owner: device runtime theme."),
        new("src/Modules/Workspace/Endpoints/ArtCraftWebEndpoints.cs",
            "=> ServeStudioPageAsync(appId, context, env, CancellationToken.None).GetAwaiter().GetResult();",
            "The studio page filter serves the page from a synchronous response delegate; owner: workspace apps theme."),
        new("framework/src/DigitalBrain.Simulation/RuntimeSynapses/Compile/SynapseCompiler.cs",
            "var analyzed = compilation.WithAnalyzers(analyzers).GetAllDiagnosticsAsync().GetAwaiter().GetResult();",
            "The compiler driver is synchronous and awaits the analyzer diagnostics at the end; owner: simulation theme."),
        new("framework/src/DigitalBrain.Runtime.Orleans/Storage/BrainLogs.cs",
            "var log = task.Result;",
            "Completed-task read guarded by IsCompletedSuccessfully on the previous line; owner: brain log theme."),
        new("src/IntoChat.OS.Host/Execution/WindowsAppContainerRunner.cs",
            "Thread." + "Sleep(25 * (attempt + 1));",
            "Synchronous Win32 setup retries a file operation with a backoff; owner: sandbox isolation theme."),
        new("src/IntoChat.OS.Kernel/Sandbox/LocalConfinedSandboxHost.cs",
            "Thread." + "Sleep(25 * (attempt + 1));",
            "A synchronous file operation retries with a backoff; owner: sandbox isolation theme."),
        new("framework/src/DigitalBrain.Identity.Local/Machine/MachineId.cs",
            "Thread." + "Sleep(Math.Min(5 * attempt, 50));",
            "Reading a machine id file retries on another process's write; owner: identity storage theme."),
    ];

    [Theory]
    [InlineData("await work;", false)]
    [InlineData("var value = work.GetAwaiter().GetResult();", true)]
    [InlineData("var value = task.Result;", true)]
    [InlineData("var value = LoadAsync().Result;", true)]
    [InlineData("Thread." + "Sleep(10);", true)]
    [InlineData("if (outcome.Result is null) { }", false)]
    [InlineData("Monitor.Wait(_outputLock);", false)]
    [InlineData("var connected = connect.Wait(TimeSpan.FromMilliseconds(200));", false)]
    public void TheScannerSeesTaskShapesOnly(string line, bool blocking) => Assert.Equal(blocking, Blocking().IsMatch(line));

    [Fact]
    public void StorageAndShutdownCodeNeverBlocksOnATask()
    {
        var found = BlockingSites();

        var unexpected = found
            .Where(site => !AllowedSites.Any(allowed => allowed.Path == site.Path && allowed.Snippet == site.Snippet))
            .Select(site => $"{site.Path}: {site.Snippet}")
            .ToArray();
        Assert.True(unexpected.Length == 0,
            "Blocking on a task in product code; await it instead. Add an owner to AllowedSites only if it cannot be awaited yet:"
            + Environment.NewLine + string.Join(Environment.NewLine, unexpected));

        var stale = AllowedSites
            .Where(allowed => !found.Any(site => allowed.Path == site.Path && allowed.Snippet == site.Snippet))
            .Select(allowed => $"{allowed.Path}: {allowed.Snippet}")
            .ToArray();
        Assert.True(stale.Length == 0,
            "The site no longer blocks; remove it from AllowedSites so the list only shrinks:"
            + Environment.NewLine + string.Join(Environment.NewLine, stale));
    }

    internal static Site[] BlockingSites()
        => ProductRoots()
            .SelectMany(root => Repository.SourceFiles(root, "*.cs").Where(IsProductSource))
            .SelectMany(path => File.ReadLines(path)
                .Select((line, index) => (Line: index + 1, Text: line.Trim()))
                .Where(entry => !entry.Text.StartsWith("//", StringComparison.Ordinal)
                    && !entry.Text.Contains("IsCompletedSuccessfully", StringComparison.Ordinal)
                    && Blocking().IsMatch(entry.Text))
                .Select(entry => new Site(Repository.Relative(path), entry.Text)))
            .ToArray();

    private static IEnumerable<string> ProductRoots()
    {
        yield return Path.Combine(Repository.Root, "src");
        yield return Path.Combine(Repository.FrameworkRoot, "src");
    }

    // The Tests and Testing projects are the test code itself, not the product the fact names.
    internal static bool IsProductSource(string path)
        => !path.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)
            .Any(part => part is "bin" or "obj" or "Tests" or "Testing" or "TestOS"
                || part.EndsWith(".Tests", StringComparison.Ordinal)
                || part.Contains(".Tests.", StringComparison.Ordinal)
                || part.StartsWith("DigitalBrain.Testing", StringComparison.Ordinal));
}
