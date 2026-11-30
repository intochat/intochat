namespace IntoChat.OS.Tests.Support.Fakes.AI;

/// <summary>
/// Scripts the Engineer specialist (@engineer) on an engineering run: each call is one model turn that proposes one workbench or
/// worktree tool call on the run, keyed by the run id. Register the script with <c>FakeSet.Llm(script.Script)</c>, start the run,
/// and read what each call answered from <see cref="LlmScript.Calls"/>. A call the run refuses comes back as a tool error naming
/// the broken gate; the script goes on, so a fact can assert that an out-of-order call was refused and changed nothing.
/// </summary>
public sealed class EngineerSpecialistScript(string runKey)
{
    public const string Workbench = "engineer_workbench_";
    public const string Worktree = "engineer_worktree_";

    public string RunKey { get; } = runKey;

    public LlmScript Script { get; } = LlmScript.New();

    public EngineerSpecialistScript Read() => Call(Workbench + "read", new { key = RunKey });

    public EngineerSpecialistScript DraftPlan(string architectureSummary, params (string SliceId, string Title, string[] OwnedPaths)[] slices)
        => Call(Workbench + "draft_plan", new
        {
            key = RunKey,
            architectureSummary,
            slices = slices.Select(static s => new
            {
                sliceId = s.SliceId,
                title = s.Title,
                ownedPaths = s.OwnedPaths,
                dependsOnSliceIds = Array.Empty<string>(),
                status = "pending",
                percent = 0,
                assignedAgentKey = "@engineer",
                language = "csharp",
                instructions = s.Title,
            }).ToArray(),
        });

    public EngineerSpecialistScript WriteFile(int candidate, string path, string content)
        => Call(Worktree + "write_file", new { key = RunKey, candidate, path, content });

    public EngineerSpecialistScript ReplaceInFile(int candidate, string path, string oldText, string newText)
        => Call(Worktree + "replace_in_file", new { key = RunKey, candidate, path, oldText, newText });

    public EngineerSpecialistScript ReadFile(int candidate, string path) => Call(Worktree + "read_file", new { key = RunKey, candidate, path });

    public EngineerSpecialistScript Commit(int candidate, string summary) => Call(Workbench + "commit", new { key = RunKey, candidate, summary });

    public EngineerSpecialistScript Build(int candidate) => Call(Workbench + "build", new { key = RunKey, candidate });

    public EngineerSpecialistScript VerifyLive(int candidate) => Call(Workbench + "verify_live", new { key = RunKey, candidate });

    public EngineerSpecialistScript SelfReview(int candidate) => Call(Workbench + "self_review", new { key = RunKey, candidate });

    public EngineerSpecialistScript RunExternalHarness(int candidate, string sliceId)
        => Call(Workbench + "run_external_harness", new { key = RunKey, candidate, sliceId });

    public EngineerSpecialistScript RequestApproval(int candidate) => Call(Workbench + "request_approval", new { key = RunKey, candidate });

    // The whole happy path for one candidate: write the file, commit, build, verify live, self-review and ask for approval.
    public EngineerSpecialistScript Implements(int candidate, string path, string content, string summary = "Implemented the goal.")
        => WriteFile(candidate, path, content).Commit(candidate, summary).Build(candidate).VerifyLive(candidate).SelfReview(candidate).RequestApproval(candidate);

    // Ends the specialist's turn with its one-sentence summary.
    public EngineerSpecialistScript Done(string summary = "Done.")
    {
        Script.Turn(turn => turn.Says(summary));
        return this;
    }

    // The results of the calls to one tool, in order, as the model read them.
    public IReadOnlyList<string> Results(string tool)
        => [.. Script.Calls.Where(call => string.Equals(call.Name, tool, StringComparison.Ordinal)).Select(static call => call.ResultText)];

    public EngineerSpecialistScript Call(string tool, object arguments)
    {
        Script.Turn(turn => turn.CallsTool(tool, arguments));
        return this;
    }
}
