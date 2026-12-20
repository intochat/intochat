using System.Reflection;
using DigitalBrain.Analyzers.Screens;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DigitalBrain.Analyzers.Tests.Unit.Screens;

public sealed class ScreenRulesFacts
{
    [Fact]
    public void All_rules_ids_severities_and_unshipped_tracking()
    {
        Assert.Equal(["DB0025"], ScreenRules.All.Select(d => d.Id));
        Assert.All(ScreenRules.All, d => Assert.Equal("DigitalBrain.Screens", d.Category));
        Assert.Same(ScreenRules.HandWrittenJson, ScreenRules.ById("DB0025"));
        Assert.Null(ScreenRules.ById("DB0002"));

        var path = Path.Combine(FrameworkRoot(), "src", "DigitalBrain.Analyzers", "AnalyzerReleases.Unshipped.md");
        Assert.True(File.Exists(path), "Missing " + path);
        var text = File.ReadAllText(path);
        Assert.All(ScreenRules.All, d => Assert.Contains(d.Id + " | DigitalBrain.Screens | " + d.DefaultSeverity, text, StringComparison.Ordinal));
    }

    private static string FrameworkRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DigitalBrain.slnx"))) { return dir.FullName; }
            var framework = Path.Combine(dir.FullName, "framework");
            if (File.Exists(Path.Combine(framework, "DigitalBrain.slnx"))) { return framework; }
        }
        throw new InvalidOperationException("DigitalBrain.slnx not found above " + AppContext.BaseDirectory);
    }
}

public sealed class AnalyzerSetFacts
{
    [Fact]
    public void All_and_Synapses_hold_every_declared_analyzer_exactly_once()
    {
        var declared = typeof(AnalyzerSet).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && t.GetCustomAttribute<DiagnosticAnalyzerAttribute>() is not null)
            .ToArray();
        var registered = AnalyzerSet.All.Concat(AnalyzerSet.Synapses).ToArray();

        Assert.NotEmpty(declared);
        Assert.Equal(declared.Length, registered.Length);
        Assert.Equal(
            declared.Select(t => t.FullName).OrderBy(n => n, StringComparer.Ordinal),
            registered.Select(a => a.GetType().FullName).OrderBy(n => n, StringComparer.Ordinal));

        var ids = registered.SelectMany(a => a.SupportedDiagnostics).Select(d => d.Id).ToArray();
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
        var idSet = ids.ToHashSet(StringComparer.Ordinal);
        Assert.All(ScreenRules.All, d => Assert.Contains(d.Id, idSet));
        Assert.True(typeof(ScreenRules).IsPublic);
        Assert.True(typeof(AnalyzerSet).IsPublic);
    }
}
