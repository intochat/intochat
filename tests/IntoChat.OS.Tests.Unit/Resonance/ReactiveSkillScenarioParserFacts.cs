using IntoChat.OS.Modules.AI.Resonance.Domain;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Resonance;

/// <summary>
/// xUnit facts pinning the pure parsing/ID-normalization contract of
/// <see cref="ReactiveSkillGraphBridge"/> — the domain service that turns live C# Reactive Skills
/// and their paired Gherkin <c>.feature</c> specs into Graph B engineering playbooks.
/// </summary>
public sealed class ReactiveSkillScenarioParserFacts
{
    private const string SampleFeature = """
        Feature: GitHub pull request review

          Scenario: Clean C# pull request passes Roslyn diagnostics
            Given a pull request with a single changed file
            When the reviewer runs Roslyn diagnostics
            Then no compiler errors are reported

          Scenario: Broken C# pull request is flagged
            Given a pull request with a syntax error
            Then the reviewer requests changes

          Scenario Outline: Symbol review per contract
            Given the contract <contract>
            Then the reviewer validates its public surface

            Examples:
              | contract      |
              | IGitHub       |
              | IRoslynBridge |
        """;

    [Theory]
    [InlineData("Feature: GitHub pull request review", "GitHub pull request review")]
    [InlineData("  feature:   lowercase feature line  ", "lowercase feature line")]
    [InlineData("Scenario: not a feature line", null)]
    public void ExtractFeatureTitle_ReadsOnlyTheFeatureLine(string? featureText, string? expected)
        => Assert.Equal(expected, ReactiveSkillGraphBridge.ExtractFeatureTitle(featureText));

    [Fact]
    public void ExtractFeatureTitle_ReturnsNull_ForNullOrBlankInput()
    {
        Assert.Null(ReactiveSkillGraphBridge.ExtractFeatureTitle(null));
        Assert.Null(ReactiveSkillGraphBridge.ExtractFeatureTitle("   "));
    }

    [Fact]
    public void ExtractFeatureScenarioTitles_ReturnsAllScenariosInOrder()
    {
        var titles = ReactiveSkillGraphBridge.ExtractFeatureScenarioTitles(SampleFeature);

        Assert.Equal(
            new[]
            {
                "Clean C# pull request passes Roslyn diagnostics",
                "Broken C# pull request is flagged",
                "Symbol review per contract",
            },
            titles);
    }

    [Fact]
    public void ExtractFeatureScenarioTitles_IncludesScenarioOutlineTitles()
    {
        var titles = ReactiveSkillGraphBridge.ExtractFeatureScenarioTitles(SampleFeature);

        Assert.Contains("Symbol review per contract", titles);
    }

    [Fact]
    public void ExtractFeatureScenarioTitles_IsCaseInsensitive_AndTolerantOfIndentation()
    {
        const string feature = """
            feature: Mixed casing
              scenario: first
              SCENARIO OUTLINE: second
            """;

        Assert.Equal(
            new[] { "first", "second" },
            ReactiveSkillGraphBridge.ExtractFeatureScenarioTitles(feature));
    }

    [Fact]
    public void ExtractFeatureScenarioTitles_ReturnsEmptyArray_ForNullOrBlankInput()
    {
        Assert.Empty(ReactiveSkillGraphBridge.ExtractFeatureScenarioTitles(null));
        Assert.Empty(ReactiveSkillGraphBridge.ExtractFeatureScenarioTitles(string.Empty));
        Assert.Empty(ReactiveSkillGraphBridge.ExtractFeatureScenarioTitles("   \n  "));
    }

    [Theory]
    [InlineData("ino/release-note-collector", "ino/release-note-collector")]
    [InlineData("  github/pr-reviewer  ", "github/pr-reviewer")]
    [InlineData("/trimmed/", "trimmed")]
    [InlineData("/", "")]
    public void NormalizeSkillId_TrimsWhitespaceAndSlashes(string input, string expected)
        => Assert.Equal(expected, ReactiveSkillGraphBridge.NormalizeSkillId(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NormalizeSkillId_ReturnsFallback_WhenSkillIdIsNullOrBlank(string? skillId)
        => Assert.Equal("unnamed-skill", ReactiveSkillGraphBridge.NormalizeSkillId(skillId!));

    [Fact]
    public void ExtractFeatureScenarioTitles_AndTitle_WorkTogether_OnTheSameFeature()
    {
        Assert.Equal("GitHub pull request review", ReactiveSkillGraphBridge.ExtractFeatureTitle(SampleFeature));
        Assert.Equal(3, ReactiveSkillGraphBridge.ExtractFeatureScenarioTitles(SampleFeature).Length);
    }
}
