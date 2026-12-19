using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.Testing.Scenarios;

public sealed record UiScenario(string Name, string AppId, IReadOnlyList<ScenarioStep> Steps);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "step")]
[JsonDerivedType(typeof(Act), "act")]
[JsonDerivedType(typeof(Expect), "expect")]
[JsonDerivedType(typeof(ExpectShown), "expectShown")]
public abstract record ScenarioStep(string Target);

public sealed record Act(string Target, string Signal, JsonElement? Args = null) : ScenarioStep(Target);

public sealed record Expect(string Target, string Contains) : ScenarioStep(Target)
{
    public string Contains { get; init; } = string.IsNullOrEmpty(Contains)
        ? throw new ArgumentException("An Expect needs a non-empty text; use ExpectShown to expect only that the target is shown.", nameof(Contains))
        : Contains;
}

public sealed record ExpectShown(string Target) : ScenarioStep(Target);

public sealed record RunVerdict(bool Passed, int? FailedStep = null, string? Reason = null, string? EvidenceRef = null);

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

    public static string Write(IReadOnlyList<UiScenario> scenarios) => JsonSerializer.Serialize(scenarios, Options).ReplaceLineEndings("\n") + "\n";

    public static IReadOnlyList<UiScenario> Read(string json) => JsonSerializer.Deserialize<UiScenario[]>(json, Options) ?? [];
}
