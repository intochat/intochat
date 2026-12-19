using System;
using System.IO;

namespace DigitalBrain.Analyzers.Hygiene;

internal static class GeneratedFileFilter
{
    public static bool IsGeneratedPath(string? path)
    {
        if (string.IsNullOrEmpty(path)) { return false; }
        var normalized = path!.Replace('\\', '/');
        if (normalized.IndexOf("/obj/", StringComparison.OrdinalIgnoreCase) >= 0 ||
            normalized.StartsWith("obj/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return normalized.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".feature.cs", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".AssemblyInfo.cs", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".AssemblyAttributes.cs", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsBehaviorScriptPath(string? path)
    {
        if (string.IsNullOrEmpty(path)) { return false; }
        var normalized = path!.Replace('\\', '/');
        if (normalized.IndexOf("/Features/Experiences/", StringComparison.OrdinalIgnoreCase) >= 0 ||
            normalized.StartsWith("Features/Experiences/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var featuresIndex = normalized.IndexOf("/Features/", StringComparison.OrdinalIgnoreCase);
        var searchFrom = featuresIndex >= 0
            ? featuresIndex + "/Features/".Length
            : normalized.StartsWith("Features/", StringComparison.OrdinalIgnoreCase) ? "Features/".Length : -1;
        return searchFrom >= 0 && normalized.IndexOf("/Scripts/", searchFrom, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public static bool IsAnalyzerPayloadFile(string? path)
    {
        if (string.IsNullOrEmpty(path)) { return false; }
        return string.Equals(Path.GetFileName(path), "ScreenAnalyzerFacts.cs", StringComparison.OrdinalIgnoreCase);
    }
}
