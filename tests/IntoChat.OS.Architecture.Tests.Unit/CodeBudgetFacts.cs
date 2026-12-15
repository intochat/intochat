using System.Diagnostics;

namespace IntoChat.OS.Architecture.Tests.Unit;

// D-001/D-018: the only official reduction metric is the git-tracked `.cs` + `.dart` line count, per area.
// This fact reads `git ls-files` from the repository (so untracked scratch files never count), divides the
// tree into the plan's areas, shows generated code and the stable script-contract SDK separately, and
// records the 605,035 baseline with the phase gates (P1-P6 mandatory, P6b stretch).
public sealed class CodeBudgetFacts
{
    internal const int Baseline = 605_035;

    // Cumulative gates after each phase; P6b is the stretch goal. These are ceilings, not targets to fake.
    internal static readonly (string Phase, int Budget)[] Gates =
    [
        ("P1", 550_000),
        ("P2", 510_000),
        ("P3", 450_000),
        ("P4", 410_000),
        ("P5", 380_000),
        ("P6", 363_000),
        ("P6b", 302_500),
    ];

    // Ui generated Dart the existing Dart facts regenerate; reported apart from hand-written lines.
    internal const string GeneratedUiPrefix = "ui/lib/src/generated/";

    private static readonly string[] StackRoots =
    [
        "framework/src",
        "framework/tests",
        "src",
        "ui/lib",
        "ui/test",
        "tests",
    ];

    // The script-facing contract SDK projects (D-014): pinned paths/assemblies, never counted as a deletable
    // facade savings even though their lines are tracked. They stay in the official total; they are just not
    // "deletable" targets for the planner.
    internal static readonly string[] StableContractProjects =
    [
        "src/IntoChat.OS.Client/",
        "src/IntoChat.OS.Contracts/",
        "src/Modules/AI/Contracts/",
        "src/Modules/Identity/Contracts/",
        "src/Modules/Infrastructure/Contracts/",
        "src/Modules/Plugins/Contracts/",
        "src/Modules/Roslyn/Contracts/",
        "src/Modules/Workspace/Contracts/",
    ];

    internal sealed record AreaCounts(string Area, int Files, int Lines);

    internal sealed record Budget(int Total, AreaCounts[] Areas, int GeneratedUi, int StableContract);

    internal static string Git(params string[] arguments)
    {
        var info = new ProcessStartInfo("git", arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Repository.Root,
            UseShellExecute = false,
        };
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit(120_000);
        Assert.True(process.ExitCode == 0, $"git {string.Join(' ', arguments)} failed ({process.ExitCode}): {error}");
        return output;
    }

    internal static Budget Measure()
    {
        var tracked = Git("ls-files", "*.cs", "*.dart")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(static line => line.Trim().Replace('\\', '/'))
            .Where(static path => path.Length > 0)
            .ToArray();

        var areas = new Dictionary<string, (int Files, int Lines)>(StringComparer.Ordinal)
        {
            ["framework/src"] = default,
            ["framework/tests"] = default,
            ["src"] = default,
            ["ui/lib"] = default,
            ["ui/test"] = default,
            ["tests"] = default,
            ["other"] = default,
        };
        var generatedUi = 0;
        var stableContract = 0;
        var total = 0;
        foreach (var path in tracked)
        {
            var full = Path.Combine(Repository.Root, path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full))
            {
                continue;
            }
            var lines = File.ReadAllLines(full).Length;
            total += lines;
            if (path.StartsWith(GeneratedUiPrefix, StringComparison.Ordinal))
            {
                generatedUi += lines;
            }
            if (StableContractProjects.Any(prefix => path.StartsWith(prefix, StringComparison.Ordinal)))
            {
                stableContract += lines;
            }
            var area = StackRoots.FirstOrDefault(root => path.StartsWith(root + "/", StringComparison.Ordinal)) ?? "other";
            areas[area] = areas[area] is var current ? (current.Files + 1, current.Lines + lines) : (1, lines);
        }

        return new Budget(
            total,
            [.. areas.Select(pair => new AreaCounts(pair.Key, pair.Value.Files, pair.Value.Lines)).OrderBy(static entry => entry.Area, StringComparer.Ordinal)],
            generatedUi,
            stableContract);
    }

    [Fact]
    public void TheBudgetReadsTrackedSourceFromGitAndMatchesTheBaselineAtP0()
    {
        var budget = Measure();
        Assert.True(budget.Total > 0, "No tracked .cs/.dart files were counted.");
        Assert.Contains(budget.Areas, static area => area.Area == "src" && area.Files > 0);
        Assert.Contains(budget.Areas, static area => area.Area == "framework/src" && area.Files > 0);
        Assert.Contains(budget.Areas, static area => area.Area == "ui/lib" && area.Files > 0);

        // Generated UI code and the frozen contract SDK are tracked but shown apart from deletable savings.
        Assert.True(budget.GeneratedUi > 0, "ui/lib/src/generated must be counted and reported separately.");
        Assert.True(budget.StableContract > 0, "The stable contract projects must be reported separately.");

        // The baseline recorded for this work (605,035) is the sum the plan was written against; a tree far from it
        // means the measurement drifted, not that the reduction happened.
        Assert.True(budget.Total > Baseline - 20_000, $"Tracked line count {budget.Total} is far below the recorded baseline {Baseline}; investigate before reporting savings.");
    }

    [Fact]
    public void EveryPhaseGateIsOrderedBelowTheBaselineAndEndsAtTheFortyPercentFloor()
    {
        Assert.Equal(Baseline, 605_035);
        Assert.All(Gates, gate => Assert.True(gate.Budget <= Baseline, $"{gate.Phase} gate {gate.Budget} is above the baseline {Baseline}."));
        Assert.Equal(Gates.OrderByDescending(gate => gate.Budget).Select(gate => gate.Budget), Gates.Select(gate => gate.Budget));
        Assert.Equal(302_500, Gates.Last().Budget);
        Assert.Equal(363_000, Gates.Single(gate => gate.Phase == "P6").Budget);
    }

    // The measured tree against the phase gates; a worker reports its phase and this fact shows the gap honestly.
    // Set CODE_BUDGET_PHASE=P1..P6 to assert the active phase's ceiling on the tree; default P0 never fails on a budget.
    [Fact]
    public void TheCurrentTreeReportsItsLineCountAgainstTheNextGate()
    {
        var budget = Measure();
        var phase = Environment.GetEnvironmentVariable("CODE_BUDGET_PHASE");
        if (string.IsNullOrWhiteSpace(phase))
        {
            return;
        }
        var gate = Gates.FirstOrDefault(entry => string.Equals(entry.Phase, phase, StringComparison.OrdinalIgnoreCase));
        Assert.True(gate.Budget > 0, $"Unknown CODE_BUDGET_PHASE '{phase}'; expected P1..P6 or P6b.");
        Assert.True(budget.Total <= gate.Budget,
            $"{phase} code budget exceeded: {budget.Total} tracked .cs/.dart lines > {gate.Budget} gate "
            + $"(areas: {string.Join(", ", budget.Areas.Select(static area => $"{area.Area}={area.Lines}"))}; "
            + $"generated ui={budget.GeneratedUi}, stable contracts={budget.StableContract}).");
    }
}
