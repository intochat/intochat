namespace IntoChat.SkillVerifier.Testing.Bdd;

public enum GherkinStepKind
{
    Given = 0,
    When = 1,
    Then = 2,
}

public sealed class GherkinDataTable(IReadOnlyList<IReadOnlyList<string>> rows)
{
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; } = rows ?? throw new ArgumentNullException(nameof(rows));
}

public sealed record GherkinStep(
    GherkinStepKind Kind,
    string Keyword,
    string Text,
    int LineNumber,
    string? DocString = null,
    GherkinDataTable? Table = null);

public sealed record GherkinScenario(
    string Name,
    IReadOnlyList<string> Tags,
    IReadOnlyList<GherkinStep> Steps);

public sealed record GherkinFeature(
    string Name,
    IReadOnlyList<string> Tags,
    IReadOnlyList<GherkinScenario> Scenarios);

public sealed record StepRunResult(
    GherkinStep Step,
    bool Passed,
    TimeSpan Elapsed,
    string? FailureMessage = null);

public sealed record ScenarioRunResult(
    string ScenarioName,
    bool Passed,
    IReadOnlyList<StepRunResult> Steps,
    TimeSpan Elapsed,
    string? FailureMessage = null,
    IReadOnlyList<string>? JournaledSignals = null);

public sealed record FeatureRunResult(
    string FeatureName,
    bool Passed,
    IReadOnlyList<ScenarioRunResult> Scenarios);
