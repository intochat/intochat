using System.IO.Hashing;
using System.Text;
using DigitalBrain.Graph;

namespace IntoChat.OS.Modules.AI.Perception;

internal static class WorkspaceSpectralBuilder
{
    public static (int CsprojCount, bool HasPubspec) ScanWorkspaceManifests(string workspacePath, HashSet<string> sdks, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workspacePath) || !Directory.Exists(workspacePath))
        {
            return (0, false);
        }

        var csprojCount = 0;
        var hasPubspec = false;
        var inspected = 0;
        foreach (var file in WorkspaceSourceWalker.EnumerateFiles(workspacePath, maxDepth: 3, maxFiles: 24, ct))
        {
            var name = Path.GetFileName(file);
            if (name.Equals("pubspec.yaml", StringComparison.OrdinalIgnoreCase))
            {
                hasPubspec = true;
                sdks.Add("Flutter");
                inspected++;
            }
            else if (name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                csprojCount++;
                inspected++;
                if (inspected <= 16)
                {
                    InspectCsprojHeader(file, sdks);
                }
            }

            if (inspected >= 24)
            {
                break;
            }
        }

        return (csprojCount, hasPubspec);
    }

    public static int EstimateFileFanOut(string normalizedPrompt, int csprojCount)
    {
        if (normalizedPrompt.Contains("single file", StringComparison.OrdinalIgnoreCase)
            || normalizedPrompt.Contains("typo", StringComparison.OrdinalIgnoreCase)
            || normalizedPrompt.Contains("one file", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        if (normalizedPrompt.Contains("refactor", StringComparison.OrdinalIgnoreCase)
            || normalizedPrompt.Contains("solution", StringComparison.OrdinalIgnoreCase)
            || normalizedPrompt.Contains("migrate", StringComparison.OrdinalIgnoreCase)
            || normalizedPrompt.Contains("across", StringComparison.OrdinalIgnoreCase))
        {
            return Math.Max(4, Math.Min(32, csprojCount * 3));
        }

        if (csprojCount > 1)
        {
            return Math.Min(16, Math.Max(2, csprojCount));
        }

        return normalizedPrompt.Length > 180 || normalizedPrompt.Contains('\n', StringComparison.Ordinal) ? 3 : 1;
    }

    public static float[] BuildCodeStack768Vector(string prompt, string[] sdks, int fanOut)
    {
        var result = new float[EntityPerceptionService.CodeStackDimensions];
        var treeSpec = SpectralLaplacianBasis.DecomposeStructuralTree(prompt, maxNodes: 24, targetEmbeddingDim: 384);
        treeSpec.CanonicalSpectralEmbedding.AsSpan(0, 384).CopyTo(result.AsSpan(0, 384));

        var secondHalf = result.AsSpan(384, 384);
        foreach (var sdk in sdks)
        {
            AccumulateHashed(secondHalf, "sdk:" + sdk, 2.5f);
        }

        AccumulateHashed(secondHalf, fanOut <= 2 ? "scope:small" : "scope:multi", 1.5f);
        if (!string.IsNullOrWhiteSpace(prompt))
        {
            var tokens = prompt.Split(
                [' ', '\t', '\r', '\n', ',', '.', ';', ':', '(', ')', '{', '}', '[', ']', '<', '>', '"', '\'', '/', '\\'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var limit = Math.Min(tokens.Length, 48);
            for (var i = 0; i < limit; i++)
            {
                if (tokens[i].Length >= 2)
                {
                    AccumulateHashed(secondHalf, "tok:" + tokens[i].ToLowerInvariant(), 1.0f);
                }
            }
        }

        EntityPerceptionService.NormalizeUnitL2(result);
        return result;
    }

    public static void DetectSdksFromText(string text, HashSet<string> sdks)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        if (text.Contains("PublishAot", StringComparison.OrdinalIgnoreCase)
            || text.Contains("IsAotCompatible", StringComparison.OrdinalIgnoreCase)
            || text.Contains("NativeAOT", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Native AOT", StringComparison.OrdinalIgnoreCase))
        {
            sdks.Add("PublishAot");
        }

        if (text.Contains("Microsoft.Orleans", StringComparison.OrdinalIgnoreCase) || text.Contains("Orleans", StringComparison.OrdinalIgnoreCase))
        {
            sdks.Add("Microsoft.Orleans");
        }

        if (text.Contains("Aspire", StringComparison.OrdinalIgnoreCase))
        {
            sdks.Add("Aspire");
        }

        if (text.Contains("Flutter", StringComparison.OrdinalIgnoreCase)
            || text.Contains("pubspec.yaml", StringComparison.OrdinalIgnoreCase)
            || text.Contains(".dart", StringComparison.OrdinalIgnoreCase))
        {
            sdks.Add("Flutter");
        }
    }

    private static void AccumulateHashed(Span<float> target, string feature, float weight)
    {
        Span<byte> utf8 = stackalloc byte[Math.Min(256, Encoding.UTF8.GetMaxByteCount(feature.Length))];
        var written = Encoding.UTF8.GetBytes(feature.AsSpan(0, Math.Min(feature.Length, 80)), utf8);
        var hash = XxHash64.HashToUInt64(utf8[..written]);
        var idx = (int)(hash % (ulong)target.Length);
        var sign = ((hash >> 32) & 1UL) == 0UL ? 1f : -1f;
        target[idx] += sign * weight;
    }

    private static void InspectCsprojHeader(string csprojPath, HashSet<string> sdks)
    {
        try
        {
            DetectSdksFromText(File.ReadAllText(csprojPath), sdks);
        }
        catch (IOException)
        {
            sdks.Add("DotNet");
        }
    }
}
