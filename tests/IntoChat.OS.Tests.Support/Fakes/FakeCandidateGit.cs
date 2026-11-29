using System.Globalization;
using IntoChat.OS.Host.Execution;

namespace IntoChat.OS.Tests.Support.Fakes;

// The git a candidate workspace drives (worktrees, the gate's diff, the live ref's compare-and-swap), answered in memory so
// facts run the real CandidateWorkspace without a repository. Calls names each step the way a driver sees it: "prepare",
// "gate {sha}", "commit {sha}", "uncommit {sha} {back}". FailAt fails the step of that name; dotnet always succeeds.
public sealed class FakeCandidateGit(string? live = "base000") : IProcessRunner
{
    public const string LiveRef = "refs/intochat-os/live";

    private readonly Dictionary<string, string> parents = new(StringComparer.Ordinal);
    private int prepared;

    public List<string> Calls { get; } = [];
    public string? FailAt { get; set; }
    public string? Live { get; private set; } = live;
    public string? PreparedFrom { get; private set; }
    public List<string> Committed { get; } = [];
    public List<string> Uncommitted { get; } = [];
    public List<string> RemovedWorktrees { get; } = [];
    public string[] Changed { get; set; } = [];
    public List<string[]> Dotnet { get; } = [];

    // The short sha the next Prepare commits; numbered from 0000001 when not set.
    public Queue<string> NextShas { get; } = new();

    public Task<HostProcessResult> RunAsync(string file, string[] args, string workingDirectory, IReadOnlyDictionary<string, string>? environment, CancellationToken ct)
    {
        if (file != "git")
        {
            Dotnet.Add(args);
            return Task.FromResult(Ok());
        }

        return Task.FromResult(Git(args is ["-c", _, .. var rest] ? rest : args, workingDirectory));
    }

    public int Detach(string file, string[] args, string workingDirectory) => 0;

    private HostProcessResult Git(string[] args, string workingDirectory)
    {
        switch (args)
        {
            case ["worktree", "add", "--detach", var path, var baseSha]:
                Calls.Add("prepare");
                PreparedFrom = baseSha;
                if (Failing("prepare")) { return Fail("prepare failed"); }
                Directory.CreateDirectory(path);
                return Ok();
            case ["worktree", "move", var from, var to]:
                if (Directory.Exists(from) && !Directory.Exists(to))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    Directory.Move(from, to);
                }
                return Ok();
            case ["worktree", "remove", "--force", var path]:
                RemovedWorktrees.Add(Path.GetFileName(path));
                if (Directory.Exists(path)) { Directory.Delete(path, recursive: true); }
                return Ok();
            case ["rev-parse", "--short=7", "HEAD"]:
                return Ok(NextShas.TryDequeue(out var next) ? next : (++prepared).ToString("x7", CultureInfo.InvariantCulture));
            case ["diff", "--name-only", _, "HEAD"]:
                Calls.Add($"gate {Path.GetFileName(workingDirectory)}");
                return Failing("gate") ? Fail("gate failed") : Ok(string.Join('\n', Changed));
            case ["rev-parse", "--verify", "--quiet", var reference]:
                return reference == LiveRef + "^{commit}" && Live is { } held ? Ok(held) : new HostProcessResult(1, "", "");
            case ["rev-parse", "--verify", var commit] when commit.EndsWith("~1^{commit}", StringComparison.Ordinal):
                return Ok(parents.TryGetValue(commit[..^"~1^{commit}".Length], out var parent) ? parent : "parent");
            case ["rev-parse", "--verify", var commit]:
                return Ok(commit.Replace("^{commit}", "", StringComparison.Ordinal));
            case ["merge-base", "--is-ancestor", _, _]:
                return Ok();
            case ["update-ref", "-m", var message, LiveRef, var target, _] when message.StartsWith("promote ", StringComparison.Ordinal):
                Calls.Add($"commit {target}");
                if (Failing("commit")) { return Fail("commit failed"); }
                if (Live is { } before) { parents[target] = before; }
                Live = target;
                Committed.Add(target);
                return Ok();
            case ["update-ref", "-m", _, LiveRef, var back, var expected]:
                Calls.Add($"uncommit {expected} {back}");
                Uncommitted.Add(expected);
                if (Failing("uncommit") || Live != expected) { return Fail($"{LiveRef} does not hold {expected}"); }
                Live = back;
                return Ok();
            default:
                return Ok();
        }
    }

    private bool Failing(string stage) => FailAt == stage;

    private static HostProcessResult Ok(string output = "") => new(0, output, "");

    private static HostProcessResult Fail(string error) => new(1, "", error);
}
