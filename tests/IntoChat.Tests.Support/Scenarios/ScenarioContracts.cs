using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.Testing.Scenarios;

public sealed record UiScenario(string Name, string AppId, IReadOnlyList<ScenarioStep> Steps);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "step")]
[JsonDerivedType(typeof(Act), "act")]
[JsonDerivedType(typeof(Expect), "expect")]
[JsonDerivedType(typeof(ExpectShown), "expectShown")]
public abstract record ScenarioStep(string Target);

public sealed record Act(string Target, string Signal, JsonElement? Args = null) : ScenarioStep(Target);

public sealed record Expect(string Target, string Contains) : ScenarioStep(Target);

public sealed record ExpectShown(string Target) : ScenarioStep(Target);

public sealed record RunVerdict(bool Passed, int? FailedStep = null, string? Reason = null, string? EvidenceRef = null);

public sealed record StepTaken(int Index, ScenarioStep Step, string Outcome, string? Shown = null, string? EvidenceRef = null) : Signal;

public interface IScenarioDriver
{
    string Name { get; }
    Task Act(Act step, CancellationToken ct);
    Task<string> Read(string target, CancellationToken ct);
    Task<string?> Evidence(int stepIndex, CancellationToken ct);
}

public static class ScenarioJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerOptions.Web) { WriteIndented = true };

    public static string Write(IReadOnlyList<UiScenario> scenarios)
        => JsonSerializer.Serialize(scenarios, Options).ReplaceLineEndings("\n") + "\n";

    public static IReadOnlyList<UiScenario> Read(string json)
        => JsonSerializer.Deserialize<UiScenario[]>(json, Options) ?? [];
}
