using Gherkin;
using Gherkin.Ast;

namespace IntoChat.SkillVerifier.Testing.Bdd;

internal static class GherkinFeatureParser
{
    public static GherkinFeature Parse(string featureText)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(featureText);

        var parser = new Parser();
        using var reader = new StringReader(featureText);
        var document = parser.Parse(reader);
        if (document.Feature is not { } feature)
        {
            return new GherkinFeature("Untitled Feature", [], []);
        }

        var featureName = string.IsNullOrWhiteSpace(feature.Name) ? "Untitled Feature" : feature.Name.Trim();
        var featureTags = NormalizeTags(feature.Tags);
        var scenarios = new List<GherkinScenario>();
        CollectChildren(feature.Children, featureTags, [], scenarios);
        return new GherkinFeature(featureName, featureTags, scenarios);
    }

    private static void CollectChildren(
        IEnumerable<IHasLocation> children,
        IReadOnlyList<string> inheritedTags,
        IReadOnlyList<GherkinStep> inheritedBackground,
        List<GherkinScenario> scenarios)
    {
        var background = new List<GherkinStep>(inheritedBackground);
        foreach (var child in children)
        {
            switch (child)
            {
                case Background bg:
                    background.AddRange(ConvertSteps(bg.Steps));
                    break;
                case Scenario scenario:
                    ExpandScenario(scenario, inheritedTags, background, scenarios);
                    break;
                case Rule rule:
                    var ruleTags = MergeTags(inheritedTags, rule.Tags);
                    CollectChildren(rule.Children, ruleTags, background, scenarios);
                    break;
            }
        }
    }

    private static void ExpandScenario(
        Scenario scenario,
        IReadOnlyList<string> inheritedTags,
        List<GherkinStep> background,
        List<GherkinScenario> output)
    {
        var tags = MergeTags(inheritedTags, scenario.Tags);
        var steps = ConvertSteps(scenario.Steps);
        var examplesList = scenario.Examples?.ToList();
        if (examplesList is null || examplesList.Count == 0)
        {
            output.Add(new GherkinScenario(scenario.Name ?? string.Empty, tags, [.. background, .. steps]));
            return;
        }

        var exampleIndex = 0;
        foreach (var examples in examplesList)
        {
            ExpandExamplesBlock(scenario, examples, tags, background, steps, output, ref exampleIndex);
        }
    }

    private static void ExpandExamplesBlock(
        Scenario scenario,
        Examples examples,
        IReadOnlyList<string> tags,
        List<GherkinStep> background,
        List<GherkinStep> steps,
        List<GherkinScenario> output,
        ref int exampleIndex)
    {
        if (examples.TableHeader is null || !examples.TableBody.Any())
        {
            output.Add(new GherkinScenario(scenario.Name ?? string.Empty, MergeTags(tags, examples.Tags), [.. background, .. steps]));
            return;
        }

        var headers = examples.TableHeader.Cells.Select(static c => c.Value).ToArray();
        var exampleTags = MergeTags(tags, examples.Tags);
        foreach (var row in examples.TableBody)
        {
            exampleIndex++;
            var map = BuildRowMap(headers, row);
            var name = Substitute(scenario.Name ?? string.Empty, map);
            var expanded = new List<GherkinStep>(background.Count + steps.Count);
            expanded.AddRange(background);
            expanded.AddRange(steps.Select(s => SubstituteStep(s, map)));
            output.Add(new GherkinScenario($"{name} (Example {exampleIndex})", exampleTags, expanded));
        }
    }

    private static List<GherkinStep> ConvertSteps(IEnumerable<Step> astSteps)
    {
        var result = new List<GherkinStep>();
        var currentKind = GherkinStepKind.Given;
        foreach (var step in astSteps)
        {
            currentKind = MapStepKind(step.KeywordType, currentKind);
            var docString = (step.Argument as DocString)?.Content;
            var table = step.Argument is DataTable dt ? ConvertTable(dt) : null;
            result.Add(new GherkinStep(currentKind, step.Keyword.Trim(), step.Text, step.Location.Line, docString, table));
        }
        return result;
    }

    private static GherkinStepKind MapStepKind(StepKeywordType keywordType, GherkinStepKind previousKind) => keywordType switch
    {
        StepKeywordType.Context => GherkinStepKind.Given,
        StepKeywordType.Action => GherkinStepKind.When,
        StepKeywordType.Outcome => GherkinStepKind.Then,
        _ => previousKind,
    };

    private static GherkinDataTable ConvertTable(DataTable table)
    {
        var rows = table.Rows
            .Select(static row => (IReadOnlyList<string>)row.Cells.Select(static c => c.Value).ToArray())
            .ToArray();
        return new GherkinDataTable(rows);
    }

    private static string[] NormalizeTags(IEnumerable<Tag>? tags)
        => tags is null ? [] : tags.Select(static t => t.Name.TrimStart('@')).ToArray();

    private static string[] MergeTags(IReadOnlyList<string> first, IEnumerable<Tag>? second)
        => second is null ? [.. first] : [.. first, .. NormalizeTags(second)];

    private static Dictionary<string, string> BuildRowMap(string[] headers, TableRow row)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var values = row.Cells.Select(static c => c.Value).ToArray();
        for (var i = 0; i < headers.Length && i < values.Length; i++)
        {
            map[headers[i]] = values[i];
        }
        return map;
    }

    private static GherkinStep SubstituteStep(GherkinStep step, Dictionary<string, string> map)
        => step with
        {
            Text = Substitute(step.Text, map),
            DocString = step.DocString is null ? null : Substitute(step.DocString, map),
        };

    private static string Substitute(string input, Dictionary<string, string> map)
    {
        var updated = input;
        foreach (var (key, value) in map)
        {
            updated = updated.Replace($"<{key}>", value, StringComparison.Ordinal);
        }
        return updated;
    }
}
